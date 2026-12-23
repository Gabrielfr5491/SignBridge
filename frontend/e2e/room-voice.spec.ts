import { expect, Page, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const site = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const api = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

/** The browser of the tests hears and says nothing, so its microphone hears what the test says. */
async function fakeVoice(page: Page) {
  await page.addInitScript(() => {
    const voice = {
      microphone: null as Microphone | null,
      said: [] as string[],
      heardItself: false,
    };
    class Microphone {
      onstart?: () => void;
      onresult?: (event: object) => void;
      onend?: () => void;
      start() {
        setTimeout(() => {
          voice.microphone = this;
          this.onstart?.();
        }, 50);
      }
      stop() {
        voice.microphone = null;
        setTimeout(() => this.onend?.());
      }
      abort() {
        voice.microphone = null;
      }
    }
    Object.assign(window, {
      voice,
      SpeechRecognition: Microphone,
      webkitSpeechRecognition: Microphone,
    });
    Object.defineProperty(window, 'speechSynthesis', {
      value: {
        cancel: () => undefined,
        speak: (utterance: SpeechSynthesisUtterance) => {
          voice.heardItself ||= voice.microphone !== null;
          voice.said.push(utterance.text);
          setTimeout(() => utterance.onend?.({} as SpeechSynthesisEvent), 500);
        },
      },
    });
  });
  interface Voice {
    microphone: { onresult?: (event: object) => void; stop: () => void } | null;
    said: string[];
    heardItself: boolean;
  }
  const voice = () =>
    page.evaluate(() => {
      const { microphone, said, heardItself } = (window as unknown as { voice: Voice }).voice;
      return { isOpen: microphone !== null, said, heardItself };
    });
  return {
    voice,
    say: async (sentence: string) => {
      await expect.poll(async () => (await voice()).isOpen).toBe(true);
      await page.evaluate((transcript) => {
        const { microphone } = (window as unknown as { voice: Voice }).voice;
        microphone!.onresult?.({
          results: { length: 1, item: () => ({ item: () => ({ transcript }) }) },
        });
        microphone!.stop();
      }, sentence);
    },
  };
}

async function enter(page: Page, room: string, name: string, query = '') {
  await page.goto(
    `${site}/room?room=${room}&name=${name}&locale=LIBRAS-BR&api=${encodeURIComponent(api)}${query}`,
  );
  await page.getByTestId('room-join-btn').click();
  await expect(page.getByTestId('room-leave-btn')).toBeVisible();
}

for (const [device, viewport] of [
  ['computador', { width: 1280, height: 800 }],
  ['celular', { width: 390, height: 844 }],
] as const)
  test(`no ${device}, o avatar sinaliza o que a outra pessoa fala e ela sabe quando continuar`, async ({
    page,
    browser,
  }) => {
    test.setTimeout(120_000);
    const room = `voz-${Date.now()}`;
    // Another window, because the avatar rests in a tab that nobody sees.
    const other = await browser.newContext();
    const desk = await other.newPage();
    for (const each of [page, desk]) await each.setViewportSize(viewport);
    const { voice, say } = await fakeVoice(desk);
    await enter(page, room, 'Ana');
    await enter(desk, room, 'Balcão', '&webgl=0');
    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20_000,
    });
    const note = desk.getByTestId('room-signing-note');
    const caption = page.getByTestId('room-subtitle');
    const avatar = page.getByTestId('avatar-stage-state');

    await desk.getByTestId('room-tts-toggle').check();
    await desk.getByTestId('room-mic').click();
    await expect(desk.getByTestId('room-mic-status')).toContainText('Pode falar');
    await say('bom dia');
    await expect(caption).toContainText('Bom dia');
    await expect(caption).toContainText('Transcrição automática');
    await expect(avatar).toContainText('BOM DIA');
    await expect(avatar).toBeInViewport({ ratio: 0.95 });
    await expect(caption).toBeInViewport({ ratio: 0.95 });
    await expect(note).toHaveText('O avatar está sinalizando “Bom dia”.');

    // The next sentence waits for its turn, and the avatar signs it without anybody doing anything.
    await say('você tem o documento');
    await expect(note).toHaveText('O avatar está sinalizando “Bom dia”. Falta 1 mensagem.');
    // Drawing without a graphics card is slow.
    const slow = { timeout: 30_000 };
    await expect(note).toHaveText('O avatar está sinalizando “Você tem o documento”.', slow);
    await expect(note).toHaveText('O avatar terminou de sinalizar.', slow);

    // Whoever speaks learns which word has no sign, and can say it in another way.
    await say('hipopotomonstrosesquipedaliofobia');
    await expect(note).toContainText('Hipopotomonstrosesquipedaliofobia” foi só em texto.');
    await expect(note).toContainText('não tem sinal para “Hipopotomonstrosesquipedaliofobia”.');

    for (const each of [page, desk]) {
      const results = await new AxeBuilder({ page: each })
        .include('.sb-call-stage-card')
        .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
        .analyze();
      expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
      expect(await each.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
        viewport.width,
      );
    }

    // The answer is read aloud with the microphone closed, which then listens again.
    await page.getByTestId('room-shortcut-repeat').click();
    await expect(desk.getByTestId('room-subtitle')).toContainText('Pode repetir?');
    await expect(note).toBeEmpty();
    await expect.poll(async () => (await voice()).said).toEqual(['Pode repetir?']);
    await say('claro');
    await expect(caption).toContainText('Claro');
    expect((await voice()).heardItself).toBe(false);

    await desk.getByTestId('room-mic').click();
    await expect(desk.getByTestId('room-mic')).toHaveText('Falar');
    expect((await voice()).isOpen).toBe(false);
    await other.close();
  });
