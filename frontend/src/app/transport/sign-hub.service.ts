import { Injectable, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import {
  HolisticEchoDto,
  HolisticFramePayload,
  UnifiedTranslationResult,
} from '../contracts/holistic.contracts';

export type SignConnectionStatus =
  'disconnected' | 'connecting' | 'connected' | 'reconnecting' | 'error';

/** A sign that looks like the one that was not recognized. */
export interface SignSuggestion {
  gloss: string;
  text: string;
  /** Not a sign but a word made letter by letter, as names are. */
  spelled?: boolean;
}

/** One sign the camera read by itself, outside the sentences it knows. */
export interface ReadSign {
  id: number;
  /** Null while it is a question to the person. */
  chosen: SignSuggestion | null;
  /** There was so little doubt that nobody was asked. */
  automatic: boolean;
  /** The letters that were read, when the person spelled a word. */
  spelled?: string | null;
  options: readonly SignSuggestion[];
  /** When it was made, in the time of the camera frames. */
  from?: number;
  to?: number;
}

/** Signs made in a row, and the ones already decided as a sentence. */
export interface SignRun {
  id: number;
  text: string;
  signs: readonly ReadSign[];
}

export interface CameraRecognitionStatusUpdate {
  state: 'HANDS_OUT_OF_FRAME' | 'UNRECOGNIZED_SIGN' | 'PARTIAL_RESULT' | 'RECOGNIZED' | string;
  message: string;
  confidence: number;
  sessionId?: string;
  suggestions?: readonly SignSuggestion[];
  run?: SignRun | null;
}

@Injectable({ providedIn: 'root' })
export class SignHubService {
  private connection: HubConnection | null = null;
  private readonly statusSignal = signal<SignConnectionStatus>('disconnected');
  private readonly errorMessageSignal = signal<string | null>(null);
  private readonly latestTranslationSignal = signal<UnifiedTranslationResult | null>(null);
  private readonly latestCameraStatusSignal = signal<CameraRecognitionStatusUpdate | null>(null);

  readonly connectionStatus = this.statusSignal.asReadonly();
  readonly lastError = this.errorMessageSignal.asReadonly();
  readonly latestTranslation = this.latestTranslationSignal.asReadonly();
  readonly latestCameraStatus = this.latestCameraStatusSignal.asReadonly();

  private connectionVersion = 0;

  async connect(apiBaseUrl: string): Promise<void> {
    if (this.connection?.state === HubConnectionState.Connected) {
      return;
    }

    const stopPrevious = this.disconnect();
    const version = this.connectionVersion;
    await stopPrevious;
    if (version !== this.connectionVersion) return;
    this.statusSignal.set('connecting');
    this.errorMessageSignal.set(null);

    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const hubUrl = `${normalizedBase}/hubs/sign`;

    const conn = new HubConnectionBuilder()
      .withUrl(hubUrl)
      .withHubProtocol(new MessagePackHubProtocol())
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    const isCurrent = () => this.connection === conn && this.connectionVersion === version;
    conn.onreconnecting(() => {
      if (!isCurrent()) return;
      this.latestCameraStatusSignal.set(null);
      this.statusSignal.set('reconnecting');
    });

    conn.onreconnected(() => {
      if (!isCurrent()) return;
      this.statusSignal.set('connected');
    });

    conn.on('TranslationUpdate', (update: UnifiedTranslationResult) => {
      if (isCurrent()) this.latestTranslationSignal.set(update);
    });

    conn.on('CameraStatusUpdate', (status: CameraRecognitionStatusUpdate) => {
      // The translator detects missing hands on these same frames, before the round trip.
      if (isCurrent() && status.state !== 'HANDS_OUT_OF_FRAME') {
        this.latestCameraStatusSignal.set(status);
      }
    });

    conn.onclose((err) => {
      if (!isCurrent()) return;
      if (err) {
        this.statusSignal.set('error');
        this.errorMessageSignal.set(err.message);
      } else {
        this.statusSignal.set('disconnected');
      }
    });

    this.connection = conn;
    try {
      await conn.start();
      if (!isCurrent()) return;
      this.statusSignal.set('connected');
    } catch (err: unknown) {
      if (!isCurrent()) return;
      this.connection = null;
      this.statusSignal.set('error');
      this.errorMessageSignal.set(err instanceof Error ? err.message : String(err));
      throw err;
    }
  }

  async echoFrame(payload: HolisticFramePayload): Promise<HolisticEchoDto> {
    if (!this.connection || this.connection.state !== HubConnectionState.Connected) {
      throw new Error('SignalR connection is not active.');
    }

    return this.connection.invoke<HolisticEchoDto>('EchoFrame', payload);
  }

  async ping(): Promise<number> {
    if (!this.connection || this.connection.state !== HubConnectionState.Connected) {
      throw new Error('SignalR connection is not active.');
    }

    const startedAtMs = performance.now();
    await this.connection.invoke<number>('Ping', Date.now());
    return performance.now() - startedAtMs;
  }

  sendHolisticFrame(payload: HolisticFramePayload, targetLanguage = 'pt-BR'): void {
    if (!this.connection || this.connection.state !== HubConnectionState.Connected) {
      return;
    }

    void this.connection.send('StreamHolisticFrame', payload, targetLanguage).catch(() => {
      // Keep real-time streaming resilient if a transient reconnect occurs.
    });
  }

  async streamHolisticFrame(
    payload: HolisticFramePayload,
    targetLanguage = 'pt-BR',
  ): Promise<UnifiedTranslationResult | null> {
    if (!this.connection || this.connection.state !== HubConnectionState.Connected) {
      throw new Error('SignalR connection is not active.');
    }

    return this.connection.invoke<UnifiedTranslationResult | null>(
      'StreamHolisticFrame',
      payload,
      targetLanguage,
    );
  }

  /** Says which sign it was. Null when the server does not have that sign any more. */
  chooseSign(signId: number, gloss: string, targetLanguage: string): Promise<SignRun | null> {
    return this.ask<SignRun | null>(null, 'ChooseSign', signId, gloss, targetLanguage);
  }

  /** Says which word the person spelled. */
  chooseWord(signId: number, word: string, targetLanguage: string): Promise<SignRun | null> {
    return this.ask<SignRun | null>(null, 'ChooseWord', signId, word, targetLanguage);
  }

  /** Says that what the camera saw was not a sign. */
  removeSign(signId: number, targetLanguage: string): Promise<SignRun | null> {
    return this.ask<SignRun | null>(null, 'RemoveSign', signId, targetLanguage);
  }

  findSigns(typed: string, targetLanguage: string): Promise<readonly SignSuggestion[]> {
    return this.ask<readonly SignSuggestion[]>([], 'FindSigns', typed, targetLanguage);
  }

  /** Another person is going to sign: the server stops comparing with how the last one signs. */
  async forgetSigns(): Promise<void> {
    await this.ask<void>(undefined, 'ForgetSigns');
  }

  private async ask<T>(otherwise: T, method: string, ...values: unknown[]): Promise<T> {
    if (this.connection?.state !== HubConnectionState.Connected) return otherwise;
    try {
      return await this.connection.invoke<T>(method, ...values);
    } catch {
      return otherwise; // the person can still write the message by hand
    }
  }

  clearRecognitionStatus(): void {
    this.latestCameraStatusSignal.set(null);
    this.latestTranslationSignal.set(null);
  }

  async disconnect(): Promise<void> {
    this.connectionVersion++;
    const existing = this.connection;
    this.connection = null;
    this.latestCameraStatusSignal.set(null);
    this.latestTranslationSignal.set(null);
    this.statusSignal.set('disconnected');
    if (existing) await existing.stop();
  }
}
