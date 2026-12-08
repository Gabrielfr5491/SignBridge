export type Via2SourceLanguage = 'pt-BR' | 'en-US';

export type Via2TargetSignLocale = 'LIBRAS-BR' | 'LIBRAS-BA' | 'LIBRAS-SP' | 'ASL-US';

export type TokenCoverageKind =
  'SIGN' | 'FINGERSPELLING_NAME' | 'PRESERVED_NUMBER_TIME' | 'UNCOVERED_TEXT';

export type PhraseCoverageStatus = 'COVERED' | 'PARTIAL' | 'UNCOVERED' | 'AMBIGUOUS';

export interface AmbiguityOption {
  id: string;
  label: string;
  targetConceptOrSense: string;
  isCoveredInLibras: boolean;
}

export interface AmbiguityPrompt {
  term: string;
  question: string;
  options: readonly AmbiguityOption[];
}

export interface PhraseCatalogEntry {
  id: string;
  category: 'greeting' | 'info' | 'campus';
  categoryLabel: string;
  ptBrText: string;
  librasCovered: boolean;
  librasVideoUrl: string | null;
  librasCaptionVttUrl: string | null;
  librasGlossSummary: string;
  aslSeparateNotes: string;
  practiceConceptIds: readonly string[];
  isAmbiguous?: boolean;
}

export interface TextToSignRequest {
  text: string;
  sourceLanguage: Via2SourceLanguage;
  targetSignLocale: Via2TargetSignLocale;
  disambiguationChoice?: string | null;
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
  tokenKind?: TokenCoverageKind | string;
  preservedSurfaceText?: string | null;
  semanticRole?: string | null;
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
  coverageStatus?: PhraseCoverageStatus;
  untranslatedSpans?: readonly string[];
  ambiguityPrompt?: AmbiguityPrompt | null;
  reviewedVideoUrl?: string | null;
  reviewedCaptionVttUrl?: string | null;
}
