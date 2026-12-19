import { expect, test } from '@playwright/test';

const origin = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

test('linhas de duas mãos acompanham a câmera, espelham e podem ser ocultadas', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.route('**/health', (route) =>
    route.fulfill({ json: { status: 'ok', onnx: { librasLoaded: true } } }),
  );
  await page.route('**/hubs/sign/negotiate?*', (route) =>
    route.fulfill({
      json: {
        negotiateVersion: 1,
        connectionId: 'local-hand-test',
        connectionToken: 'local-hand-test',
        availableTransports: [{ transport: 'WebSockets', transferFormats: ['Binary'] }],
      },
    }),
  );
  await page.routeWebSocket('**/hubs/sign?*', (socket) => {
    socket.onMessage((data) => {
      if (typeof data === 'string' && data.includes('"protocol"')) socket.send('{}\u001e');
    });
  });
  await page.route(/\/worker-[A-Z0-9]+\.js$/, (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: `
        const points = x => Array.from({length: 21}, (_, i) => ({
          x: x + (i % 5) * 0.02, y: 0.32 + Math.floor(i / 5) * 0.04,
        }));
        self.onmessage = ({data}) => {
          if (data.type === 'INIT') {
            self.postMessage({type: 'READY', delegate: 'CPU', initTimeMs: 1, warmUpMs: 0});
            return;
          }
          data.bitmap.close();
          self.postMessage({
            type: 'RESULT', detectMs: 1,
            payload: {sessionId: data.sessionId, timestampMs: data.timestampMs,
              sourceLanguage: data.sourceLanguage, isMirrored: data.isMirrored,
              poseWorldLandmarks: [], leftHandWorldLandmarks: [], rightHandWorldLandmarks: [],
              faceBlendshapes: []},
            ...(data.includeHandImageLandmarks ?
              {handImageLandmarks: {left: points(0.25), right: points(0.6)}} : {}),
          });
        };
      `,
    }),
  );
  await page.goto(origin + '/translator?mode=sign-to-text&api=' + encodeURIComponent(origin));
  const toggle = page.getByRole('checkbox', { name: 'Mostrar linhas das mãos' });
  const overlay = page.getByTestId('hand-lines-overlay');
  const video = page.getByLabel('Visualização da câmera');
  await expect(overlay).toBeHidden();
  await expect(toggle).toBeHidden();
  await page.getByTestId('start-btn').click();
  await expect(toggle).toBeChecked();
  await expect(overlay).toBeVisible();
  const pixels = () =>
    overlay.evaluate((canvas: HTMLCanvasElement) => {
      const ctx = canvas.getContext('2d')!;
      return [0.25, 0.6].map((x) =>
        Array.from(ctx.getImageData(canvas.width * x, canvas.height * 0.32, 1, 1).data),
      );
    });
  await expect.poll(pixels).toEqual([
    [185, 245, 158, 255],
    [140, 219, 255, 255],
  ]);
  expect(await overlay.boundingBox()).toEqual(await video.boundingBox());
  const mirror = page.getByRole('checkbox', { name: 'Espelhar imagem' });
  await expect(mirror).toBeChecked();
  await expect(video).toHaveCSS('transform', 'matrix(-1, 0, 0, 1, 0, 0)');
  await expect(overlay).toHaveCSS('transform', 'matrix(-1, 0, 0, 1, 0, 0)');
  await mirror.uncheck();
  await expect(video).toHaveCSS('transform', 'none');
  await expect(overlay).toHaveCSS('transform', 'none');
  await toggle.uncheck();
  await expect(overlay).toBeHidden();
  await expect.poll(pixels).toEqual([
    [0, 0, 0, 0],
    [0, 0, 0, 0],
  ]);
  await toggle.check();
  await expect.poll(async () => (await pixels())[0][3]).toBe(255);
  await page.getByTestId('stop-btn').click();
  await expect(overlay).toBeHidden();
  await expect.poll(async () => (await pixels())[0][3]).toBe(0);
});
