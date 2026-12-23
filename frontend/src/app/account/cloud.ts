import { Injectable, signal } from '@angular/core';

declare global {
  interface Window {
    __SB_PUBLIC__?: { url: string; key: string };
  }
}
interface Session {
  token: string;
  email: string;
  until: number;
}
const recoveryKey = 'signbridge.recovery.v1';
const sessionKey = 'signbridge.session.v1';
function saved() {
  try {
    const s = JSON.parse(sessionStorage.getItem(sessionKey) ?? 'null') as Session | null;
    return s?.token && s.until > Date.now() ? s : null;
  } catch {
    return null;
  }
}

@Injectable({ providedIn: 'root' })
export class Cloud {
  private readonly config = typeof window === 'undefined' ? undefined : window.__SB_PUBLIC__;
  readonly configured = !!this.config?.url && !!this.config?.key;
  readonly session = signal(saved());
  private async post<T>(path: string, body: object, token?: string, method = 'POST'): Promise<T> {
    if (!this.configured || !this.config) throw Error('config');
    const res = await fetch(this.config.url + path, {
      method,
      headers: {
        apikey: this.config.key,
        'Content-Type': 'application/json',
        ...(token ? { Authorization: 'Bearer ' + token } : {}),
      },
      body: JSON.stringify(body),
      referrerPolicy: 'no-referrer',
      signal: AbortSignal.timeout?.(20000),
    });
    if (!res.ok) {
      if (token && res.status === 401 && token === this.session()?.token) this.clear();
      throw Error(String(res.status));
    }
    const value = await res.text();
    return JSON.parse(value || 'null') as T;
  }
  private authRedirect() {
    return encodeURIComponent(new URL('/conta', window.location.origin).href);
  }

  async resendConfirmation(email: string) {
    await this.post('/auth/v1/resend?redirect_to=' + this.authRedirect(), {
      email: email.trim(),
      type: 'signup',
    });
  }

  async requestRecovery(email: string) {
    const verifier = Array.from(crypto.getRandomValues(new Uint8Array(32)), (byte) =>
      byte.toString(16).padStart(2, '0'),
    ).join('');
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
    const challenge = btoa(String.fromCharCode(...new Uint8Array(digest)))
      .replaceAll('+', '-')
      .replaceAll('/', '_')
      .replace(/=+$/, '');
    const pending = JSON.stringify({ verifier, until: Date.now() + 60 * 60 * 1000 });
    localStorage.setItem(recoveryKey, pending);
    try {
      await this.post('/auth/v1/recover?redirect_to=' + this.authRedirect(), {
        email: email.trim(),
        code_challenge: challenge,
        code_challenge_method: 's256',
      });
    } catch (error) {
      if (localStorage.getItem(recoveryKey) === pending) localStorage.removeItem(recoveryKey);
      throw error;
    }
  }

  async exchangeRecovery(code: string) {
    const cached = localStorage.getItem(recoveryKey);
    localStorage.removeItem(recoveryKey);
    const value = JSON.parse(cached ?? 'null') as { verifier: string; until: number } | null;
    if (!value || value.until <= Date.now() || !/^[0-9a-f]{64}$/.test(value.verifier))
      throw Error('recovery verifier');
    const result = await this.post<{ access_token?: string }>('/auth/v1/token?grant_type=pkce', {
      auth_code: code,
      code_verifier: value.verifier,
    });
    if (!result.access_token) throw Error('recovery token');
    return result.access_token;
  }

  async updateRecoveredPassword(password: string, token: string) {
    await this.post('/auth/v1/user', { password }, token, 'PUT');
    await this.post('/auth/v1/logout?scope=local', {}, token).catch(() => undefined);
  }

  async login(email: string, password: string, register: boolean) {
    const result = await this.post<{
      access_token?: string;
      expires_in: number;
      user?: { email: string };
    }>(register ? '/auth/v1/signup' : '/auth/v1/token?grant_type=password', {
      email: email.trim(),
      password,
    });
    if (!result.access_token) return false;
    const session = {
      token: result.access_token,
      email: result.user?.email ?? email.trim(),
      until: Date.now() + result.expires_in * 1000,
    };
    this.session.set(session);
    try {
      sessionStorage.setItem(sessionKey, JSON.stringify(session));
    } catch {
      /* Memory only. */
    }
    return true;
  }
  private clear() {
    this.session.set(null);
    try {
      sessionStorage.removeItem(sessionKey);
    } catch {
      /* Memory only. */
    }
  }
  async logout() {
    const token = this.session()?.token;
    this.clear();
    if (token) await this.post('/auth/v1/logout?scope=local', {}, token);
  }
  async account<T = boolean>(op: string, arg: object = {}) {
    const s = this.session();
    if (!s || s.until <= Date.now()) {
      this.clear();
      throw Error('expired');
    }
    return this.post<T>('/rest/v1/rpc/sb_account', { op, arg }, s.token);
  }
  /** Review of contributed recordings. The database only answers platform administrators. */
  async recordings<T>(op: string, arg: object = {}) {
    const token = this.session()?.token;
    if (!token) throw Error('401');
    return this.post<T>('/rest/v1/rpc/sb_recordings', { op, arg }, token);
  }
  record<T>(op: string, code: string | null, arg: object = {}) {
    return this.post<T>('/rest/v1/rpc/sb_record', { op, code, arg });
  }
  visit<T>(op: string, code: string) {
    return this.post<T>('/rest/v1/rpc/sb_visit', { op, code });
  }
}
