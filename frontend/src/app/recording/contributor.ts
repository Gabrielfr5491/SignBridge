/**
 * The code tells which recordings are of one person, here and at /gravar. Without a name or an account, it is the only
 * way to continue or delete them.
 */
const codeKey = 'signbridge.recorder.v1';
const codePattern = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/;

export function isCode(text: string): boolean {
  return codePattern.test(text);
}

export function storedCode(): string | null {
  try {
    const code = localStorage.getItem(codeKey);
    return code && isCode(code) ? code : null;
  } catch {
    return null;
  }
}

export function storeCode(code: string | null): void {
  try {
    if (code) localStorage.setItem(codeKey, code);
    else localStorage.removeItem(codeKey);
  } catch {
    /* The code still works while the page is open, and the page shows it. */
  }
}

export function isStatus(error: unknown, status: number): boolean {
  return error instanceof Error && error.message === String(status);
}

/** What to tell a person whose request did not work. */
export function serviceProblem(error: unknown): string {
  return isStatus(error, 429)
    ? 'Muitas pessoas estão entrando agora. Tente de novo em alguns minutos.'
    : 'Não foi possível falar com o serviço. Confira sua internet e tente de novo.';
}
