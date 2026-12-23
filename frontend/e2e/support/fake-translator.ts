import { expect, Page, WebSocketRoute } from '@playwright/test';
import { MessageType, NullLogger } from '@microsoft/signalr';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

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
const signs = { options: ['Banco', 'Pix', 'Conta', 'Senha'].map(option) };

/** The camera sees raised hands all the time, and the server says that a sign was made when the test asks for it. */
export async function fakeTranslator(page: Page) {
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
  await page.route('**/hubs/sign/negotiate?*', (route) =>
    route.fulfill({
      json: {
        negotiateVersion: 1,
        connectionId: 'fake-translator',
        connectionToken: 'fake-translator',
        availableTransports: [{ transport: 'WebSockets', transferFormats: ['Binary'] }],
      },
    }),
  );
  const protocol = new MessagePackHubProtocol();
  const seen = { sessionId: '', timestampMs: 0 };
  /** What the page asked of the server, without the images. */
  const asked: [string, ...unknown[]][] = [];
  let socket: WebSocketRoute | undefined;
  let read: { id: number; chosen: Option | null; from: number; options: Option[] }[] = [];
  const run = () => ({
    id: 1,
    text: read.flatMap(({ chosen }) => (chosen ? [chosen.text] : [])).join(' '),
    signs: read.map((sign) => ({ ...sign, to: sign.from + 900, automatic: false })),
  });
  const answer = (id: unknown, chosen: Option) => {
    read = read.map((sign) => (sign.id === id ? { ...sign, chosen } : sign));
  };
  await page.routeWebSocket('**/hubs/sign?*', (ws) => {
    socket = ws;
    ws.onMessage((data) => {
      if (ws !== socket) return; // the last images of the visit before
      if (typeof data === 'string') return ws.send('{}\u001e');
      const bytes = new Uint8Array(data).slice().buffer;
      for (const message of protocol.parseMessages(bytes, NullLogger.instance)) {
        if (message.type !== MessageType.Invocation) continue;
        const [first, second] = message.arguments as [unknown, string];
        if (message.target === 'StreamHolisticFrame') Object.assign(seen, first);
        else asked.push([message.target, ...message.arguments]);
        if (message.target === 'ChooseSign')
          answer(first, option(second.charAt(0) + second.slice(1).toLowerCase()));
        if (message.target === 'ChooseWord') answer(first, spelledOption(second));
        if (message.target === 'RemoveSign') read = read.filter((sign) => sign.id !== first);
        if (message.invocationId)
          ws.send(
            Buffer.from(
              protocol.writeMessage({
                type: MessageType.Completion,
                invocationId: message.invocationId,
                result: /(Sign|Word)$/.test(message.target) ? run() : null,
              }),
            ),
          );
      }
    });
  });

  const visit = async () => {
    socket = undefined;
    read = [];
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
    read = [...read, { id: read.length + 1, chosen: null, from, ...what }];
    socket!.send(
      Buffer.from(
        protocol.writeMessage({
          type: MessageType.Invocation,
          target: 'CameraStatusUpdate',
          arguments: [
            {
              state: 'UNRECOGNIZED_SIGN',
              message: 'Escolha o sinal.',
              confidence: 0,
              sessionId: seen.sessionId,
              suggestions: [],
              run: run(),
            },
          ],
        }),
      ),
    );
  };
  const sign = async () => {
    await make(signs);
    await expect(page.getByText('Qual sinal você fez?')).toBeVisible();
  };
  const spell = async (letters: string, words: string[]) => {
    await make({ spelled: letters, options: words.map(spelledOption) });
    await expect(page.getByText('Qual palavra você soletrou?')).toBeVisible();
  };
  return { asked, visit, sign, spell };
}
