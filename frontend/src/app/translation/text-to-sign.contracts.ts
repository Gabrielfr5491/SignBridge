export type Via2SourceLanguage = 'pt-BR' | 'en-US';

export type Via2TargetSignLocale = 'LIBRAS-BR' | 'LIBRAS-BA' | 'LIBRAS-SP' | 'ASL-US';

export interface TextToSignRequest {
  text: string;
  sourceLanguage: Via2SourceLanguage;
  targetSignLocale: Via2TargetSignLocale;
}

export interface TextToSignPlaybackItem {
  conceptId: string;
  gloss: string;
  isFingerspelling: boolean;
  fingerspellingWord: string | null;
  directionalVector: string;
  facialExpressionHint: string | null;
  validationStatus: string;
  usedRegionalFallback: boolean;
  clipUrl: string | null;
  letterClipUrls: readonly string[];
}

export interface TextToSignResponse {
  normalizedInput: string;
  sourceLanguage: string;
  targetSignLocale: string;
  engine: string;
  usedFallback: boolean;
  cacheHit: boolean;
  fallbackReason: string | null;
  crossFadeSeconds: number;
  items: readonly TextToSignPlaybackItem[];
}
