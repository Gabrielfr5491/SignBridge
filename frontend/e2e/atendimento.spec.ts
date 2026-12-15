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
    await expect(page.getByText('Ver demonstração')).toBeVisible();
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
  await expect(page.getByText('Como funciona')).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/#como-funciona$/);
  await page.getByText('Experimentar atendimento').click();
  await page.getByText('Entrada da unidade').click();
  await expect(page.locator('input')).toHaveValue('');
});
