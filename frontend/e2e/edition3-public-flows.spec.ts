import { expect, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const frontend = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const url = (path: string) =>
  frontend + path + (path.includes('?') ? '&' : '?') + 'webgl=0&api=http%3A%2F%2F127.0.0.1%3A59999';

test('home, translator, practice and room fit narrow screens without API or camera', async ({
  page,
}) => {
  for (const width of [320, 390, 768]) {
    await page.setViewportSize({ width, height: 850 });
    for (const path of [
      '/',
      '/translator',
      '/translator?mode=sign-to-text',
      '/training?tab=tutor',
      '/room',
    ]) {
      await page.goto(url(path));
      const main = page.locator('main');
      await expect(main).toBeVisible();
      await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
      const sizes = await page.evaluate(() => ({
        actual: document.documentElement.scrollWidth,
        screen: document.documentElement.clientWidth,
      }));
      expect(sizes.actual, width + ' px: ' + path).toBeLessThanOrEqual(sizes.screen + 1);
    }
  }
});

test('keyboard skip stays on the room route and reaches its main content', async ({ page }) => {
  await page.goto(url('/room'));
  await expect(page.locator('main')).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Ir para o conteúdo principal' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page.locator('main')).toBeFocused();
  await expect(page).toHaveURL(/\/room\?/);
});

test('switching to camera pauses an example and preserves the source draft', async ({ page }) => {
  await page.goto(url('/translator'));
  const draft = page.getByTestId('via2-text-input');
  await draft.fill('O ônibus atrasou por causa da chuva');
  await page.getByTestId('via2-demo-btn').click();
  await expect(page.getByTestId('libras-fallback-video')).toBeVisible();
  await page.getByTestId('mode-text-to-sign').focus();
  await page.keyboard.press('ArrowRight');
  await expect(page.getByTestId('mode-sign-to-text')).toBeFocused();
  await expect(page.getByTestId('libras-fallback-video')).toBeHidden();
  await expect(page.getByTestId('via1-draft-input')).toBeVisible();
  await page.keyboard.press('ArrowLeft');
  await expect(draft).toHaveValue('O ônibus atrasou por causa da chuva');
});

test('private conversation can exchange four messages and present one without camera', async ({
  page,
}) => {
  await page.goto(url('/translator?mode=sign-to-text'));
  await page.getByRole('button', { name: 'Conversar neste dispositivo' }).click();
  const draft = page.getByTestId('via1-draft-input');
  for (const [index, text] of [
    'Olá!',
    'Como posso ajudar?',
    'Pode escrever aqui?',
    'Claro.',
  ].entries()) {
    await expect(
      page.getByText(index % 2 ? 'Vez de quem atende.' : 'Vez de quem usa Libras.'),
    ).toBeVisible();
    await draft.fill(text);
    await page.getByTestId('via1-confirm-btn').click();
    await expect(page.getByTestId('via1-confirm-btn')).toBeDisabled();
  }
  const messages = page.getByTestId('via1-confirmed-list').getByRole('listitem');
  await expect(messages.first()).toContainText('Olá!');
  const latest = messages.last();
  await expect(latest).toContainText('Claro.');
  await latest.getByRole('button', { name: 'Mostrar em tela cheia' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('Claro.');
  await expect(dialog).not.toContainText('Olá!');
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(latest.getByRole('button', { name: 'Mostrar em tela cheia' })).toBeFocused();
  await latest.getByRole('button', { name: 'Corrigir mensagem' }).click();
  await draft.fill('Claro, posso sim.');
  await page.getByTestId('via1-confirm-btn').click();
  await expect(latest).toContainText('Corrigida');
  await expect(messages).toHaveCount(4);
});

test('mobile text fallback works without API, camera permission or speech', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => {
    Object.defineProperty(navigator.mediaDevices, 'getUserMedia', {
      configurable: true,
      value: () => {
        sessionStorage.setItem('requested-camera-test', 'yes');
        return Promise.reject(new Error('Camera should not be requested when typing.'));
      },
    });
  });
  await page.goto(url('/translator?mode=sign-to-text'));
  const fallback = page.getByRole('button', { name: 'Digitar sem câmera' });
  const video = page.getByLabel('Visualização da câmera');
  const bounds = await fallback.boundingBox();
  expect(bounds!.y + bounds!.height).toBeLessThan(844);
  expect(bounds!.height).toBeGreaterThanOrEqual(44);
  await expect(video).toHaveCSS('object-fit', 'contain');
  const messageBox = await page.getByRole('textbox', { name: 'Sua mensagem' }).boundingBox();
  expect(messageBox!.y + messageBox!.height).toBeLessThan(844);

  await fallback.focus();
  await page.keyboard.press('Enter');
  const draft = page.getByRole('textbox', { name: 'Sua mensagem' });
  await expect(draft).toBeFocused();
  await draft.fill('Prefiro conversar por texto.\nVocê pode repetir?');
  await page.getByTestId('via1-confirm-btn').click();
  await expect(page.getByTestId('via1-confirmed-list')).toContainText(
    'Prefiro conversar por texto.',
  );
  await expect(page.getByTestId('via1-confirmed-list')).toContainText('Você pode repetir?');
  await expect(page.getByTestId('via1-refined-sentence')).toHaveText('Nenhuma sugestão ainda.');
  expect(await page.evaluate(() => sessionStorage.getItem('requested-camera-test'))).toBeNull();
});

test('axe checks shell and the camera-to-text flow with API offline', async ({ page }) => {
  await page.goto(url('/translator?mode=sign-to-text'));
  await expect(page.getByTestId('via1-draft-input')).toBeVisible();
  const result = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
    .analyze();
  expect(
    result.violations.map(({ id, nodes }) => ({ id, targets: nodes.map((node) => node.target) })),
  ).toEqual([]);
});

test('two browser sessions exchange text in the same room without starting video', async ({
  browser,
}) => {
  const api = process.env['E2E_API_URL'];
  test.skip(!api, 'Requires isolated SignBridge API');
  const contexts = await Promise.all([browser.newContext(), browser.newContext()]);
  try {
    const [left, right] = await Promise.all(contexts.map((context) => context.newPage()));
    const code = 'qa-' + Date.now();
    for (const [index, page] of [left, right].entries()) {
      await page.goto(frontend + '/room?webgl=0&api=' + encodeURIComponent(api!));
      await page.getByTestId('room-name-input').fill('Teste ' + (index + 1));
      await page.getByTestId('room-id-input').fill(code);
      await page.getByTestId('room-join-btn').click();
      await expect(page.getByTestId('room-chat-panel')).toBeVisible();
      await expect(page.getByTestId('room-start-video-btn')).toBeVisible();
    }
    const message = 'Você pode responder por texto?';
    await left.getByTestId('room-chat-input').fill(message);
    await left.getByTestId('room-chat-send').click();
    await expect(right.getByTestId('room-chat-list')).toContainText(message);
    await right.getByTestId('room-shortcut-repeat').click();
    await expect(left.getByTestId('room-chat-list')).toContainText('Pode repetir?');
    await right.getByTestId('room-leave-btn').click();
    await expect(right.getByTestId('room-lobby-preview')).toBeVisible();
  } finally {
    await Promise.all(contexts.map((context) => context.close()));
  }
});

test('self-view stays below the call media and can be hidden by keyboard', async ({ page }) => {
  const api = process.env['E2E_API_URL'];
  test.skip(!api, 'Requires isolated SignBridge API');
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(frontend + '/room?webgl=0&api=' + encodeURIComponent(api!));
  await page.getByTestId('room-name-input').fill('Câmera teste');
  await page.getByTestId('room-id-input').fill('self-view-' + Date.now());
  await page.getByTestId('room-join-btn').click();
  const camera = page.getByTestId('room-start-video-btn');
  const selfView = page.getByTestId('room-self-view');
  await expect(selfView).toBeHidden();
  await camera.click();
  await expect(camera).toHaveAttribute('aria-pressed', 'true');
  const video = selfView.locator('video');
  await expect(video).toBeVisible();
  const [remote, captions, local] = await Promise.all(
    ['room-remote-stage', 'room-subtitle', 'room-self-view'].map((id) =>
      page.getByTestId(id).boundingBox(),
    ),
  );
  expect(local!.y).toBeGreaterThan(remote!.y + remote!.height);
  expect(local!.y).toBeGreaterThan(captions!.y + captions!.height);

  const toggle = page.getByTestId('room-toggle-self-view-btn');
  await toggle.focus();
  await page.keyboard.press('Enter');
  await expect(video).toBeHidden();
  await expect(camera).toHaveAttribute('aria-pressed', 'true');
  await expect(toggle).toHaveText('Mostrar minha prévia');
  await page.keyboard.press('Enter');
  await expect(video).toBeVisible();
  await camera.click();
  await expect(selfView).toBeHidden();
});

test('coverage and report distinguish installed models without sending a user draft', async ({
  page,
}) => {
  const health = 'http://127.0.0.1:59999/health';
  await page.route(health, (route) =>
    route.fulfill({
      json: { status: 'ok', onnx: { librasLoaded: false, aslLoaded: true } },
      headers: { 'Access-Control-Allow-Origin': '*' },
    }),
  );
  const apiCalls: string[] = [];
  page.on('request', (request) => {
    if (request.url().startsWith('http://127.0.0.1:59999/')) apiCalls.push(request.url());
  });
  await page.goto(url('/translator'));
  await page.getByTestId('via2-text-input').fill('Esta frase não faz parte do relato.');
  await page.getByTestId('translator-coverage').locator('summary').click();
  await expect(page.getByTestId('translator-coverage')).toContainText('Vídeos ilustrados');
  await page.getByTestId('mode-sign-to-text').click();
  await expect(page.getByTestId('translator-coverage')).toContainText('não há um modelo carregado');
  await page.getByTestId('start-btn').click();
  await expect(
    page.getByText('Não há um modelo carregado para esta língua.', { exact: false }).last(),
  ).toBeVisible();
  await page.getByTestId('translation-report').locator('summary').click();
  await page
    .getByLabel('Descrição opcional, sem informações pessoais')
    .fill('A ordem apareceu invertida.');
  await expect(page.getByTestId('translation-report-preview')).toContainText(
    'A ordem apareceu invertida.',
  );
  await expect(page.getByTestId('translation-report-preview')).not.toContainText('Esta frase');
  expect(apiCalls).toEqual([health]);
});
