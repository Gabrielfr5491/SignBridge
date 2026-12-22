import { expect, test } from '@playwright/test';

const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const offlineApiUrl = 'http://127.0.0.1:59999';

test.describe('Jornada completa com API desligada e sem WebGL', () => {
  test('home simples -> exemplo opcional -> Tutor -> Sala Beta offline', async ({ page }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/?webgl=0&api=${encodeURIComponent(offlineApiUrl)}`);

    // 1. A entrada mostra o avatar parado; o vídeo só toca quando a pessoa escolhe uma frase.
    await expect(page.getByTestId('landing-demo-journey')).toBeVisible({ timeout: 15_000 });
    await expect(page.getByTestId('api-health-pill')).toContainText('Serviço: Offline', {
      timeout: 15_000,
    });
    const landingVideo = page.getByTestId('landing-demo-video');
    await expect(landingVideo).toHaveJSProperty('paused', true);
    await expect(landingVideo).toHaveAttribute('src', /bom-dia-posso-ajudar\.webm$/);

    // Etapa 1: reproduzir frase em vídeo incluído
    await page.getByRole('button', { name: 'Seu documento está pronto' }).click();
    await expect(landingVideo).toHaveAttribute('src', /seu-documento-esta-pronto\.webm$/);
    await expect
      .poll(() => landingVideo.evaluate((el: HTMLVideoElement) => el.currentTime))
      .toBeGreaterThan(0.1);

    // Etapa 2 & 3: abrir o Tutor e ver correção simulada localmente
    await page.getByTestId('landing-tutor-link').click();
    await expect(page).toHaveURL(/\/training\?[^#]*tab=tutor/);
    await page.getByTestId('tutor-show-correction-btn').click();
    await expect(page.getByTestId('tutor-overall-band')).toHaveText('Red');
    await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
    await expect(page.locator('body')).not.toContainText('Failed to fetch');

    // 2. Tradutor: separa demonstração local de tradução ao vivo e mostra miniatura no palco
    await page.getByTestId('nav-translator-link').click();
    await expect(page).toHaveURL(/\/translator/);
    await expect(page.getByTestId('stage-demo-thumbnail')).toBeVisible({ timeout: 15_000 });
    await expect(page.getByTestId('fallback-demo-btn')).toHaveText('Reproduzir exemplo');
    await expect(page.getByTestId('avatar-unavailable-overlay')).not.toContainText('WebGL');

    // WebGL fica somente no Diagnóstico técnico
    await page.getByTestId('diagnostics-summary').click();
    await expect(page.getByTestId('webgl-diagnostic-status')).toContainText('Desativado');

    // Clicar em "Experimentar uma frase" abre o clipe incluído como Demonstração em Libras
    await page.getByTestId('via2-demo-btn').click();
    await expect(page.getByTestId('stage-demo-badge')).toHaveText('Demonstração em Libras');
    await expect(page.getByTestId('libras-fallback-video')).toHaveAttribute(
      'src',
      /ola-onde-fica-o-banheiro\.webm$/,
    );
    await expect(page.getByTestId('via2-error')).toBeHidden();

    // Trocar variante para LIBRAS-BA sem clipe gravado oferece exemplos disponíveis
    await page.getByTestId('via2-target-locale').selectOption('LIBRAS-BA');
    await expect(page.getByTestId('libras-uncovered-notice')).toContainText('LIBRAS-BA');
    await page.getByTestId('fallback-available-example-btn').first().click();
    await expect(page.getByTestId('libras-fallback-video')).toBeVisible();

    // Texto livre mantém o que foi digitado e exibe um único aviso sem "Failed to fetch"
    const freeInput = page.getByTestId('via2-text-input');
    await freeInput.fill('Preciso falar com a secretaria amanhã');
    await page.getByTestId('via2-translate-btn').click();
    await expect(freeInput).toHaveValue('Preciso falar com a secretaria amanhã');
    await expect(page.getByTestId('via2-error')).toHaveText(
      'Tradução ao vivo indisponível. Você ainda pode ver os exemplos.',
    );
    await expect(page.locator('.sb-caption-text')).not.toContainText('Failed to fetch');

    // 3. Tutor: referência local pronta e "Ver exemplo de correção" acima dos quadros
    await page.getByTestId('nav-training-link').click();
    await expect(page).toHaveURL(/\/training/);
    await expect(page.getByTestId('tutor-show-correction-btn')).toBeVisible();
    const btnBox = await page.getByTestId('tutor-show-correction-btn').boundingBox();
    const canvasBox = await page.getByTestId('tutor-canvas').boundingBox();
    expect(btnBox).not.toBeNull();
    expect(canvasBox).not.toBeNull();
    if (btnBox && canvasBox) {
      expect(btnBox.y).toBeLessThan(canvasBox.y);
    }

    await page.getByTestId('tutor-show-correction-btn').click();
    await expect(page.getByTestId('tutor-overall-band')).toHaveText('Red');
    await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
    await expect(page.getByTestId('training-error')).toBeHidden();

    // 4. Sala Beta: mantém Testar câmera acessível e avisa ao lado de Entrar na sala que está offline
    await page.getByTestId('nav-room-link').click();
    await expect(page).toHaveURL(/\/room/);
    await expect(page.getByTestId('room-join-offline-warning')).toBeVisible();
    await expect(page.getByTestId('room-join-offline-warning')).toContainText(
      'A chamada não pode começar agora',
    );
    await expect(page.getByTestId('room-join-btn')).toBeDisabled();
    await expect(page.getByTestId('room-lobby-camera-btn')).toBeEnabled();

    await page.getByTestId('room-lobby-camera-btn').click();
    await expect(page.getByTestId('room-lobby-preview')).toContainText('Prévia ativa', {
      timeout: 10_000,
    });

    expect(pageErrors).toEqual([]);
  });

  test('a demo roda em 390 px e permite recuperar um erro de vídeo', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    const clipPath = '**/assets/videos/sinais/preciso-do-seu-documento.webm';
    await page.route(clipPath, (route) => route.abort());
    await page.goto(`${frontendUrl}/?webgl=0&api=${encodeURIComponent(offlineApiUrl)}`);

    await expect(page.getByTestId('landing-demo-journey')).toBeVisible();
    const phrase = page.getByRole('button', { name: 'Preciso do seu documento, por favor' });
    await expect
      .poll(() => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      .toBe(true);
    await phrase.focus();
    await page.keyboard.press('Enter');
    await expect(phrase).toHaveAttribute('aria-pressed', 'true');
    const error = page.getByTestId('landing-video-error');
    await expect(error).toContainText('Não foi possível carregar o vídeo');

    await page.unroute(clipPath);
    await page.getByTestId('landing-video-retry-btn').click();
    await expect(error).toBeHidden();
    const video = page.getByTestId('landing-demo-video');
    await expect(video).toHaveAttribute('poster', /poster-preciso-do-seu-documento\.jpg$/);
    await expect(video).toBeInViewport({ ratio: 0.9 });
    await expect
      .poll(() => video.evaluate((el: HTMLVideoElement) => el.currentTime))
      .toBeGreaterThan(0.1);

    await page.getByTestId('landing-tutor-link').click();
    await expect(page).toHaveURL(/\/training\?[^#]*tab=tutor/);
    await page.getByTestId('tutor-show-correction-btn').click();
    await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
    await expect
      .poll(() => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
      .toBe(true);
  });
});

test('the home opens camera-to-text on mobile without requesting camera access', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => {
    Object.defineProperty(navigator.mediaDevices, 'getUserMedia', {
      configurable: true,
      value: () => {
        sessionStorage.setItem('landing-requested-camera', 'yes');
        return Promise.reject(new Error('No camera permission expected.'));
      },
    });
  });
  const frontend = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
  await page.goto(frontend + '/?webgl=0&api=http%3A%2F%2F127.0.0.1%3A59999');
  await page.getByRole('button', { name: 'Menu' }).click();
  const start = page.getByTestId('landing-cta-translator');
  await expect(start).toBeVisible();
  await expect(page.getByTestId('landing-demo-video')).toHaveJSProperty('paused', true);
  const bounds = await start.boundingBox();
  expect(bounds).not.toBeNull();
  expect(bounds!.y + bounds!.height).toBeLessThan(844);
  await start.focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/mode=sign-to-text/);
  await expect(page.getByRole('button', { name: 'Digitar sem câmera' })).toBeVisible();
  expect(await page.evaluate(() => sessionStorage.getItem('landing-requested-camera'))).toBeNull();
});

test('the home demonstrates reviewing text without camera or API', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => {
    Object.defineProperty(navigator.mediaDevices, 'getUserMedia', {
      configurable: true,
      value: () => {
        sessionStorage.setItem('example-opened-camera', 'yes');
        return Promise.reject(new Error('The example should never access the camera'));
      },
    });
  });
  await page.goto(`${frontendUrl}/?api=${encodeURIComponent(offlineApiUrl)}`);
  const example = page.getByTestId('landing-message-example');
  const suggestion = example.getByRole('textbox', { name: 'Sugestão em português' });
  await expect(suggestion).toHaveValue('Oi, eu quero emitir a segunda via da minha fatura.');
  await suggestion.fill('Não quero água agora.');
  await example.getByRole('button', { name: 'Confirmar texto' }).click();
  await expect(example.getByRole('status')).toHaveText(
    'Mensagem confirmada: Não quero água agora.',
  );
  await suggestion.fill('');
  await expect(example.getByRole('button', { name: 'Confirmar texto' })).toBeDisabled();
  expect(await page.evaluate(() => sessionStorage.getItem('example-opened-camera'))).toBeNull();
});
