import { expect, test, type Page } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const key = process.env['Atendimento__Chave'] ?? '';
test.skip(!key, 'Requer a chave da unidade de teste.');
test.use({ baseURL: process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200' });
const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true });
const question = 'Onde retiro meu documento?';
const answer = 'Retirada no balcão 2';

test('duas telas, revisão privada, reconexão e dois turnos', async ({ browser, page: staff }) => {
  const context = await browser.newContext({
    viewport: { width: 320, height: 680 },
    colorScheme: 'dark',
  });
  const visitor = await context.newPage();
  await staff.goto('/atendimento/equipe');
  await staff.locator('input').fill(key);
  await staff.keyboard.press('Enter');
  const code = await staff.getByTestId('code').innerText();
  await expect(staff.getByAltText(/QR Code/)).toBeVisible();
  const entry = await staff.locator('.url').innerText();
  expect(new URL(entry).pathname).toBe('/atendimento/recepcao');
  await visitor.goto(entry);
  await visitor.locator('input').fill(code);
  await button(visitor, 'Entrar').click();
  await expect(staff.getByText('Aguardando a pergunta do visitante.')).toBeVisible();
  await visitor.getByLabel('Buscar nas perguntas').fill('horario');
  await expect(button(visitor, question)).toHaveCount(0);
  await expect(button(visitor, 'Qual é o horário de retirada?')).toBeVisible();
  await visitor.getByLabel('Buscar nas perguntas').clear();
  await button(visitor, 'Outro assunto').click();
  await expect(visitor.getByText(/Este assunto/)).toBeVisible();
  await button(visitor, question).click();
  await expect(visitor.getByText('Ainda não enviada')).toBeVisible();
  await button(visitor, 'Descartar').click();
  await expect(staff.locator('article')).toHaveCount(0);
  const fresh = await browser.newPage();
  await fresh.goto(entry);
  await fresh.locator('input').fill(code);
  await button(fresh, 'Entrar').click();
  await expect(fresh.getByText(/Código inválido/)).toBeVisible();
  await fresh.close();

  for (let i = 0; i < 2; i++) {
    await button(visitor, question).click();
    await expect(staff.locator('article')).toHaveCount(i * 2);
    if (!i) {
      expect(
        await visitor.evaluate(() => document.documentElement.scrollWidth),
      ).toBeLessThanOrEqual(320);
      const results = await new AxeBuilder({ page: visitor })
        .withTags(['wcag2a', 'wcag2aa', 'wcag21aa'])
        .analyze();
      expect(results.violations).toEqual([]);
      await visitor.context().setOffline(true);
      await expect(button(visitor, 'Confirmar e enviar')).toBeDisabled();
      await visitor.context().setOffline(false);
    }
    await button(visitor, 'Confirmar e enviar').click();
    await expect(staff.locator('article')).toHaveCount(i * 2 + 1);
    await button(staff, answer).click();
    await expect(visitor.locator('article')).toHaveCount(i * 2 + 1);
    await button(staff, 'Confirmar e enviar').click();
    await expect(visitor.locator('article')).toHaveCount(i * 2 + 2);
    await expect(visitor.locator('article').last()).toContainText(answer);
  }
  await visitor.context().setOffline(true);
  await button(visitor, 'Encerrar').click();
  await expect(visitor.locator('article')).toHaveCount(0);
  await expect(visitor.locator('input')).toHaveValue('');
  await visitor.close();
  await button(staff, 'Encerrar').click();
  await expect(staff.locator('article')).toHaveCount(0);
});

test('fechar a aba encerra a conversa e limpa a outra tela', async ({ page: staff, browser }) => {
  const visitor = await browser.newPage();
  await staff.goto('/atendimento/equipe');
  await staff.locator('input').fill(key);
  await button(staff, 'Abrir balcão').click();
  const code = await staff.getByTestId('code').innerText();
  await visitor.goto('/atendimento/recepcao');
  await visitor.locator('input').fill(code);
  await button(visitor, 'Entrar').click();
  await button(visitor, question).click();
  await button(visitor, 'Confirmar e enviar').click();
  await expect(staff.locator('article')).toHaveCount(1);
  await visitor.close({ runBeforeUnload: true });
  await expect(staff.getByText('Atendimento encerrado ou expirado.')).toBeVisible();
  await expect(staff.locator('article')).toHaveCount(0);
});

