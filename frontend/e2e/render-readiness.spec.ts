import { expect, test } from '@playwright/test';

const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const render = 'https://signbridge-test.onrender.com';

test.beforeEach(async ({ page }) => {
  await page.addInitScript((origin) => {
    Object.assign(window, { __SIGNBRIDGE_CONFIG__: { apiBaseUrl: origin } });
  }, render);
});

test('a home se recupera de HTML e 503 sem anunciar falso Offline', async ({ page }) => {
  let attempts = 0;
  await page.route(render + '/health', async (route) => {
    attempts++;
    if (attempts === 1)
      return route.fulfill({ contentType: 'text/html', body: '<h1>Loading</h1>' });
    if (attempts === 2) return route.fulfill({ status: 503 });
    return route.fulfill({ json: { status: 'ok' } });
  });
  await page.goto(frontendUrl);
  const health = page.getByTestId('api-health-pill');
  await expect(health).toContainText('Iniciando');
  await expect(page.getByTestId('landing-offline-badge')).toHaveCount(0);
  await expect(health).toContainText('Online', { timeout: 10_000 });
  expect(attempts).toBe(3);
});

test('o balcão espera a inicialização e nunca contorna a API configurada', async ({ page }) => {
  let attempts = 0;
  await page.route(render + '/health', (route) => route.fulfill({ json: { status: 'ok' } }));
  await page.route(render + '/api/atendimento/config', (route) => {
    attempts++;
    return attempts === 1
      ? route.fulfill({ status: 503 })
      : route.fulfill({ json: { enabled: true } });
  });
  await page.route(render + '/api/atendimento/unidades/demo', (route) =>
    route.fulfill({
      json: {
        id: 'demo',
        name: 'Recepção fictícia',
        organization: 'Demonstração',
        status: 'open',
        simulation: true,
        items: [{ id: 'retirar-documento', question: 'Onde retiro meu documento?' }],
      },
    }),
  );
  await page.goto(frontendUrl + '/atendimento/equipe');
  await expect(page.getByText('Iniciando o atendimento…', { exact: false })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Acesso da equipe' })).toBeVisible({
    timeout: 10_000,
  });
  expect(attempts).toBe(2);
});

test('atendimento explicitamente desabilitado continua fechado', async ({ page }) => {
  let attempts = 0;
  await page.route(render + '/health', (route) => route.fulfill({ json: { status: 'ok' } }));
  await page.route(render + '/api/atendimento/config', (route) => {
    attempts++;
    return route.fulfill({ json: { enabled: false } });
  });
  await page.goto(frontendUrl + '/atendimento/equipe');
  await expect(page.getByRole('heading', { name: 'Atendimento indisponível' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Tentar novamente' })).toHaveCount(0);
  expect(attempts).toBe(1);
});

test('uma falha permite tentar de novo na mesma entrada', async ({ page }) => {
  let recovery = false;
  await page.route(render + '/health', (route) => route.fulfill({ json: { status: 'ok' } }));
  await page.route(render + '/api/atendimento/config', (route) =>
    recovery ? route.fulfill({ json: { enabled: false } }) : route.fulfill({ status: 503 }),
  );
  await page.goto(frontendUrl + '/atendimento/equipe');
  const retry = page.getByRole('link', { name: 'Tentar novamente' });
  await expect(retry).toHaveAttribute('href', '/atendimento/equipe', { timeout: 10_000 });
  recovery = true;
  await retry.click();
  await expect(page.getByRole('heading', { name: 'Atendimento indisponível' })).toBeVisible();
  await expect(retry).toHaveCount(0);
});
