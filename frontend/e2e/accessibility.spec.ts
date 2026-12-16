import { expect, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

test.use({ baseURL: process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200' });

test('preferências de leitura acompanham a navegação e voltam ao padrão pelo teclado', async ({
  page,
}) => {
  await page.emulateMedia({ colorScheme: 'dark' });
  await page.goto('/');
  const root = page.locator('html');
  const launcher = page.getByRole('button', { name: 'Acessibilidade', exact: true });
  await expect(root).toHaveCSS('color-scheme', 'dark');
  await launcher.focus();
  await page.keyboard.press('Enter');
  const panel = page.getByRole('dialog', { name: 'Acessibilidade' });
  await expect(panel).toBeVisible();
  await expect(panel.getByRole('radio', { name: 'Sistema' })).toBeChecked();
  await panel.getByRole('radio', { name: 'Claro' }).check();
  await expect(root).toHaveCSS('color-scheme', 'light');
  await panel.getByRole('radio', { name: 'Escuro' }).check();
  await page.emulateMedia({ colorScheme: 'light' });
  await expect(root).toHaveCSS('color-scheme', 'dark');
  await panel.getByRole('button', { name: 'Aumentar letras' }).click();
  await panel.getByRole('button', { name: 'Aumentar letras' }).click();
  for (const option of await panel.getByRole('switch').all()) await option.click();
  await expect(root).toHaveCSS('font-size', '20px');
  await expect(page.locator('body')).toHaveCSS('background-color', 'rgb(0, 0, 0)');
  await expect(panel.getByRole('switch', { name: 'Alto contraste' })).toBeChecked();
  const results = await new AxeBuilder({ page })
    .include('dialog[open]')
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
  await page.keyboard.press('Escape');
  await expect(launcher).toBeFocused();
  await page.getByTestId('nav-training-link').click();
  await expect(page.locator('main h1')).toHaveText('Tutor de sinais');
  await page.reload();
  await expect(page.locator('main h1')).toHaveText('Tutor de sinais');
  await expect(root).toHaveCSS('color-scheme', 'dark');
  await expect(root).toHaveCSS('font-size', '20px');
  await expect(page.locator('body')).toHaveCSS('font-family', /Arial/);
  await expect(page.locator('.brand')).toHaveCSS('text-decoration-line', 'underline');
  await expect(root).toHaveClass(/a11y-motion/);
  await launcher.click();
  await panel.getByRole('button', { name: 'Restaurar padrão' }).click();
  await expect(panel.getByRole('radio', { name: 'Sistema' })).toBeChecked();
  await expect(panel.locator('input[type=checkbox]:checked')).toHaveCount(0);
  await panel.getByRole('button', { name: 'Concluir' }).click();
  await expect(root).toHaveCSS('font-size', '16px');
  await expect(root).toHaveCSS('color-scheme', 'light');
});

test('painel e páginas cabem em 320 px com texto a 200% e espaçamento ampliado', async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 780 });
  await page.goto('/');
  const launcher = page.getByRole('button', { name: 'Acessibilidade', exact: true });
  await launcher.click();
  await page.getByRole('switch', { name: /Mais espaço/ }).click();
  const bigger = page.getByRole('button', { name: 'Aumentar letras' });
  for (let i = 0; i < 5; i++) await bigger.click();
  await expect(bigger).toBeDisabled();
  await expect(page.locator('dialog output')).toHaveText('200%');
  expect(await page.locator('dialog').evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true);
  await page.keyboard.press('Escape');
  for (const path of [
    '/',
    '/translator?webgl=0',
    '/training',
    '/room',
    '/demonstracao',
    '/atendimento/equipe',
    '/atendimento/recepcao',
    '/atendimento/admin',
    '/atendimento/indisponivel',
  ]) {
    await page.goto(path);
    await expect(page.locator('main h1')).toBeVisible();
    await expect(launcher).toBeVisible();
    await page.evaluate(() => document.fonts.ready);
    await expect(page.locator('html')).toHaveCSS('font-size', '32px');
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
      path,
    ).toBeLessThanOrEqual(320);
  }
});
