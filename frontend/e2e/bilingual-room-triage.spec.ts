import { expect, test } from '@playwright/test';

test.describe('Etapa 8: Via 3 LIBRAS <-> ASL, Sala WebRTC PiP e Assistência à Triagem Médica', () => {
  test('traduz LIBRAS -> ASL entre duas abas em <= 250ms com blendshapes, sobrevive a falha TURN e exige consentimento na triagem', async ({
    context,
  }) => {
    const pageErrors: string[] = [];
    const pageA = await context.newPage();
    const pageB = await context.newPage();

    pageA.on('pageerror', (err) => {
      pageErrors.push(`tabA: ${err.message}`);
    });
    pageB.on('pageerror', (err) => {
      pageErrors.push(`tabB: ${err.message}`);
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';
    const roomId = `e2e-room-${Date.now()}`;

    let helpClipLoaded = false;
    pageB.on('response', (res) => {
      if (res.url().includes('/api/clips/concepts/verb_help.glb') && res.status() === 200) {
        helpClipLoaded = true;
      }
    });

    await pageA.goto(
      `${frontendUrl}/room?api=${encodeURIComponent(apiUrl)}&room=${encodeURIComponent(roomId)}&locale=LIBRAS-BR&name=PacienteBR`,
    );
    await pageB.goto(
      `${frontendUrl}/room?api=${encodeURIComponent(apiUrl)}&room=${encodeURIComponent(roomId)}&locale=ASL-US&name=MedicoUS`,
    );

    await expect(pageA.getByTestId('room-name-input')).toBeVisible();
    await expect(pageA.getByTestId('room-expand-avatar-btn')).toBeHidden();
    await pageA.getByTestId('room-name-input').fill('PacienteBR');
    await pageB.getByTestId('room-name-input').fill('MedicoUS');
    await expect(pageA.getByTestId('room-id-input')).toHaveValue(roomId);
    await expect(pageB.getByTestId('room-id-input')).toHaveValue(roomId);

    await pageA.getByTestId('room-join-btn').click();
    await pageB.getByTestId('room-join-btn').click();
    await expect(pageA.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20000,
    });
    await expect(pageB.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20000,
    });

    await pageB.getByTestId('room-expand-avatar-btn').click();
    await expect(pageB.getByTestId('room-expand-avatar-btn')).toHaveAttribute(
      'aria-pressed',
      'true',
    );

    await pageA.getByTestId('room-test-drawer-summary').click();
    await pageB.getByTestId('room-test-drawer-summary').click();

    await expect(pageA.getByTestId('room-connection-status')).toHaveText('connected', {
      timeout: 10_000,
    });
    await expect(pageB.getByTestId('room-connection-status')).toHaveText('connected', {
      timeout: 10_000,
    });
    await expect(pageA.getByTestId('room-participants-count')).toHaveText('2', {
      timeout: 10_000,
    });
    await expect(pageB.getByTestId('room-participants-count')).toHaveText('2', {
      timeout: 10_000,
    });

    // Envio LIBRAS-BR -> ASL-US (VERB_HELP com expressão facial de pergunta)
    await pageA.getByTestId('room-concept-select').selectOption('VERB_HELP');
    await pageA.getByTestId('room-direction-select').selectOption('1S_TO_2S');
    await pageA.getByTestId('room-expression-select').selectOption('question');
    await pageA.getByTestId('room-send-sign-btn').click();

    await expect(pageB.getByTestId('room-subtitle')).toContainText('HELP', { timeout: 5_000 });

    const pivotLatencyMs = Number(
      (await pageB.getByTestId('room-pivot-latency-ms').textContent())?.trim() ?? '9999',
    );
    expect(pivotLatencyMs).toBeLessThanOrEqual(250);

    const relayedPeak = Number(
      (await pageB.getByTestId('room-live-blendshape-peak').textContent())?.trim() ?? '0',
    );
    expect(relayedPeak).toBeGreaterThan(0.5);

    await expect
      .poll(
        async () => {
          const count = await pageB.getByTestId('room-pip-played-count').textContent();
          return Number(count?.trim() ?? '0');
        },
        {
          message: 'Expected PiP 3D avatar to play ASL HELP clip on tab B',
          timeout: 20_000,
          intervals: [200],
        },
      )
      .toBeGreaterThanOrEqual(1);

    expect(helpClipLoaded).toBe(true);

    // Simular falha TURN/ICE na aba B -> legendas/avatar continuam funcionais
    await pageB.getByTestId('room-simulate-turn-fail-btn').click();
    await expect(pageB.getByTestId('room-webrtc-state')).toHaveText('degraded-subtitles-only');

    await pageA.getByTestId('room-concept-select').selectOption('NOUN_WATER');
    await pageA.getByTestId('room-send-sign-btn').click();
    await expect(pageB.getByTestId('room-subtitle')).toContainText('WATER', { timeout: 5_000 });

    // Painel médico recolhido por padrão: abrir gaveta opcional para validação
    await pageB.getByTestId('room-triage-drawer-summary').click();
    await expect(pageB.getByTestId('triage-disclaimer')).toContainText('não realiza diagnóstico');
    await expect(pageB.getByTestId('triage-demo-left-chest')).toBeDisabled();

    await pageB.getByTestId('triage-consent-checkbox').check();
    await expect(pageB.getByTestId('triage-demo-left-chest')).toBeEnabled();
    await pageB.getByTestId('triage-demo-left-chest').click();

    await expect(pageB.getByTestId('triage-alert-banner')).toContainText('dor torácica esquerda', {
      timeout: 12_000,
    });
    await expect(pageB.getByTestId('triage-confirmation-status')).toContainText('Pendente');

    await pageB.getByTestId('triage-confirm-btn').click();
    await expect(pageB.getByTestId('triage-confirmation-status')).toContainText('Confirmado');

    expect(pageErrors).toEqual([]);
  });
});
