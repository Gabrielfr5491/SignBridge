import { expect, Page, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const code = 'cafed000-0000-4000-8000-00000000000a';
interface Body {
  op: string;
  code?: string | null;
  arg: Record<string, unknown>;
}

/** The service answers in memory, and the vision worker sees a person who raises the hands on request. */
async function prepare(page: Page, phrases: object[]) {
  const calls: Body[] = [];
  const saved: { id: string; data: string }[] = [];
  await page.addInitScript((url) => {
    Object.assign(window, { __SB_PUBLIC__: { url, key: 'sb_publishable_test' }, handsUp: false });
    const original = Worker.prototype.postMessage;
    Worker.prototype.postMessage = function (message: unknown, transfer?: unknown) {
      if (message && typeof message === 'object')
        Object.assign(message, { handsUp: (window as unknown as { handsUp: boolean }).handsUp });
      return Reflect.apply(original, this, transfer ? [message, transfer] : [message]);
    };
  }, base + '/test-supabase');
  await page.route(/\/worker-[A-Z0-9]+\.js$/, (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: `
      self.onmessage = ({data}) => {
        if (data.type === 'INIT') {
          self.postMessage({type:'READY',delegate:'CPU',initTimeMs:1,warmUpMs:0}); return;
        }
        data.bitmap.close();
        const pose = Array(99).fill(0);
        pose[33] = .2; pose[36] = -.2; pose[34] = pose[37] = -.5; pose[40] = pose[43] = -.25;
        if (data.handsUp) pose[46] = pose[49] = -.4;
        const hand = data.handsUp ? Array.from({length:63},(_,i) => .01 + i / 1000) : [];
        self.postMessage({type:'RESULT',detectMs:1,payload:{
          sessionId:data.sessionId,timestampMs:data.timestampMs,sourceLanguage:data.sourceLanguage,isMirrored:true,
          poseWorldLandmarks:pose,leftHandWorldLandmarks:[],rightHandWorldLandmarks:hand,faceBlendshapes:Array(52).fill(.2)
        }});
      };`,
    }),
  );
  await page.route('**/test-supabase/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    const body = route.request().postDataJSON() as Body;
    calls.push(body);
    const respond = (json: unknown) => route.fulfill({ json });
    if (path.endsWith('/sb_record')) {
      if (body.op === 'join') return respond(code);
      if (body.op === 'next')
        return respond({ recorded: saved.length, remaining: phrases.length, phrases });
      if (body.op === 'save') saved.push(body.arg as (typeof saved)[number]);
      return respond(null);
    }
    if (body.op === 'summary')
      return respond({
        signers: 1,
        phrases: [
          {
            id: 'ajuda',
            text: 'Preciso de ajuda.',
            subject: 'Pedidos',
            sign: null,
            people: 1,
            takes: 1,
            pending: 1,
            approved: 0,
          },
        ],
        signs: [{ sign: 'PIX', text: 'Pix', people: 2, takes: 3, pending: 3, approved: 0 }],
      });
    if (body.op === 'takes')
      return respond([
        {
          id: saved[0].id,
          signer: 'pessoa',
          use: 'daily',
          hand: 'right',
          region: null,
          status: 'pending',
          created: '2026-12-22T12:00:00Z',
        },
      ]);
    if (body.op === 'take') return respond(saved[0].data);
    return respond(null);
  });
  return { calls, saved };
}
const hands = (page: Page, up: boolean) =>
  page.evaluate((value) => Object.assign(window, { handsUp: value }), up);

async function checkAccessibility(page: Page) {
  const results = await new AxeBuilder({ page })
    .include('main')
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
    page.viewportSize()!.width,
  );
}