test('perda do recibo no WebSocket recupera a confirmação sem duplicar', async ({
  page: staff,
  browser,
}) => {
  const visitor = await browser.newPage();
  let dropped = false;
  let connections = 0;
  await visitor.routeWebSocket(/hubs\/atendimento/, (socket) => {
    connections++;
    const server = socket.connectToServer();
    server.onMessage((data) => {
      if (!dropped && data.toString().includes('retirar-documento')) {
        dropped = true;
        socket.close({ code: 1011 });
        server.close();
      } else socket.send(data);
    });
  });
  await staff.goto('/atendimento/equipe');
  await staff.locator('input').fill(key);
  await button(staff, 'Abrir balcão').click();
  await visitor.goto('/atendimento/recepcao');
  await visitor.locator('input').fill(await staff.getByTestId('code').innerText());
  await button(visitor, 'Entrar').click();
  await button(visitor, question).click();
  await button(visitor, 'Confirmar e enviar').click();
  await expect(visitor.locator('article')).toHaveCount(1);
  expect(dropped).toBeTruthy();
  expect(connections).toBeGreaterThan(1);
  await expect(staff.locator('article')).toHaveCount(1);
  await button(staff, answer).click();
  await button(staff, 'Confirmar e enviar').click();
  await expect(visitor.locator('article')).toHaveCount(2);
  await button(visitor, 'Encerrar').click();
  await expect(staff.locator('input')).toBeVisible();
  await visitor.close();
});

test('home responsiva, controles com teclado, contraste e acesso ao piloto', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await page.evaluate(() => document.fonts.ready);
  for (const width of [1440, 1024, 834, 768, 390, 320]) {
    await page.setViewportSize({ width, height: 800 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      width,
    );
    const image = (await page.locator('.frame').boundingBox())!;
    const heading = (await page.locator('h1').boundingBox())!;
    expect(width > 830 ? image.x < heading.x : image.y > heading.y).toBeTruthy();
    await expect(page.getByText('Testar sozinho')).toBeVisible();
  }
  await page.evaluate(() => (document.documentElement.style.fontSize = '200%'));
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  await page.evaluate(() => (document.documentElement.style.fontSize = ''));
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa'])
    .analyze();
  expect(results.violations).toEqual([]);
  await page.keyboard.press('Tab');
  await expect(page.locator('a.skip-link')).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.locator('header .brand')).toBeFocused();
  await page.keyboard.press('Tab');
  const menu = page.getByRole('button', { name: 'Menu' });
  const firstLink = page.getByRole('link', { name: 'Onde usar', exact: true });
  await expect(menu).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await expect(firstLink).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(firstLink).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.getByText('Como funciona')).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/#como-funciona$/);
  await page.getByRole('link', { name: 'Tenho um convite' }).click();
  await page.getByText('Tenho um código da unidade').click();
  await expect(page.locator('input')).toHaveValue('');
});

