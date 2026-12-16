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
  readonly avatarStageState = signal<AvatarStageState>('loading');
}
