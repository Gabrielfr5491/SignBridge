// Verifies public entry points and, optionally, an explicitly selected SignBridge API.
const [frontendInput, apiInput] = process.argv.slice(2);

function baseUrl(value) {
  const url = new URL(value);
  if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password || url.search || url.hash) {
    throw new Error('Use uma URL base HTTP(S) sem segredos, consulta ou fragmento.');
  }
  return url.href.replace(/\/$/, '');
}

if (!frontendInput) {
  console.error('Uso: node scripts/check-product.mjs URL_DO_SITE [URL_DA_API]');
  process.exit(2);
}

const frontend = baseUrl(frontendInput);
const api = apiInput ? baseUrl(apiInput) : null;
const get = (url, init = {}) => fetch(url, { ...init, signal: AbortSignal.timeout(15000) });

async function check(label, job) {
  try {
    const result = await job();
    console.log('OK · ' + label + (result ? ' · ' + result : ''));
    return true;
  } catch (error) {
    console.error('FALHA · ' + label + ' · ' + error.message);
    return false;
  }
}

const paths = ['/', '/translator', '/training', '/room'];
const checks = paths.map((path) => check('Página ' + path, async () => {
  const result = await get(frontend + path);
  if (!result.ok || !(await result.text()).includes('<sb-root')) {
    throw new Error('A página não entregou a aplicação (HTTP ' + result.status + ').');
  }
}));

checks.push(check('Mídia ilustrativa e legenda', async () => {
  const path = '/assets/videos/sinais/ola-onde-fica-o-banheiro';
  const [video, caption] = await Promise.all([
    get(frontend + path + '.webm', { method: 'HEAD' }),
    get(frontend + path + '.vtt'),
  ]);
  if (!video.ok || !video.headers.get('content-type')?.startsWith('video/webm')) {
    throw new Error('Vídeo ausente ou formato incorreto (HTTP ' + video.status + ').');
  }
  if (video.headers.get('cache-control')?.includes('immutable')) {
    throw new Error('O navegador guardaria o vídeo antigo depois de uma regravação.');
  }
  if (!caption.ok || !(await caption.text()).startsWith('WEBVTT')) {
    throw new Error('Legenda não disponível (HTTP ' + caption.status + ').');
  }
}));

if (api) {
  checks.push(check('API /health', async () => {
    const response = await get(api + '/health');
    if (!response.ok) throw new Error('HTTP ' + response.status + '. O site e a API são verificados separadamente.');
    const body = await response.json();
    if (body.service !== 'SignBridge.Api') throw new Error('Resposta não identificada como SignBridge.');
    return 'modelo Libras ' + (body.onnx?.librasLoaded === true ? 'carregado' : 'não confirmado');
  }));
  checks.push(check('Texto → sinais de teste', async () => {
    const response = await get(api + '/api/translate/text-to-sign', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ text: 'Quero água', sourceLanguage: 'pt-BR', targetSignLocale: 'LIBRAS-BR' }),
    });
    if (!response.ok) throw new Error('HTTP ' + response.status + '.');
    const data = await response.json();
    if (!Array.isArray(data.items) || !data.items.some(({ conceptId }) => conceptId === 'NOUN_WATER')) {
      throw new Error('Saída de referência não encontrada. Isto não é um teste de fluência.');
    }
  }));
} else {
  console.log('PULADO · API não informada; só o site e a mídia serão verificados.');
}
const results = await Promise.all(checks);
process.exitCode = results.every(Boolean) ? 0 : 1;
