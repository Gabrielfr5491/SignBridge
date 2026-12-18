import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const api = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';
test('hospital em dois aparelhos: convite, vídeo bidirecional sem áudio, texto e saída', async ({
  context,
}) => {
  await context.addInitScript((url) => {
    Object.assign(window, { __SIGNBRIDGE_CONFIG__: { apiBaseUrl: url } });
  }, api);
  const a = await context.newPage();
  const b = await context.newPage();
  await a.goto(base + '/demonstracao/ao-vivo');
  await a.getByLabel('Onde será a conversa?').selectOption('hospital');
  await a.getByRole('button', { name: 'Criar convite' }).click();
  const input = a.getByLabel('Link de entrada');
  await expect(input).toBeVisible({ timeout: 15000 });
  const link = await input.inputValue();
  expect(link).toMatch(/cenario=hospital&papel=equipe#sb-[a-f0-9]{32}$/);
  await b.goto(link);
  await b.getByText('Entrar na conversa').click();
  for (const page of [a, b]) {
    await expect(page.getByRole('button', { name: 'Ligar câmera' })).toBeVisible({
      timeout: 15000,
    });
    await expect(page.getByTestId('live-local')).toBeHidden();
  }
  await a.getByText('Tenho uma consulta marcada. Onde faço a entrada?').click();
  await expect(b.getByRole('log')).not.toContainText('Tenho uma consulta');
  await a.getByText('Enviar mensagem').click();
  await expect(b.getByRole('log')).toContainText('Tenho uma consulta');
  await b
    .getByRole('textbox', { name: 'Mensagem' })
    .fill('Posso sinalizar o caminho até a recepção.');
  await b.getByText('Enviar mensagem').click();
  await expect(a.getByRole('log')).toContainText('Posso sinalizar');
  for (const page of [a, b]) {
    await page.getByRole('button', { name: 'Ligar câmera' }).click();
    await expect(page.getByTestId('live-local')).toBeVisible();
  }
  for (const page of [a, b]) {
    await expect
      .poll(
        () =>
          page
            .getByTestId('live-remote')
            .evaluate(
              (v: HTMLVideoElement) =>
                v.videoWidth > 0 &&
                v.currentTime > 0 &&
                (v.srcObject as MediaStream)?.getAudioTracks().length === 0,
            ),
        { timeout: 15000 },
      )
      .toBe(true);
  }
  await b.getByRole('button', { name: 'Encerrar atendimento' }).click();
  await expect(a.getByText(/A outra pessoa saiu/)).toBeVisible({ timeout: 10000 });
  for (const page of [a, b]) {
    await expect(page.getByTestId('live-local')).toHaveCount(0);
    await expect(page.getByRole('log')).toHaveCount(0);
  }
});

test('entrada móvel mantém o convite na primeira tela, papel e câmera desligada', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(base + '/demonstracao/ao-vivo?cenario=farmacia&papel=equipe');
  const scenario = page.getByLabel('Onde será a conversa?');
  await expect(scenario).toHaveValue('farmacia');
  await expect(page.getByRole('button', { name: /Atendente/ })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await scenario.selectOption('recepcao');
  await expect(scenario).toHaveValue('recepcao');
  await expect(page.getByRole('button', { name: 'Criar convite' })).toBeInViewport();
  await expect(page.locator('video')).toHaveCount(0);
  await page.goto(
    base +
      '/demonstracao/ao-vivo?cenario=faculdade&papel=visitante#sb-0123456789abcdef0123456789abcdef',
  );
  await expect(page.getByRole('heading', { name: 'Faculdade em Libras' })).toBeVisible();
  await expect(page.getByText('Você entra como visitante.')).toBeVisible();
  await expect(scenario).toHaveCount(0);
  await expect(page.locator('video')).toHaveCount(0);
  await page.goto(base + '/demonstracao/ao-vivo#invalido');
  await expect(page.getByText(/link está incompleto/)).toBeVisible();
});
