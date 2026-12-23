import { expect, Page, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';
import { bankSigns, base, fakeCamera, fakeHub, fakeReading } from './support/fake-translator';

interface Person {
  connectionId: string;
  displayName: string;
  locale: string;
  tell: (target: string, ...values: unknown[]) => void;
}

/** A room where the server reads only what the test says, and the messages go to everybody as in the real one. */
function fakeRoom() {
  const people: Person[] = [];
  const participants = () =>
    people.map(({ connectionId, displayName, locale }) => ({ connectionId, displayName, locale }));
  let messages = 0;

  return async (page: Page, name: string, language: string) => {
    await fakeCamera(page);
    await page.route('**/api/room/ice-config', (route) =>
      route.fulfill({ json: { iceServers: [], turnConfigured: false } }),
    );
    // What the browser would say aloud.
    await page.addInitScript(() => {
      const said: string[] = [];
      Object.assign(window, { said });
      Object.defineProperty(window, 'speechSynthesis', {
        value: {
          cancel: () => undefined,
          speak: ({ text }: SpeechSynthesisUtterance) => said.push(text),
        },
      });
    });
    const self = `connection-of-${name}`;
    const frames: string[] = [];
    const asked: [string, ...unknown[]][] = [];
    const reading = fakeReading();
    const hub = await fakeHub(page, 'room', (target, values) => {
      if (target === 'StreamRoomFrame') {
        frames.push((values[1] as { sessionId: string }).sessionId);
        return null;
      }
      asked.push([target, ...values]);
      if (target === 'JoinRoom') {
        people.push({
          connectionId: self,
          displayName: String(values[1]),
          locale: String(values[2]),
          tell: (...message) => hub.tell(...message),
        });
        for (const person of people)
          if (person.connectionId !== self) person.tell('RoomParticipantsChanged', participants());
        return { roomId: values[0], selfConnectionId: self, participants: participants() };
      }
      if (target === 'SendRoomMessage') {
        const message = {
          messageId: `message-${++messages}`,
          roomId: values[0],
          senderId: self,
          senderName: name,
          text: values[1],
          kind: values[2],
          originLabel: values[2] === 'signed' ? 'Tradução automática' : 'Original',
          timestampMs: Date.now(),
        };
        for (const person of people) person.tell('ReceiveRoomMessage', message);
      }
      if (target === 'ReportSigning')
        for (const person of people)
          if (person.connectionId !== self)
            person.tell('SigningReported', { messageId: values[1], state: values[2] });
      return reading.answer(target, values);
    });

    await page.goto(
      `${base}/room?room=balcao&name=${name}&locale=${language}&webgl=0&api=${encodeURIComponent(base)}`,
    );
    await page.getByTestId('room-join-btn').click();
    await expect(page.getByTestId('room-leave-btn')).toBeVisible();

    let sentences = 0;
    return {
      asked,
      frames,
      caption: page.getByTestId('room-subtitle'),
      said: () => page.evaluate(() => (window as unknown as { said: string[] }).said),
      signSentence: (text: string) =>
        hub.tell('TranslationUpdate', {
          sessionId: frames.at(-1),
          sequenceId: ++sentences,
          refinedSentence: text,
        }),
      signUnknown: () =>
        hub.tell('CameraStatusUpdate', reading.add(0, { options: bankSigns }, frames.at(-1)!)),
      see: (state: string) =>
        hub.tell('CameraStatusUpdate', { state, message: '', confidence: 0, run: null }),
      nextMessage: () => reading.clear(),
    };
  };
}

for (const [device, viewport] of [
  ['computador', { width: 1280, height: 800 }],
  ['celular', { width: 390, height: 844 }],
] as const)
  test(`no ${device}, quem sinaliza vê a mensagem antes de ela chegar na outra pessoa`, async ({
    page,
    context,
  }) => {
    test.setTimeout(90_000);
    await page.setViewportSize(viewport);
    const enter = fakeRoom();
    const desk = await context.newPage();
    const ana = await enter(page, 'Ana', 'LIBRAS-BR');
    const bia = await enter(desk, 'Bia', 'LIBRAS-BR');
    await desk.getByTestId('room-tts-toggle').check();

    const panel = page.getByTestId('room-signing');
    const text = page.getByTestId('room-signing-text');
    const status = page.getByTestId('room-signing-status');
    await expect(panel).toBeHidden();
    await page.getByTestId('room-start-video-btn').click();
    await expect(status).toContainText('Pode sinalizar');
    await expect.poll(() => ana.frames.length).toBeGreaterThan(0);
    ana.see('HANDS_OUT_OF_FRAME');
    await expect(status).toContainText('Levante as mãos');

    // Without a doubt it goes by itself, after the person could read it.
    ana.signSentence('Boa tarde.');
    await expect(text).toHaveText('Boa tarde.');
    await expect(text).toBeInViewport();
    await expect(page.getByTestId('room-signing-erase')).toBeInViewport();
    await expect(status).toContainText('Vai sozinha em 3 segundos');
    await expect(bia.caption).not.toContainText('Boa tarde.');
    await expect(bia.caption).toContainText('Boa tarde.');
    await expect(bia.caption).toContainText('Ana');
    await expect(bia.caption).toContainText('Tradução automática');
    await expect(text).toBeHidden();
    ana.nextMessage();

    // A doubt is a question to whoever signed, and nothing leaves before the answer.
    ana.signSentence('Quero falar da conta.');
    ana.signUnknown();
    await expect(status).toContainText('Falta 1 sinal');
    const results = await new AxeBuilder({ page })
      .include('sb-room-signing')
      .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
      .analyze();
    expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      viewport.width,
    );
    await page.getByRole('button', { name: 'Senha', exact: true }).click();
    await expect(text).toHaveText('Quero falar da conta. Senha');
    await expect(status).toHaveText('Confira a mensagem e toque em Enviar.');
    await page.getByTestId('room-signing-send').click();
    await expect(bia.caption).toContainText('Quero falar da conta. Senha');
    ana.nextMessage();

    // A wrong one is erased in time.
    ana.signSentence('Dia 1º.');
    await page.getByTestId('room-signing-erase').click();
    await expect(text).toBeHidden();
    await desk.getByTestId('room-chat-input').fill('Qual é o seu nome?');
    await desk.getByTestId('room-chat-send').click();
    await expect(ana.caption).toContainText('Qual é o seu nome?');
    // Without 3D on her device, whoever wrote learns that she has only the text.
    await expect(desk.getByTestId('room-signing-note')).toContainText(
      '“Qual é o seu nome?” foi só em texto.',
    );
    await page.waitForTimeout(3500);
    await expect(bia.caption).toContainText('Qual é o seu nome?');
    expect(await bia.said()).toEqual(['Boa tarde.', 'Quero falar da conta. Senha']);
    expect(
      ana.asked.filter(([target]) => !/^(JoinRoom|Send(Offer|IceCandidate))$/.test(target)),
    ).toEqual([
      ['EndMessage', false],
      ['SendRoomMessage', 'balcao', 'Boa tarde.', 'signed'],
      ['ChooseSign', 1, 'SENHA', 'pt-BR'],
      ['EndMessage', true],
      ['SendRoomMessage', 'balcao', 'Quero falar da conta. Senha', 'signed'],
      ['EndMessage', true],
      ['ReportSigning', 'balcao', 'message-3', 'text-only'],
    ]);

    // The camera starts again with another clock, so its images are another reading.
    await page.getByTestId('room-start-video-btn').click();
    await expect(panel).toBeHidden();
    const first = ana.frames.at(-1);
    await page.getByTestId('room-start-video-btn').click();
    await expect.poll(() => ana.frames.at(-1)).not.toBe(first);
  });
