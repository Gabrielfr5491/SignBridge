import { expect, test } from '@playwright/test';

test.describe('Etapa 7: Estúdio /training LGPD e Tutor Biomecânico', () => {
  test('exige consentimento LGPD, grava sinal em 3s (.glb + dataset), valida faixas Verde/Vermelha em <= 100ms e exclui dados', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';
    const participantId = `e2e-lgpd-${Date.now()}`;

    let capturedClipUrl = '';

    page.on('response', (res) => {
      if (res.url().includes('/api/training/clips/') && res.status() === 200) {
        capturedClipUrl = res.url();
      }
    });

    await page.goto(`${frontendUrl}/training?api=${encodeURIComponent(apiUrl)}`);

    await expect(page.getByTestId('training-record-btn')).toBeDisabled({ timeout: 10_000 });
    await expect(page.getByTestId('training-lock-reason')).toContainText('Confirmar consentimento');

    await page.getByTestId('training-participant-id').fill(participantId);
    await page.getByTestId('training-consent-checkbox').check();
    await page.getByTestId('training-consent-accept').click();

    await expect(page.getByTestId('training-record-btn')).toBeEnabled();

    await page.getByTestId('training-concept-select').selectOption('VERB_HELP');
    await page.getByTestId('training-locale-select').selectOption('LIBRAS-BA');
    await page.getByTestId('training-record-btn').click();

    await expect(page.getByTestId('training-samples-list')).toContainText('LIBRAS-BA', {
      timeout: 15_000,
    });
    await expect(page.getByTestId('training-samples-list')).toContainText('90 quadros');

    await expect
      .poll(
        async () => {
          const text = await page.getByTestId('studio-played-count').textContent();
          return Number(text?.trim() ?? '0');
        },
        {
          message: 'Expected newly captured training .glb clip to play on the 3D avatar',
          timeout: 20_000,
          intervals: [250],
        },
      )
      .toBeGreaterThanOrEqual(1);

    expect(capturedClipUrl).toContain('/api/training/clips/');

    await page.getByTestId('studio-tab-tutor').click();
    await page.getByTestId('tutor-test-mode-summary').click();

    await page.getByTestId('tutor-match-btn').click();
    await expect(page.getByTestId('tutor-overall-band')).toHaveText('Green', { timeout: 5_000 });
    await expect(page.getByTestId('tutor-overall-color')).toHaveText('#10B981');
    const matchLatency = Number((await page.getByTestId('tutor-latency-ms').textContent())?.trim());
    expect(matchLatency).toBeLessThanOrEqual(100);

    await page.getByTestId('tutor-displace-finger-btn').click();
    await expect(page.getByTestId('tutor-overall-band')).toHaveText('Red', { timeout: 5_000 });
    await expect(page.getByTestId('tutor-overall-color')).toHaveText('#EF4444');
    await expect(page.getByTestId('tutor-red-hints')).toContainText('Index');
    await expect(page.locator('#panel-studio-tutor')).toContainText('Dedo Indicador');
    const displacedLatency = Number(
      (await page.getByTestId('tutor-latency-ms').textContent())?.trim(),
    );
    expect(displacedLatency).toBeLessThanOrEqual(100);

    await page.getByTestId('tutor-lefthanded-toggle').click();
    await page.getByTestId('tutor-match-btn').click();
    await expect(page.getByTestId('tutor-overall-band')).toHaveText('Green', { timeout: 5_000 });
    const leftHandedLatency = Number(
      (await page.getByTestId('tutor-latency-ms').textContent())?.trim(),
    );
    expect(leftHandedLatency).toBeLessThanOrEqual(100);

    await page.getByTestId('studio-tab-record').click();
    await page.getByTestId('training-delete-data-btn').click();
    await expect(page.getByTestId('training-delete-status')).toContainText('Excluídos', {
      timeout: 5_000,
    });
    await expect(page.getByTestId('training-samples-list')).toContainText(
      'Nenhuma amostra gravada',
    );

    const deletedClipCheck = await page.request.get(capturedClipUrl);
    expect(deletedClipCheck.status()).toBe(404);

    expect(pageErrors).toEqual([]);
  });
});
