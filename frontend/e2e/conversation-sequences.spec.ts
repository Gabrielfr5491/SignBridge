import { test, expect, WebSocketRoute } from '@playwright/test';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import { MessageType, NullLogger } from '@microsoft/signalr';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

test('continuously reviews simulated camera fragments and prepares a full reply without turning off camera', async ({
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
        connectionId: 'conversation-test',
        connectionToken: 'conversation-test',
        availableTransports: [{ transport: 'WebSockets', transferFormats: ['Binary'] }],
      },
    }),
  );
  let socket: WebSocketRoute | undefined;
  let sentSession = '';
  const protocol = new MessagePackHubProtocol();
  await page.routeWebSocket('**/hubs/sign?*', (ws) => {
    socket = ws;
    ws.onMessage((data) => {
      if (typeof data === 'string' && data.includes('"protocol"')) ws.send('{}\u001e');
      else if (typeof data !== 'string') {
        const bytes = new Uint8Array(data).slice().buffer;
        for (const message of protocol.parseMessages(bytes, NullLogger.instance)) {
          if (message.type === MessageType.Invocation && message.target === 'StreamHolisticFrame') {
            const frame = message.arguments[0] as { sessionId: string };
            sentSession = frame.sessionId;
          }
        }
      }
    });
  });
  await page.route(/\/worker-[A-Z0-9]+\.js$/, (route) =>
    route.fulfill({
      contentType: 'application/javascript',
      body: `self.onmessage=({data})=>{if(data.type==='INIT'){self.postMessage({type:'READY',delegate:'CPU',initTimeMs:1,warmUpMs:0});return;}data.bitmap.close();self.postMessage({type:'RESULT',detectMs:1,payload:{sessionId:data.sessionId,timestampMs:data.timestampMs,sourceLanguage:data.sourceLanguage,isMirrored:data.isMirrored,poseWorldLandmarks:Array(99).fill(0),leftHandWorldLandmarks:Array(63).fill(0),rightHandWorldLandmarks:[],faceBlendshapes:[]}});};`,
    }),
  );
  let covered = false;
  await page.route('**/api/translate/text-to-sign', (route) =>
    route.fulfill({
      json: {
        targetSignLocale: 'LIBRAS-BR',
        sourceLanguage: 'pt-BR',
        coverageStatus: covered ? 'COVERED' : 'PARTIAL',
        untranslatedSpans: covered ? [] : ['onde'],
        items: [
          {
            conceptId: 'VERB_HELP',
            gloss: 'AJUDAR',
            isFingerspelling: false,
            clipUrl: '/api/clips/concepts/verb_help.glb',
            letterClipUrls: [],
            directionalVector: 'NONE',
            facialExpressionHint: null,
            validationStatus: 'PENDENTE_VALIDACAO',
            usedRegionalFallback: false,
          },
        ],
        crossFadeSeconds: 0.22,
      },
    }),
  );
  await page.goto(
    base + '/translator?mode=sign-to-text&conversation=1&webgl=0&api=' + encodeURIComponent(base),
  );
  await expect(page.getByText('Vez de quem usa Libras.')).toBeVisible();
  await page.getByTestId('start-btn').click();
  await expect(page.getByTestId('stop-btn')).toBeVisible();
  await expect(page.getByRole('checkbox', { name: 'Mostrar linhas das mãos' })).toBeVisible();
  await expect.poll(() => sentSession.length).toBeGreaterThan(0);
  const firstSession = sentSession;
  const push = async (
    id: number,
    text: string,
    confidence = 0.95,
    isFinal = true,
    session = firstSession,
    tokenCount = 1,
  ) => {
    await expect.poll(() => !!socket).toBe(true);
    const message = protocol.writeMessage({
      type: MessageType.Invocation,
      target: 'TranslationUpdate',
      arguments: [
        {
          sessionId: session,
          timestampMs: id * 100,
          sequenceId: id,
          tokenCount,
          conceptId: 'VERB_HELP',
          provisionalGloss: 'AJUDAR',
          refinedSentence: text,
          sourceLanguage: 'LIBRAS-BR',
          targetLanguage: 'pt-BR',
          directionalVector: null,
          confidence,
          isFinal,
          isLowConfidence: confidence < 0.65,
        },
      ],
    });
    socket!.send(Buffer.from(message));
  };
  const draft = page.getByTestId('via1-draft-input');
  await push(1, 'Eu preciso de ajuda.', 0.95, false);
  await expect(page.getByTestId('via1-refined-sentence')).toHaveText('Refinando frase...');
  await expect(draft).toHaveValue('');
  await push(1, 'Eu preciso de ajuda.');
  await expect(draft).toHaveValue('Eu preciso de ajuda.');
  await push(2, 'Eu preciso de ajuda para beber água.', 0.95, true, firstSession, 2);
  await expect(draft).toHaveValue('Eu preciso de ajuda para beber água.');
  await push(2, 'Eu preciso de ajuda para beber água.', 0.95, true, firstSession, 2);
  await push(3, 'Frase desconhecida.', 0.25);
  await expect(page.getByTestId('via1-refined-sentence')).toContainText(
    'Não foi possível reconhecer',
  );
  await expect(draft).toHaveValue('Eu preciso de ajuda para beber água.');
  await page.getByTestId('via1-confirm-btn').click();
  await expect(page.getByTestId('via1-confirmed-list')).toContainText(
    'Eu preciso de ajuda para beber água.',
  );
  await expect.poll(() => sentSession).not.toBe(firstSession);
  const secondSession = sentSession;
  await push(9, 'Mensagem anterior atrasada.', 0.95, true, firstSession, 3);
  await expect(draft).toHaveValue('');
  await push(10, 'Olá.', 0.95, true, secondSession);
  await expect(draft).toHaveValue('Olá.');
  await page.getByTestId('via1-next-sign').click();
  await expect(page.getByTestId('stop-btn')).toBeVisible();
  await expect(draft).toHaveValue('Olá.');
  await expect(page.getByTestId('via1-next-status')).toContainText('Pronto para outro sinal');
  await expect.poll(() => sentSession).not.toBe(secondSession);
  const rearmedSession = sentSession;
  await push(11, 'Resultado antigo.', 0.95, true, secondSession);
  await expect(draft).toHaveValue('Olá.');
  await push(12, 'Água.', 0.95, true, rearmedSession);
  await expect(draft).toHaveValue('Olá. Água.');
  await page.getByRole('button', { name: 'Limpar rascunho', exact: true }).click();
  await expect(draft).toHaveValue('');
  await draft.fill('Eu te ajudo.');
  await page.getByTestId('via1-confirm-btn').click();
  const responseMessage = page
    .getByTestId('via1-confirmed-list')
    .getByRole('listitem')
    .filter({ hasText: 'Eu te ajudo.' });
  await expect(responseMessage).toBeVisible();
  await responseMessage.getByTestId('via1-sign-reply').click();
  await expect(page.getByTestId('conversation-reply-status')).toContainText(
    'O avatar não tem sinal para “onde”.',
  );
  await expect(page.getByTestId('conversation-reply-text')).toHaveText('Eu te ajudo.');
  await expect(page.getByTestId('stop-btn')).toBeVisible();
  covered = true;
  await page.getByRole('button', { name: 'Tentar novamente', exact: true }).click();
  await expect(page.getByTestId('conversation-reply-status')).toContainText(
    'Sequência experimental',
  );
  await expect(page.getByTestId('stop-btn')).toBeVisible();
  // Com a resposta aberta nenhum quadro é enviado, então esta é a última sessão antes de fechar.
  const sessionBeforeClose = sentSession;
  await page.getByTestId('conversation-reply-close').click();
  await expect(page.getByTestId('conversation-reply-text')).toBeHidden();
  await expect(page.getByTestId('via1-confirmed-list').locator('li')).toHaveCount(2);
  await expect(page.getByTestId('stop-btn')).toBeVisible();
  await expect.poll(() => sentSession).not.toBe(sessionBeforeClose);
  await push(4, 'Resposta atrasada.', 0.95, true, firstSession);
  await expect(draft).toHaveValue('');
  await push(1, 'Novo turno.', 0.95, true, sentSession);
  await expect(draft).toHaveValue('Novo turno.');
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(391);
  await page.getByTestId('stop-btn').click();
});
