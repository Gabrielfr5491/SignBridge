import { expect, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    Object.assign(window, { __SIGNBRIDGE_CONFIG__: { apiBaseUrl: '' } });
  });
  await page.route('**/api/atendimento/config', (route) =>
    route.fulfill({ json: { enabled: true } }),
  );
  await page.route('**/api/atendimento/unidades/demo', (route) =>
    route.fulfill({
      json: {
        id: 'demo',
        name: 'Recepção de teste',
        organization: 'Unidade fictícia',
        zone: 'America/Bahia',
        opens: '08:00',
        closes: '17:00',
        days: 127,
        simulation: true,
        camera: false,
        version: 'test',
        status: 'open',
        media: null,
        items: [
          {
            id: 'documento',
            question: 'Onde retiro meu documento?',
            reply: 'balcao',
            answer: 'Balcão 2',
          },
        ],
      },
    }),
  );
});

const offline = 'webgl=0&api=http%3A%2F%2F127.0.0.1%3A59999';

test('mantém a ordem aprovada na home e leva ao Atendimento a partir do Tradutor', async ({
  page,
}) => {
  await page.goto(base + '/?' + offline);
  await expect(page.locator('main > section#como-funciona')).toBeVisible();
  await expect(
    page
      .locator('main > section[id]')
      .evaluateAll((sections) =>
        sections
          .map((section) => section.id)
          .filter((id) => id === 'onde-usar' || id === 'como-funciona'),
      ),
  ).resolves.toEqual(['onde-usar', 'como-funciona']);
  await page.getByTestId('landing-cta-translator').click();
  await expect(page.getByRole('navigation', { name: 'Navegação principal' })).toBeVisible();
  await expect(page.getByTestId('nav-translator-link')).toHaveAttribute('aria-current', 'page');
  await page.getByRole('link', { name: 'Atendimento', exact: true }).click();
  await expect(page).toHaveURL(/\/demonstracao\?/);
  await expect(page.getByRole('heading', { name: 'Experimente em duas telas' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Entrada da unidade' })).toBeVisible();
});

test('identidade clara, foco e acessibilidade nas telas internas', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.emulateMedia({ colorScheme: 'dark', reducedMotion: 'reduce' });

  for (const path of [
    '/translator',
    '/training',
    '/room',
    '/demonstracao',
    '/atendimento/recepcao',
    '/atendimento/equipe',
    '/atendimento/admin',
  ]) {
    await page.goto(base + path + '?' + offline);
    await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      391,
    );
    expect(await page.evaluate(() => getComputedStyle(document.body).fontFamily)).toContain(
      'Manrope',
    );
    await expect(page.locator('body')).toHaveCSS('transition-duration', '0s');
    await expect(page.locator('body')).toHaveCSS('color', 'rgb(243, 246, 255)');
    await page.keyboard.press('Tab');
    await expect(page.getByRole('link', { name: 'Ir para o conteúdo principal' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.locator('#main-content')).toBeFocused();
    const result = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21aa'])
      .analyze();
    expect(result.violations, path).toEqual([]);
  }
});
