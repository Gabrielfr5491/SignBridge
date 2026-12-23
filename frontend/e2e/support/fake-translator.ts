import { expect, Page, WebSocketRoute } from '@playwright/test';
import { MessageType, NullLogger } from '@microsoft/signalr';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';

export const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const protocol = new MessagePackHubProtocol();

export interface Option {
  gloss: string;
  text: string;
  spelled?: boolean;
}
export const option = (text: string): Option => ({ gloss: text.toUpperCase(), text });
export const spelledOption = (text: string): Option => ({
  gloss: [...text.toUpperCase()].join('-'),
  text,
  spelled: true,
});
export const bankSigns = ['Banco', 'Pix', 'Conta', 'Senha'].map(option);

/** The camera sees raised hands all the time. */
export async function fakeCamera(page: Page) {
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
        pose[46] = pose[49] = -.4;
        self.postMessage({type:'RESULT',detectMs:1,payload:{
          sessionId:data.sessionId,timestampMs:data.timestampMs,sourceLanguage:data.sourceLanguage,isMirrored:true,
          poseWorldLandmarks:pose,leftHandWorldLandmarks:[],
          rightHandWorldLandmarks:Array.from({length:63},(_,i) => .01 + i / 1000),faceBlendshapes:Array(52).fill(.2)
        }});
      };`,
    }),
  );
  await page.route('**/health', (route) =>
    route.fulfill({ json: { status: 'ok', onnx: { librasLoaded: true } } }),
  );
}

/** Answers what the page asks of the hub, and gives back a way to tell the page something. */
export async function fakeHub(
  page: Page,
  hub: string,
  answer: (target: string, values: unknown[]) => unknown,
) {
  await page.route(`**/hubs/${hub}/negotiate?*`, (route) =>
    route.fulfill({
      json: {
        negotiateVersion: 1,
        connectionId: 'fake',
        connectionToken: 'fake',
        availableTransports: [{ transport: 'WebSockets', transferFormats: ['Binary'] }],
      },
    }),
  );
  let socket: WebSocketRoute | undefined;
  await page.routeWebSocket(`**/hubs/${hub}?*`, (ws) => {
    socket = ws;
    ws.onMessage((data) => {
      if (ws !== socket) return; // the last images of the visit before
      if (typeof data === 'string') return ws.send('{}\u001e');
      const bytes = new Uint8Array(data).slice().buffer;
      for (const message of protocol.parseMessages(bytes, NullLogger.instance)) {
        if (message.type !== MessageType.Invocation) continue;
        const result = answer(message.target, message.arguments) ?? null;
        if (message.invocationId)
          ws.send(
            Buffer.from(
              protocol.writeMessage({
                type: MessageType.Completion,
                invocationId: message.invocationId,
                result,
              }),
            ),
          );
      }
    });
  });
  return {
    tell: (target: string, ...values: unknown[]) =>
      socket!.send(
        Buffer.from(
          protocol.writeMessage({ type: MessageType.Invocation, target, arguments: values }),
        ),
      ),
    leave: () => {
      socket = undefined;
    },
  };
}

/** The signs that the server read one by one, and what the person answered about them. */
export function fakeReading() {
  let read: { id: number; chosen: Option | null; from: number; options: Option[] }[] = [];
  const choose = (id: unknown, chosen: Option) => {
    read = read.map((sign) => (sign.id === id ? { ...sign, chosen } : sign));
  };
  const run = () => ({
    id: 1,
    text: read.flatMap(({ chosen }) => (chosen ? [chosen.text] : [])).join(' '),
    signs: read.map((sign) => ({ ...sign, to: sign.from + 900, automatic: false })),
  });
  return {
    clear: () => {
      read = [];
    },
    answer: (target: string, [id, chosen]: unknown[]) => {
      const text = String(chosen);
      if (target === 'ChooseSign') choose(id, option(text.charAt(0) + text.slice(1).toLowerCase()));
      if (target === 'ChooseWord') choose(id, spelledOption(text));
      if (target === 'RemoveSign') read = read.filter((sign) => sign.id !== id);
      return /(Sign|Word)$/.test(target) ? run() : null;
    },
    add: (from: number, sign: { options: Option[]; spelled?: string }, sessionId: string) => {
      read = [...read, { id: read.length + 1, chosen: null, from, ...sign }];
      return {
        state: 'UNRECOGNIZED_SIGN',
        message: 'Escolha o sinal.',
        confidence: 0,
        sessionId,
        suggestions: [],
        run: run(),
      };
    },
  };
}

/** The translator, with a server that says that a sign was made when the test asks for it. */
export async function fakeTranslator(page: Page) {
  await fakeCamera(page);
  const seen = { sessionId: '', timestampMs: 0 };
  /** What the page asked of the server, without the images. */
  const asked: [string, ...unknown[]][] = [];
  const reading = fakeReading();
  const hub = await fakeHub(page, 'sign', (target, values) => {
    if (target === 'StreamHolisticFrame') Object.assign(seen, values[0]);
    else asked.push([target, ...values]);
    return reading.answer(target, values);
  });

  const visit = async () => {
    hub.leave();
    reading.clear();
    seen.timestampMs = 0;
    await page.goto(
      base + '/translator?mode=sign-to-text&conversation=1&webgl=0&api=' + encodeURIComponent(base),
    );
    await page.getByTestId('start-btn').click();
    await expect.poll(() => seen.timestampMs).toBeGreaterThan(0);
  };
  const make = async (what: { options: Option[]; spelled?: string }) => {
    const from = seen.timestampMs + 300;
    await expect.poll(() => seen.timestampMs).toBeGreaterThan(from + 1300);
    hub.tell('CameraStatusUpdate', reading.add(from, what, seen.sessionId));
  };
  const sign = async () => {
    await make({ options: bankSigns });
    await expect(page.getByText('Qual sinal você fez?')).toBeVisible();
  };
  const spell = async (letters: string, words: string[]) => {
    await make({ spelled: letters, options: words.map(spelledOption) });
    await expect(page.getByText('Qual palavra você soletrou?')).toBeVisible();
  };
  return { asked, visit, sign, spell };
}
