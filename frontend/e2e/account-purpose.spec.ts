import { expect, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

test('account landing distinguishes team, personal and guest access on desktop and mobile', async ({
  page,
}) => {
  await page.addInitScript((url) => {
    Object.assign(window, { __SB_PUBLIC__: { url, key: 'sb_publishable_test' } });
  }, base + '/auth-purpose-fixture');
  await page.route('**/auth-purpose-fixture/**', (route) => route.abort());
  for (const width of [1280, 390, 320]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto(base + '/conta');
    await expect(
      page.getByRole('heading', { name: 'Entre no SignBridge', exact: true }),
    ).toBeVisible();
    await expect(page.getByRole('radio', { name: /Empresa ou equipe/ })).toBeChecked();
    await expect(
      page.getByRole('heading', { name: 'Organize o atendimento da sua empresa' }),
    ).toBeVisible();
    await expect(page.getByRole('link', { name: 'Tenho um convite' })).toHaveAttribute(
      'href',
      '/convite',
    );
    await page.getByRole('radio', { name: /Uso pessoal/ }).check();
    await expect(
      page.getByRole('heading', { name: 'Seu aprendizado em Libras, organizado' }),
    ).toBeVisible();
    await expect(page.getByText(/prática ficam disponíveis mesmo sem login/)).toBeVisible();
    await page.getByRole('button', { name: 'Criar conta', exact: true }).click();
    await expect(page.getByRole('heading', { name: 'Crie sua conta' })).toBeVisible();
    await expect(page.getByLabel('Senha', { exact: true })).toHaveAttribute('minlength', '10');
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      width,
    );
    const results = await new AxeBuilder({ page })
      .include('main#main-content')
      .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
      .analyze();
    expect(results.violations).toEqual([]);
  }
  await page.getByRole('link', { name: 'Tenho um convite' }).click();
  await expect(page).toHaveURL(/\/convite/);
});