test('uma pessoa autoriza, grava pelo celular sem tocar na tela, a equipe confere e ela apaga tudo', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const { calls, saved } = await prepare(page, [
    { id: 'ajuda', text: 'Preciso de ajuda.', subject: 'Pedidos', sign: null, takes: 2, mine: 0 },
  ]);
  await page.goto(base + '/gravar');
  await expect(page.getByText('Seu vídeo não sai do seu aparelho')).toBeVisible();
  await checkAccessibility(page);

  const authorize = page.getByRole('button', { name: 'Autorizar e abrir a câmera' });
  await page.getByLabel('No dia a dia').check();
  await page.getByLabel('Direita').check();
  await authorize.click();
  await expect(page.getByLabel(/Autorizo guardar/)).toBeFocused();
  expect(calls).toEqual([]);
  await page.getByLabel(/Autorizo guardar/).check();
  await page.getByLabel(/18 anos/).check();
  await authorize.click();

  const start = page.getByRole('button', { name: 'Começar' });
  await expect(page.getByText('Corpo encontrado')).toBeVisible({ timeout: 20000 });
  await expect(start).toBeDisabled();
  await hands(page, true);
  await expect(start).toBeEnabled();
  await hands(page, false);
  await start.click();
  await expect(page.getByRole('heading', { name: 'Preciso de ajuda.' })).toBeFocused();
  await checkAccessibility(page);

  await page.getByRole('button', { name: 'Gravar', exact: true }).click();
  for (let take = 1; take <= 2; take++) {
    await expect(page.locator('[data-phase=signing]')).toBeVisible();
    await page.waitForTimeout(400);
    await hands(page, true);
    await page.waitForTimeout(1500);
    await hands(page, false);
    await expect(page.getByText(take + ' de 2 gravações')).toBeVisible();
  }
  await page.getByRole('button', { name: 'Terminar' }).click();
  await expect(page.getByRole('heading', { name: /Você já fez 2 gravações/ })).toBeVisible();
  await expect(page.getByText(code)).toBeVisible();
  await checkAccessibility(page);
  expect(saved).toHaveLength(2);
  // A movement has 456 bytes for each image. Nothing else leaves the device.
  for (const take of saved) {
    expect(Object.keys(take).sort()).toEqual(['data', 'id', 'phrase']);
    expect(Buffer.from(take.data, 'base64').length % 456).toBe(0);
  }

  await page.evaluate(() =>
    sessionStorage.setItem(
      'signbridge.session.v1',
      JSON.stringify({ token: 't', email: 'equipe@example.invalid', until: Date.now() + 1e6 }),
    ),
  );
  await page.goto(base + '/gravar/revisar');
  await expect(page.getByText('1 de 7')).toBeVisible();
  await expect(page.getByRole('row', { name: 'Pix 2 de 7 3' })).toBeVisible();
  await checkAccessibility(page);
  await page.getByRole('button', { name: 'Preciso de ajuda.' }).click();
  await expect(page.getByRole('img', { name: /Movimento gravado/ })).toBeVisible();
  await checkAccessibility(page);
  await page.getByRole('button', { name: 'Aprovar' }).click();
  await expect(page.getByText('Tudo conferido aqui.')).toBeVisible();
  expect(calls.find((call) => call.op === 'review')?.arg).toEqual({
    id: saved[0].id,
    status: 'approved',
  });

  await page.goto(base + '/gravar');
  await expect(page.getByText('Você já fez 2 gravações neste aparelho.')).toBeVisible();
  await page.getByRole('button', { name: 'Ver meu código ou apagar' }).click();
  await page.getByRole('button', { name: 'Apagar tudo' }).click();
  await page.getByRole('button', { name: 'Sim, apagar tudo' }).click();
  await expect(page.getByText('Suas gravações foram apagadas')).toBeVisible();
  expect(calls.at(-1)).toMatchObject({ op: 'leave', code });
  await page.reload();
  await expect(authorize).toBeVisible();
});

test('um sinal do avatar continua gravável quando o avatar não abre', async ({ page }) => {
  await prepare(page, [
    { id: 's', text: 'Banheiro', subject: 'Sinal', sign: 'BANHEIRO', takes: 3, mine: 0 },
  ]);
  await page.route('**/api/clips/signs/**', (route) => route.fulfill({ status: 503 }));
  await page.addInitScript((value) => localStorage.setItem('signbridge.recorder.v1', value), code);
  await page.goto(base + '/gravar');
  await page.getByRole('button', { name: 'Continuar gravando' }).click();
  await hands(page, true);
  await page.getByRole('button', { name: 'Começar' }).click({ timeout: 20000 });
  await expect(
    page.getByText('O avatar não abriu. Se você conhece o sinal, pode gravar.'),
  ).toBeVisible({ timeout: 30000 });
  await hands(page, false);
  await page.getByRole('button', { name: 'Agora é minha vez' }).click();
  await expect(page.getByLabel('Sua imagem na câmera')).toBeVisible();
  await expect(page.locator('[data-phase=signing]')).toBeVisible();
});
