export type Via1TargetSpokenLanguage = 'pt-BR' | 'en-US';

export type Via1SourceSignLocale = 'LIBRAS-BR' | 'LIBRAS-BA' | 'LIBRAS-SP' | 'ASL-US';

export interface GlossToSentenceToken {
  conceptId: string;
  gloss: string;
  directionalVector: string;
  facialExpressionHint: string | null;
}

export interface GlossToSentenceRequest {
  tokens: readonly GlossToSentenceToken[];
  sourceSignLocale: Via1SourceSignLocale;
  targetLanguage: Via1TargetSpokenLanguage;
}

export interface GlossToSentenceResponse {
  sentence: string;
  targetLanguage: string;
  sourceSignLocale: string;
  engine: string;
  usedFallback: boolean;
  cacheHit: boolean;
  fallbackReason: string | null;
  requiresReview?: boolean;
  reviewReason?: string | null;
}
