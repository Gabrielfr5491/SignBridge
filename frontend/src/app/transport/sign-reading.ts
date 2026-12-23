import { HubConnection, HubConnectionState } from '@microsoft/signalr';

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

/** What a person can answer about the signs the camera saw, alone in the translator or in a room. */
export abstract class SignReading {
  protected abstract connection: HubConnection | null;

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

  /** What was read so far was sent or erased. After a touch, the hand that goes down is not a sign. */
  async endMessage(touched: boolean): Promise<void> {
    await this.ask<void>(undefined, 'EndMessage', touched);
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
}
