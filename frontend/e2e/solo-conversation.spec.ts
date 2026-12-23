import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

test('ensaio individual usa dois turnos reconhecidos, sem escolher a pergunta no histórico', async ({
  page,
}) => {
  test.setTimeout(120000);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => {
    const original = Worker.prototype.postMessage;
    Worker.prototype.postMessage = function (message: unknown, transfer?: unknown) {
      const phase = (window as unknown as { soloTestPhase?: number }).soloTestPhase ?? 0;
      if (message && typeof message === 'object') Object.assign(message, { testPhase: phase });
      return Reflect.apply(
        original,
        this,
        transfer === undefined ? [message] : [message, transfer],
      );
    };
  });
  await page.route('**/config.js', (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: 'window.__SIGNBRIDGE_CONFIG__ = {apiBaseUrl: location.origin};',
    }),
  );
  await page.route(/\/worker-[A-Z0-9]+\.js$/, (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: `
      self.onmessage = ({data}) => {
        if (data.type === 'INIT') {
          self.postMessage({type:'READY',delegate:'CPU',initTimeMs:1,warmUpMs:0}); return;
        }
        data.bitmap.close();
        const phase = data.testPhase || 0;
        const pose = Array(99).fill(0);
        pose[33] = -.2; pose[36] = .2;
        pose[70] = .5; pose[73] = .5; pose[49] = .8;
        pose[46] = phase ? -.2 : .8;
        pose[39] = phase * .8 + .12 * Math.sin(data.timestampMs / 100);
        const hand = phase ? Array.from({length:63},(_,i) => i % 3 === 0 ? Math.floor(i / 3) * .01 : 0) : [];
        self.postMessage({type:'RESULT',detectMs:1,payload:{
          sessionId:data.sessionId,timestampMs:data.timestampMs,sourceLanguage:data.sourceLanguage,isMirrored:false,
          poseWorldLandmarks:pose,leftHandWorldLandmarks:hand,rightHandWorldLandmarks:[],faceBlendshapes:[]
        }});
      };
    `,
    }),
  );
  await page.route('**/api/translate/text-to-sign', (route) =>
    route.fulfill({
      json: {
        coverageStatus: 'UNCOVERED',
        targetSignLocale: 'LIBRAS-BR',
        items: [],
      },
    }),
  );
  await page.goto(base + '/demonstracao/ensaio');
  await expect(page.getByRole('heading', { name: 'Ensaie uma conversa em Libras' })).toBeVisible();
  await expect(page.getByLabel('Prévia privada')).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  await page.getByRole('button', { name: 'Iniciar treino com câmera privada' }).click();
  const setPhase = (phase: number) =>
    page.evaluate((p) => {
      (window as unknown as { soloTestPhase: number }).soloTestPhase = p;
    }, phase);
  const gesture = async (phase: number) => {
    await setPhase(0);
    await expect(page.getByText('Pode sinalizar agora.', { exact: true })).toBeVisible({
      timeout: 5000,
    });
    await setPhase(phase);
    await page.waitForTimeout(1050);
    await setPhase(0);
  };
  for (const [i, phase] of [1, 1, 1, -1, -1, -1, 1, -1].entries()) {
    await expect(page.getByText(new RegExp('Etapa ' + (i + 1) + ' de 8'))).toBeVisible();
    await gesture(phase);
    if (i < 7) await expect(page.getByText(new RegExp('Etapa ' + (i + 2) + ' de 8'))).toBeVisible();
  }
  await expect(
    page.getByText('Conferência concluída. Sinalize uma das frases treinadas.', { exact: true }),
  ).toBeVisible();
  const history = page.getByRole('log', { name: 'Turnos registrados' });
  for (const [index, phase] of [-1, 1].entries()) {
    await gesture(phase);
    await page.getByRole('button', { name: 'Revisar no ensaio' }).click();
    const text = phase === -1 ? 'Quero água, por favor.' : 'Preciso de ajuda.';
    await expect(page.getByText(text, { exact: true }).last()).toBeVisible();
    await expect(history).not.toContainText(text);
    await page.getByRole('button', { name: 'Confirmar pergunta' }).click();
    await expect(page.getByText('Visitante: ' + text)).toBeVisible();
    await page.getByRole('textbox', { name: 'Resposta do atendente' }).fill('Eu te ajudo');
    await page.getByRole('button', { name: 'Sinalizar resposta' }).click();
    await expect(page.getByText(/não tem todos os sinais desta frase/)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Registrar turno e continuar' })).toBeDisabled();
    await page.getByRole('button', { name: /Ver vídeo de exemplo/ }).click();
    await expect(page.getByText(/não tradução ao vivo/)).toBeVisible();
    const video = page.locator('video[controls]');
    await video.evaluate(async (el: HTMLVideoElement) => {
      await el.play();
      el.playbackRate = 4;
    });
    await expect(page.getByRole('button', { name: 'Registrar turno e continuar' })).toBeEnabled({
      timeout: 20000,
    });
    await page.getByRole('button', { name: 'Registrar turno e continuar' }).click();
    await expect(history).toContainText(text);
    await expect(
      page.getByRole('heading', { name: 'Histórico do ensaio · ' + (index + 1) + ' turnos' }),
    ).toBeVisible();
  }
  await page.getByRole('button', { name: 'Limpar ensaio e treino' }).click();
  await expect(page.getByLabel('Prévia privada')).toBeHidden();
  await expect(history).toContainText('Nenhum turno registrado.');
});
