import { Injectable, signal } from '@angular/core';
import { AvatarStageState } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from './api-base-url';

export type ApiHealthState = 'checking' | 'starting' | 'ready' | 'offline';

@Injectable({ providedIn: 'root' })
export class ShellStatusService {
  readonly apiBaseUrl = signal(resolveSignBridgeApiBaseUrl());
  readonly apiHealth = signal<ApiHealthState>('checking');
  readonly cameraModels = signal<Readonly<{ libras: boolean | null; asl: boolean | null }>>({
    libras: null,
    asl: null,
  });
  private lastReady: { base: string; at: number } | null = null;

  confirmApiReady(base: string): void {
    this.lastReady = { base, at: Date.now() };
    this.apiHealth.set('ready');
  }

  hasRecentApiResponse(base: string): boolean {
    return (
      this.apiHealth() === 'ready' &&
      this.lastReady?.base === base &&
      Date.now() - this.lastReady.at < 10 * 60_000
    );
  }

  readonly avatarStageState = signal<AvatarStageState>('loading');
}