test('câmera opcional: recusa, revisão simulada, segundo turno e limpeza dos dispositivos', async ({
  page: staff,
  browser,
}) => {
  test.skip(
    process.env['Atendimento__Camera'] !== 'true',
    'Câmera desativada no servidor de teste.',
  );
  const visitor = await browser.newPage({ viewport: { width: 390, height: 844 } });
  const outgoing: string[] = [];
  visitor.on('websocket', (socket) =>
    socket.on('framesent', (frame) => outgoing.push(frame.payload.toString())),
  );
  await visitor.addInitScript(() => {
    const acquire = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices);
    let first = true;
    navigator.mediaDevices.getUserMedia = async (options) => {
      if (first) {
        first = false;
        throw new DOMException('bloqueada', 'NotAllowedError');
      }
      const stream = await acquire(options);
      Object.assign(window, { qaTrack: stream.getVideoTracks()[0] });
      return stream;
    };
  });
  await staff.goto('/atendimento/equipe');
  await staff.locator('input').fill(key);
  await button(staff, 'Abrir balcão').click();
  await visitor.goto('/atendimento/recepcao');
  await visitor.locator('input').fill(await staff.getByTestId('code').innerText());
  await button(visitor, 'Entrar').click();
  await button(visitor, 'Permitir e ligar câmera').click();
  await expect(visitor.getByText(/Câmera indisponível/)).toBeVisible();
  await expect(button(visitor, question)).toBeVisible();
  await button(visitor, 'Permitir e ligar câmera').click();
  await expect(visitor.getByText('Câmera ligada')).toBeVisible();
  await button(visitor, 'Simular dúvida').click();
  await expect(visitor.getByText(/Não consegui identificar/)).toBeVisible();
  await button(visitor, 'Simular sugestão de retirada').click();
  await expect(visitor.getByText('Sugestão simulada')).toBeVisible();
  await expect(staff.locator('article')).toHaveCount(0);
  expect(outgoing.join('')).not.toMatch(/retirar-documento|landmarks|blendshapes|base64/i);
  await button(visitor, 'Confirmar e enviar').click();
  await button(staff, answer).click();
  await button(staff, 'Confirmar e enviar').click();
  await button(visitor, 'Pode repetir a orientação?').click();
  await expect(visitor.getByText('Câmera ligada')).toBeVisible();
  await button(visitor, 'Confirmar e enviar').click();
  await button(staff, answer).click();
  await button(staff, 'Confirmar e enviar').click();
  await button(visitor, 'Entendi, encerrar').click();
  await expect(visitor.getByText(/Entendimento confirmado/)).toBeVisible();
  expect(
    await visitor.evaluate(
      () => (window as Window & { qaTrack: MediaStreamTrack }).qaTrack.readyState,
    ),
  ).toBe('ended');
  await expect(staff.locator('input')).toBeVisible();
  await visitor.close();
});

test('gestão: cadastrar organização e unidade, habilitar, pausar e invalidar o código', async ({
  page,
  browser,
}) => {
  const admin = process.env['Atendimento__Admin'];
  test.skip(!admin, 'Administração desativada no servidor de teste.');
  await page.goto('/atendimento/admin');
  await page.getByLabel('Chave de administração').fill(admin!);
  await button(page, 'Acessar painel').click();
  await page.getByText('Gerenciar organizações').click();
  await page.getByLabel('Nova organização').fill('Unidade de teste');
  await button(page, 'Cadastrar organização').click();
  await button(page, 'Já guardei').click();
  await button(page, '+ Nova unidade').click();
  await page.getByLabel('Nome do balcão').fill('Balcão de teste');
  await page.getByLabel('Responsável pelo piloto').fill('Equipe QA');
  await page.getByLabel('Abertura', { exact: true }).fill('08:00');
  await page.getByLabel('Fechamento', { exact: true }).fill('08:00');
  await page.getByLabel('Dom', { exact: true }).check();
  await page.getByLabel('Sáb', { exact: true }).check();
  await button(page, 'Salvar unidade').click();
  await page.getByLabel('Nome ou identificação do atendente').fill('Operador de teste');
  await button(page, 'Gerar chave do atendente').click();
  const operator = await page.locator('.issued code').innerText();
  await button(page, 'Já guardei').click();
  await button(page, 'Retomar atendimento').click();
  await expect(button(page, 'Pausar atendimento')).toBeVisible();
  const staff = await browser.newPage();
  await staff.goto((await page.getByRole('link', { name: /Abrir tela/ }).getAttribute('href'))!);
  await staff.locator('input').fill(key);
  await button(staff, 'Abrir balcão').click();
  await expect(staff.getByText(/Verifique a chave/)).toBeVisible();
  await staff.locator('input').fill(operator);
  await button(staff, 'Abrir balcão').click();
  await expect(staff.getByTestId('code')).toBeVisible();
  const entry = await staff.locator('.url').innerText();
  await button(page, 'Pausar atendimento').click();
  await expect(staff.getByText('Atendimento encerrado ou expirado.')).toBeVisible();
  await staff.goto(entry);
  await expect(staff.getByRole('heading', { name: 'Atendimento indisponível' })).toBeVisible();
  await expect(staff.locator('input')).toHaveCount(0);
  await staff.close();
  await page.setViewportSize({ width: 320, height: 780 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  const audit = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa'])
    .analyze();
  expect(audit.violations.map((v) => v.id)).toEqual([]);
  await button(page, 'Sair').click();
  await expect(page.getByLabel('Chave de administração')).toHaveValue('');
});
