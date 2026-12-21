import { expect, test } from '@playwright/test';
import { phraseFrame } from '../src/app/atendimento/personal-model';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

// Deterministic synthetic points are test fixtures, not training data delivered to users.
function frame(side: number, progress: number, variation = 0) {
  const pose = Array<number>(99).fill(0);
  pose[33] = -0.2;
  pose[36] = 0.2;
  pose[70] = 0.6;
  pose[73] = 0.6;
  pose[46] = 0.1;
  pose[49] = 0.1;
  pose[48] = 0.2 + side * (0.2 + progress * 0.276) + variation;
  const hand = Array<number>(63).fill(0);
  for (let j = 0; j < 21; j++) hand[j * 3 + 1] = j * 0.005;
  return {
    sessionId: 'fixture',
    timestampMs: 0,
    sourceLanguage: 'LIBRAS-BR',
    isMirrored: true,
    poseWorldLandmarks: pose,
    leftHandWorldLandmarks: [],
    rightHandWorldLandmarks: hand,
    faceBlendshapes: Array<number>(52).fill(0),
  };
}

test('validated personal training powers the translator locally without starting a hub', async ({
  page,
}) => {
  const groups = [
    { label: 'Quero água.', side: 1 },
    { label: 'Olá.', side: -1 },
  ].map(({ label, side }) => ({
    label,
    validated: true,
    train: [0, 0.001, 0.002].map((variation) =>
      Array.from({ length: 32 }, (_, i) =>
        phraseFrame(frame(side, i / 31, variation))!.map((v) => Math.round(v * 10000) / 10000),
      ),
    ),
  }));
  await page.addInitScript(
    (saved) => localStorage.setItem('signbridge.studio-personal-v1', JSON.stringify(saved)),
    { version: 1, groups },
  );
  let hubRequests = 0;
  await page.route('**/hubs/sign/**', (route) => {
    hubRequests++;
    return route.abort();
  });
  await page.routeWebSocket('**/hubs/sign?*', (ws) => {
    hubRequests++;
    ws.close();
  });
  await page.route('**/health', (route) =>
    route.fulfill({ json: { status: 'ok', onnx: { librasLoaded: true } } }),
  );
  await page.route(/\/worker-[A-Z0-9]+\.js$/, (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: `let first=null;self.onmessage=({data})=>{
      if(data.type==='INIT'){self.postMessage({type:'READY',delegate:'CPU',initTimeMs:1,warmUpMs:0});return;}
      data.bitmap.close();
      first??=data.timestampMs;const t=data.timestampMs-first;
      const resting=t<1000||t>=2400;
      const p=Array(99).fill(0);p[33]=-.2;p[36]=.2;p[70]=.6;p[73]=.6;
      p[46]=resting?.7:.1;p[49]=resting?.7:.1;p[48]=.2+(.2+Math.max(0,Math.min(1,(t-1000)/1400))*.276)+.004;
      const h=Array(63).fill(0);for(let j=0;j<21;j++)h[j*3+1]=j*.005;
      self.postMessage({type:'RESULT',detectMs:1,payload:{sessionId:data.sessionId,timestampMs:data.timestampMs,sourceLanguage:data.sourceLanguage,isMirrored:data.isMirrored,poseWorldLandmarks:p,leftHandWorldLandmarks:[],rightHandWorldLandmarks:h,faceBlendshapes:Array(52).fill(0)}});
    };`,
    }),
  );
  await page.goto(
    base + '/translator?mode=sign-to-text&personal=1&webgl=0&api=' + encodeURIComponent(base),
  );
  await expect(page.getByTestId('translator-personal-mode')).toBeChecked();
  await page.getByTestId('start-btn').click();
  await expect(page.getByTestId('translator-personal-active')).toContainText(
    'Treino pessoal ativo',
  );
  await expect(page.getByTestId('via1-draft-input')).toHaveValue('Quero água.', { timeout: 15000 });
  await expect(page.getByText('Sugestão do treino pessoal', { exact: true })).toBeVisible();
  await expect(page.getByTestId('via1-confirmed-list')).toContainText(
    'Nenhuma mensagem confirmada',
  );
  expect(hubRequests).toBe(0);
  await page.getByTestId('stop-btn').click();
});
