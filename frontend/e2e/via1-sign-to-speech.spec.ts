import { expect, test } from '@playwright/test';

test.describe('Via 1: Sinais para Texto e Voz', () => {
  test('traduz AJUDAR direcional (1S->2S e 2S->1S) em pt-BR e en-US com captura ao lado do resultado', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/translator?api=${encodeURIComponent(apiUrl)}`);

    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20_000,
    });

    await page.getByTestId('mode-sign-to-text').click();
    await expect(page.getByTestId('start-btn')).toBeVisible();
    await expect(page.getByTestId('via1-refined-sentence')).toBeHidden();
    await expect(page.getByTestId('via1-draft-input')).toBeVisible();

    const captureBox = await page.getByTestId('start-btn').boundingBox();
    const resultBox = await page.getByTestId('via1-draft-input').boundingBox();
    expect(captureBox).not.toBeNull();
    expect(resultBox).not.toBeNull();
    if (captureBox && resultBox) {
      expect(resultBox.x).toBeGreaterThan(captureBox.x);
    }

    await page.getByTestId('via1-examples-drawer').locator('summary').click();
    await page.getByTestId('via1-demo-help-1s2s').click();

    await expect(page.getByTestId('via1-provisional-gloss')).toHaveText('AJUDAR', {
      timeout: 5_000,
    });
    await expect(page.getByTestId('via1-directional-vector')).toHaveText('1S_TO_2S');
    await expect(page.getByTestId('via1-refined-sentence')).toHaveText('Eu te ajudo.', {
      timeout: 10_000,
    });
    await expect(page.getByTestId('via1-draft-input')).toHaveValue('Eu te ajudo.');

    await page.getByTestId('via1-demo-help-2s1s').click();
    await expect(page.getByTestId('via1-directional-vector')).toHaveText('2S_TO_1S');
    await expect(page.getByTestId('via1-refined-sentence')).toHaveText('Você me ajuda.', {
      timeout: 10_000,
    });
    await expect(page.getByTestId('via1-draft-input')).toHaveValue('Você me ajuda.');

    await page.getByTestId('via1-language-drawer').locator('summary').click();
    await page.getByTestId('via1-target-lang').selectOption('en-US');
    await page.getByTestId('via1-demo-help-1s2s').click();
    await expect(page.getByTestId('via1-refined-sentence')).toHaveText('I help you.', {
      timeout: 10_000,
    });
    await expect(page.getByTestId('via1-draft-input')).toHaveValue('I help you.');

    await page.getByTestId('via1-confirm-btn').click();
    await expect(page.getByTestId('via1-confirmed-list')).toContainText('I help you.');
    expect(pageErrors).toEqual([]);
  });
});
