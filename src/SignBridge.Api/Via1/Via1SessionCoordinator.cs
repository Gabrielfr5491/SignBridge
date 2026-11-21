using System.Collections.Concurrent;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Api.Via1;

/// <summary>
/// Provisional Stage-1 output paired with the deterministic NLP Stage-2 request for async refinement.
/// </summary>
public sealed record Via1SegmentDispatch(
    UnifiedTranslationResult Provisional,
    GlossToSentenceRequest RefinementRequest);

/// <summary>
/// Manages per-connection <see cref="KineticActionSpotter"/> state and pre-allocated sequence buffers
/// so continuous webcam streams execute real-time sign spotting and ONNX inference without per-frame GC pressure.
/// </summary>
public sealed class Via1SessionCoordinator
{
    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.Ordinal);
    private readonly Via1ClassifierRegistry _classifierRegistry;

    public Via1SessionCoordinator(Via1ClassifierRegistry classifierRegistry)
    {
        _classifierRegistry = classifierRegistry;
    }

    public bool TryProcessFrame(
        string connectionId,
        HolisticFramePayload frame,
        string targetLanguage,
        out Via1SegmentDispatch? dispatch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(frame);

        dispatch = null;
        SessionState state = _sessions.GetOrAdd(connectionId, static _ => new SessionState());

        SignLocale sourceLocale = ParseOrDefaultLocale(frame.SourceLanguage);
        string normalizedTargetLang = RuleBasedGlossToSentenceSynthesizer.NormalizeTargetLanguage(targetLanguage);

        KineticSegmentMetadata segment;
        SignClassificationResult classification;

        lock (state.SyncLock)
        {
            if (!state.Spotter.TryProcessFrame(frame, state.SequenceBuffer, out segment))
            {
                return false;
            }

            ISignClassifier classifier = _classifierRegistry.ResolveClassifier(sourceLocale);
            classification = classifier.Classify(state.SequenceBuffer);
        }

        string provisionalGloss = RuleBasedTextToGlossSynthesizer.ResolveTargetGloss(
            classification.ConceptId,
            sourceLocale);

        string directionalCode = segment.DirectionalVerb.WireCode;
        var provisional = new UnifiedTranslationResult
        {
            SessionId = frame.SessionId,
            TimestampMs = segment.EndTimestampMs,
            ConceptId = classification.ConceptId,
            ProvisionalGloss = provisionalGloss,
            RefinedSentence = null,
            SourceLanguage = sourceLocale.Code,
            TargetLanguage = normalizedTargetLang,
            DirectionalVector = directionalCode,
            Confidence = classification.Confidence,
            IsFinal = false,
        };

        var nlpRequest = new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput(
                    ConceptId: classification.ConceptId,
                    Gloss: provisionalGloss,
                    DirectionalVector: directionalCode,
                    FacialExpressionHint: segment.FacialExpressionHint),
            ],
            SourceSignLocale: sourceLocale.Code,
            TargetLanguage: normalizedTargetLang);

        dispatch = new Via1SegmentDispatch(provisional, nlpRequest);
        return true;
    }

    public void RemoveConnection(string connectionId)
    {
        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            _sessions.TryRemove(connectionId, out _);
        }
    }

    private static SignLocale ParseOrDefaultLocale(string? sourceLanguage)
    {
        if (string.IsNullOrWhiteSpace(sourceLanguage))
        {
            return SignLocale.Parse(SignLocale.LibrasBr);
        }

        try
        {
            return SignLocale.Parse(sourceLanguage.Trim());
        }
        catch (ArgumentException)
        {
            return SignLocale.Parse(SignLocale.LibrasBr);
        }
    }

    private sealed class SessionState
    {
        public readonly KineticActionSpotter Spotter = new();
        public readonly float[] SequenceBuffer = new float[SignFeatureLayout.TotalFeatureCount];
        public readonly object SyncLock = new();
    }
}

