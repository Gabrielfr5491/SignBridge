import { expect, test } from '@playwright/test';

const frontend = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const api = 'https://signbridge-status-test.onrender.com';

test.beforeEach(async ({ page }) => {
  await page.addInitScript((origin) => {
    Object.assign(window, { __SIGNBRIDGE_CONFIG__: { apiBaseUrl: origin } });
  }, api);
});

test('é possível verificar a conexão de novo sem perder o texto digitado', async ({ page }) => {
  let available = false;
  await page.route(api + '/health', (route) =>
    available ? route.fulfill({ json: { status: 'ok' } }) : route.fulfill({ status: 404 }),
  );
  await page.goto(frontend + '/translator?webgl=0');
  const badge = page.getByTestId('api-health-pill');
  await expect(badge).toHaveText('Serviço: Offline');
  const input = page.getByTestId('via2-text-input');
  await input.fill('Meu rascunho');
  available = true;
  const check = page.getByRole('button', { name: 'Verificar conexão' });
  await check.focus();
  await page.keyboard.press('Enter');
  await expect(badge).toHaveText('Serviço: Online');
  await expect(check).toBeFocused();
  await expect(input).toHaveValue('Meu rascunho');
});

test('o rodapé se recupera quando o navegador volta a ficar online', async ({ page }) => {
  let available = false;
  await page.route(api + '/health', (route) =>
    available ? route.fulfill({ json: { status: 'ok' } }) : route.fulfill({ status: 404 }),
  );
  await page.goto(frontend + '/translator?mode=sign-to-text');
  const badge = page.getByTestId('api-health-pill');
  await expect(badge).toHaveText('Serviço: Offline');
  available = true;
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await expect(badge).toHaveText('Serviço: Online');
});

test('avisa quando a rede cai e preserva a mensagem ao reconectar', async ({ page, context }) => {
  await page.route(api + '/health', (route) => route.fulfill({ json: { status: 'ok' } }));
  await page.goto(frontend + '/translator?webgl=0');
  const badge = page.getByTestId('api-health-pill');
  await expect(badge).toHaveText('Serviço: Online');
  const input = page.getByTestId('via2-text-input');
  await input.fill('Ainda estou escrevendo');
  await context.setOffline(true);
  await expect(badge).toHaveText('Serviço: Offline');
  await context.setOffline(false);
  await expect(badge).toHaveText('Serviço: Online');
  await expect(input).toHaveValue('Ainda estou escrevendo');
});
