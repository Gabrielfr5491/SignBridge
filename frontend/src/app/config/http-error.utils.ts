export async function buildHttpError(response: Response, prefix: string): Promise<Error> {
  if (response.status === 429) {
    const retryAfter = response.headers?.get?.('Retry-After');
    const waitHint = retryAfter
      ? ` Aguarde ${retryAfter}s e tente novamente.`
      : ' Aguarde alguns segundos.';
    return new Error(`${prefix} (HTTP 429 — limite temporário de requisições).${waitHint}`);
  }

  let detail = '';
  try {
    detail = await response.text();
  } catch {
    detail = '';
  }

  return new Error(`${prefix} (HTTP ${response.status})${detail ? `: ${detail}` : ''}`);
}
