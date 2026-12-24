import { expect, test } from '@playwright/test';

const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

test.describe('Fluxos principais, fallbacks sem 3D, linguagem e Room Beta', () => {
  test('demo sem WebGL exibe vídeo revisado em Libras, trata fora de cobertura, resolve ambiguidade e integra Tradutor → Tutor', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/translator?webgl=0&api=${encodeURIComponent(apiUrl)}`);

    // Marca e título do palco sem confundir o avatar com um intérprete.
    await expect(page.locator('img.sb-brand-svg')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Palco de sinais' })).toBeVisible();
    await expect(page.locator('body')).not.toContainText('Intérprete 3D');

    await expect(page.getByTestId('avatar-stage-state')).toHaveText('Avatar 3D indisponível', {
      timeout: 15_000,
    });
    await expect(page.getByTestId('stage-demo-thumbnail')).toBeVisible();
    await expect(page.getByTestId('avatar-unavailable-overlay')).not.toContainText('WebGL');

    // Experimentar primeira demonstração sem WebGL -> vídeo 2D revisado com legenda .vtt
    await page.getByTestId('fallback-demo-btn').click();
    const fallbackVideo = page.getByTestId('libras-fallback-video');
    await expect(fallbackVideo).toBeVisible({ timeout: 15_000 });
    await expect(fallbackVideo).toHaveAttribute('src', /\.webm$/);
    await expect(fallbackVideo.locator('track[kind="captions"]')).toHaveAttribute('src', /\.vtt$/);

    // Frase fora de cobertura não inventa sinais nem trata texto como sinalização
    const input = page.getByTestId('via2-text-input');
    await input.fill('frase inventada sem cobertura atual');
    await page.getByTestId('via2-translate-btn').click();
    await expect(page.getByTestId('libras-uncovered-notice')).toContainText(
      'Ainda não temos esta frase em Libras',
      { timeout: 15_000 },
    );

    // Contexto sob demanda para termo ambíguo ("Vou ao banco")
    await input.fill('Vou ao banco');
    await page.getByTestId('via2-translate-btn').click();
    await expect(page.getByTestId('via2-ambiguity-box')).toContainText(
      'Banco financeiro ou banco para sentar?',
      { timeout: 15_000 },
    );
    await page.getByTestId('via2-ambiguity-option-BANK_SEAT').click();
    await expect(page.getByTestId('via2-gloss-list')).toContainText('Banco para sentar', {
      timeout: 15_000,
    });

    // Horário em sinais, e palavra sem sinal preservada em texto com indicação clara do trecho
    await input.fill('Quero o xpto às 14h');
    await page.getByTestId('via2-translate-btn').click();
    await expect(page.getByTestId('via2-gloss-list')).toContainText('HORA', { timeout: 15_000 });
    await expect(page.getByTestId('via2-coverage-notice')).toContainText('xpto');
    await expect(page.getByTestId('via2-coverage-notice')).not.toContainText('14h');

    // Fluxo unificado: escolha/tradução de frase -> tocar em um sinal -> praticar no Tutor
    await input.fill('Quero água, por favor');
    await page.getByTestId('via2-translate-btn').click();
    const practiceBtn = page.getByTestId('practice-sign-VERB_WANT');
    await expect(practiceBtn).toBeVisible({ timeout: 15_000 });
    await practiceBtn.click();

    await expect(page).toHaveURL(/\/training/);
    await expect(page.getByTestId('tutor-reviewed-lessons').locator('button')).toHaveCount(5);
    await expect(page.getByTestId('tutor-human-status')).toHaveText('Ainda não avaliado');

    // Avaliar postura próxima e depois ajuste único em português claro
    await page.getByTestId('tutor-test-mode-summary').click();
    await page.getByTestId('tutor-match-btn').click();
    await expect(page.getByTestId('tutor-human-status')).toContainText(
      'A posição da mão está próxima da referência',
      { timeout: 15_000 },
    );

    await page.getByTestId('tutor-displace-finger-btn').click();
    const instruction = page.getByTestId('tutor-primary-instruction');
    await expect(instruction).toContainText('Indicador', { timeout: 15_000 });
    await expect(instruction).not.toContainText('RightHandIndex1');
    await expect(instruction).not.toContainText('#');

    // Variante regional sem referência local não usa vídeo ou comparação de outra variante.
    await page.getByTestId('tutor-locale-select').selectOption('LIBRAS-BA');
    await expect(page.getByTestId('tutor-variant-provenance')).toContainText('Bahia', {
      timeout: 15_000,
    });
    await expect(page.getByTestId('tutor-unavailable')).toBeVisible();
    await expect(page.getByTestId('tutor-displace-finger-btn')).toHaveCount(0);

    expect(pageErrors).toEqual([]);
  });

  test('câmera honestidade (Via 1), revisão de rascunho antes da fala e Sala Beta com atalhos e fallback', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/translator?api=${encodeURIComponent(apiUrl)}`);

    await page.getByTestId('mode-sign-to-text').click();
    await expect(page.getByTestId('via1-speak-confirmed-btn')).toHaveText(
      'Confirmar e falar em voz',
    );
    await expect(page.getByTestId('via1-speak-confirmed-btn')).toBeDisabled();

    // Estados explícitos quando a câmera não deve afirmar tradução completa
    await page.getByTestId('via1-camera-states-summary').click();
    await page.getByTestId('via1-sim-out-of-frame').click();
    await expect(page.getByTestId('via1-recognition-state')).toHaveText('Mãos fora do quadro');

    await page.getByTestId('via1-sim-unrecognized').click();
    await expect(page.getByTestId('via1-recognition-state')).toHaveText('Não reconheci este sinal');

    await page.getByTestId('via1-sim-partial').click();
    await expect(page.getByTestId('via1-recognition-state')).toHaveText('Resultado parcial');

    // Corrigir rascunho ("Quero água." -> "Não quero água.") antes de confirmar
    await page.getByTestId('via1-examples-drawer').locator('summary').click();
    await page.getByTestId('via1-demo-want-water').click();
    await expect(page.getByTestId('via1-refined-sentence')).toContainText('Eu quero água.', {
      timeout: 15_000,
    });
    await page.getByTestId('via1-draft-input').fill('Não quero água.');
    await page.getByTestId('via1-confirm-btn').click();
    await expect(page.getByTestId('via1-confirmed-list')).toContainText('Não quero água.');

    // Sala Beta: lobby 2 colunas, atribuição de autor + atalhos visuais + modo tradutor indisponível
    await page.getByTestId('nav-room-link').click();
    await expect(page).toHaveURL(/\/room/);
    await expect(page.getByTestId('room-lobby-preview')).toBeVisible();

    await page.getByTestId('room-name-input').fill('Dra. Ana');
    await page.getByTestId('room-id-input').fill('produto-' + Date.now());
    await page.getByTestId('room-join-btn').click();
    await expect(page.getByTestId('room-subtitle')).toBeVisible({ timeout: 15_000 });

    await page.getByTestId('room-shortcut-repeat').click();
    await expect(page.getByTestId('room-chat-list')).toContainText('Pode repetir?', {
      timeout: 15_000,
    });

    await page.getByTestId('room-test-drawer-summary').click();
    await page.getByTestId('room-send-sign-btn').click();
    await expect(page.getByTestId('room-caption-speaker')).not.toBeEmpty({ timeout: 15_000 });
    await expect(page.getByTestId('room-caption-origin')).toBeVisible();

    await page.getByTestId('room-simulate-translator-down-btn').click();
    await expect(page.getByTestId('room-translator-down-banner')).toContainText('chat de texto');
    await expect(page.getByTestId('room-chat-panel')).toBeVisible();

    expect(pageErrors).toEqual([]);
  });
});
