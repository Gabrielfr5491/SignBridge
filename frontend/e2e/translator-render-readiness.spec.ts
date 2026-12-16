import { expect, test } from '@playwright/test';

const frontend = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const render = 'https://signbridge-test.onrender.com';

test.beforeEach(async ({ page }) => {
  await page.addInitScript((origin) => {
    Object.assign(window, { __SIGNBRIDGE_CONFIG__: { apiBaseUrl: origin } });
  }, render);
});

test('a primeira tradução espera o Render e envia a frase só uma vez', async ({ page }) => {
  let awake = false;
  let translations = 0;
  await page.route(render + '/health', (route) =>
    awake ? route.fulfill({ json: { status: 'ok' } }) : route.fulfill({ status: 503 }),
  );
  await page.route(render + '/api/translate/text-to-sign', (route) => {
    translations++;
    expect(route.request().postDataJSON().text).toBe('Uma frase de teste.');
    return route.fulfill({
      json: {
        targetSignLocale: 'LIBRAS-BR',
        engine: 'test',
        coverageStatus: 'UNCOVERED',
        items: [],
      },
    });
  });
  await page.goto(frontend + '/translator?webgl=0');
  await page.getByTestId('via2-text-input').fill('Uma frase de teste.');
  await page.getByTestId('via2-translate-btn').click();
  await expect(page.getByText(/Iniciando o serviço de tradução/)).toBeVisible();
  expect(translations).toBe(0);
  awake = true;
  await expect.poll(() => translations).toBe(1);
  await expect(page.getByTestId('api-health-pill')).toContainText('Online');
});

test('reconhecimento espera a API, e falha do hub não declara API offline', async ({ page }) => {
  let awake = false;
  let connections = 0;
  await page.route(render + '/health', (route) =>
    awake ? route.fulfill({ json: { status: 'ok' } }) : route.fulfill({ status: 503 }),
  );
  await page.route(render + '/hubs/sign/negotiate?*', (route) => {
    connections++;
    return route.fulfill({ status: 503 });
  });
  await page.goto(frontend + '/translator?mode=sign-to-text');
  await page.getByTestId('start-btn').click();
  await expect(page.getByText(/Iniciando o serviço de reconhecimento/)).toBeVisible();
  expect(connections).toBe(0);
  awake = true;
  await expect(page.getByText(/Serviço de reconhecimento indisponível/)).toBeVisible();
  expect(connections).toBeGreaterThan(0);
  await expect(page.getByTestId('api-health-pill')).toContainText('Online');
});

test('mudar de modo durante a espera cancela a tentativa de conexão da câmera', async ({
  page,
}) => {
  let awake = false;
  let connections = 0;
  await page.route(render + '/health', (route) =>
    awake ? route.fulfill({ json: { status: 'ok' } }) : route.fulfill({ status: 503 }),
  );
  await page.route(render + '/hubs/sign/negotiate?*', (route) => {
    connections++;
    return route.abort();
  });
  await page.goto(frontend + '/translator?mode=sign-to-text');
  await page.getByTestId('start-btn').click();
  await expect(page.getByText(/Iniciando o serviço de reconhecimento/)).toBeVisible();
  await page.getByTestId('mode-text-to-sign').click();
  awake = true;
  await expect(page.getByTestId('api-health-pill')).toContainText('Online');
  expect(connections).toBe(0);
});
