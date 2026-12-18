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
  private async post<T>(path: string, body: object, token?: string): Promise<T> {
    if (!this.configured || !this.config) throw Error('config');
    const res = await fetch(this.config.url + path, {
      method: 'POST',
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
  visit<T>(op: string, code: string) {
    return this.post<T>('/rest/v1/rpc/sb_visit', { op, code });
  }
}
