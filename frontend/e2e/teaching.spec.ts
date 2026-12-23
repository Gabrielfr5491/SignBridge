import { expect, Page, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';
import { fakeTranslator } from './support/fake-translator';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const code = 'cafed000-0000-4000-8000-00000000000a';

interface Call {
  op: string;
  code: string | null;
  arg: Record<string, string>;
}

async function prepare(page: Page) {
  const calls: Call[] = [];
  await page.addInitScript((url) => {
    Object.assign(window, { __SB_PUBLIC__: { url, key: 'sb_publishable_test' } });
  }, base + '/test-supabase');
  await page.route('**/test-supabase/rest/v1/rpc/sb_record', (route) => {
    const call = route.request().postDataJSON() as Call;
    calls.push(call);
    if (call.op === 'join') return route.fulfill({ json: code });
    if (call.op === 'next')
      return route.fulfill({ json: { translator: calls[0].arg['version'], phrases: [] } });
    return route.fulfill({ json: null });
  });
  return { calls, ...(await fakeTranslator(page)) };
}

async function checkAccessibility(page: Page) {
  const results = await new AxeBuilder({ page })
    .include('sb-teach-signs')
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
    page.viewportSize()!.width,
  );
}

for (const [device, viewport] of [
  ['computador', { width: 1280, height: 800 }],
  ['celular', { width: 390, height: 844 }],
] as const)
  test(`no ${device}, só os sinais confirmados por quem autorizou são enviados, e a pessoa desfaz, desliga e apaga`, async ({
    page,
  }) => {
    test.setTimeout(120_000);
    await page.setViewportSize(viewport);
    const { calls, visit, sign } = await prepare(page);
    const saves = () => calls.filter((call) => call.op === 'save').map((call) => call.arg);
    const choose = (text: string) => page.getByRole('button', { name: text, exact: true }).click();
    await visit();
    const help = page.getByRole('button', { name: 'Ajudar o site a aprender' });
    await expect(help).toBeHidden();

    // It starts off, and stays off until the person authorises it.
    await sign();
    await choose('Banco');
    await expect(page.getByRole('button', { name: 'Banco. Trocar' })).toBeVisible();
    await help.click();
    const dialog = page.getByRole('dialog', { name: 'Ajudar o site a aprender?' });
    const authorize = dialog.getByRole('button', { name: 'Autorizar e ligar' });
    await checkAccessibility(page);
    await dialog.getByLabel('No dia a dia').check();
    await dialog.getByLabel('Direita').check();
    await authorize.click();
    await expect(dialog.getByLabel(/Autorizo guardar/)).toBeFocused();
    expect(calls).toEqual([]);
    await dialog.getByLabel(/Autorizo guardar/).check();
    await dialog.getByLabel(/18 anos/).check();
    await dialog.getByLabel(/Lembrar de mim/).check();
    await authorize.click();
    const settings = page.getByRole('dialog', { name: 'O site está aprendendo com você' });
    await expect(settings.getByText(code)).toBeVisible();
    await checkAccessibility(page);
    expect(calls).toMatchObject([
      { op: 'join', arg: { consent: true, adult: true, translator: true, hand: 'right' } },
    ]);
    await settings.getByRole('button', { name: 'Voltar à conversa' }).click();

    // Each sign that the person chooses is sent once. A change or a removal takes it back.
    await sign();
    await choose('Pix');
    await expect(page.getByText('aprendendo com você · 1 sinal enviado')).toBeVisible();
    await page.getByRole('button', { name: 'Pix. Trocar' }).click();
    await choose('Conta');
    await expect.poll(() => saves().length).toBe(2);
    expect(calls.slice(1).map((call) => call.op)).toEqual(['save', 'undo', 'save']);
    expect(calls[2].arg).toEqual({ id: saves()[0]['id'] });
    expect(saves().map((take) => [take['sign'], take['text']])).toEqual([
      ['PIX', 'Pix'],
      ['CONTA', 'Conta'],
    ]);
    for (const take of saves()) {
      expect(Object.keys(take).sort()).toEqual(['data', 'id', 'sign', 'text']);
      // A movement has 456 bytes for each image, and only the sign leaves the device: less than two seconds.
      const images = Buffer.from(take['data'], 'base64').length / 456;
      expect(images % 1).toBe(0);
      expect(images).toBeLessThan(30);
    }
    await page.getByRole('button', { name: 'Conta. Trocar' }).click();
    await choose('Não era um sinal');
    await expect(page.getByText('aprendendo com você · 0 sinais enviados')).toBeVisible();
    expect(calls.at(-1)).toMatchObject({ op: 'undo', code, arg: { id: saves()[1]['id'] } });

    await page.getByRole('button', { name: 'Ver ou desligar' }).click();
    await settings.getByRole('button', { name: 'Desligar' }).click();
    await sign();
    await choose('Senha');
    await expect(page.getByRole('button', { name: 'Senha. Trocar' })).toBeVisible();
    expect(saves()).toHaveLength(2);

    // Off again in the next visit. This device knows the person, who only has to say so.
    await visit();
    await sign();
    await help.click();
    await page.getByRole('button', { name: 'Sou eu' }).click();
    await expect(page.getByText('aprendendo com você · 0 sinais enviados')).toBeVisible();
    await page.getByRole('button', { name: 'Ver ou desligar' }).click();
    await settings.getByRole('button', { name: 'Apagar o que enviei' }).click();
    await settings.getByRole('button', { name: 'Sim, apagar tudo' }).click();
    await expect(page.getByRole('heading', { name: 'Tudo foi apagado' })).toBeFocused();
    expect(calls.at(-1)).toMatchObject({ op: 'leave', code });
    expect(await page.evaluate(() => localStorage.getItem('signbridge.recorder.v1'))).toBeNull();
  });
