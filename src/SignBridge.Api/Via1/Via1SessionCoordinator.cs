using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using MessagePack;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Api.Via1;

/// <summary>
/// Configuration governing Via 1 confidence rejection, 1-Euro wrist smoothing, and multi-sign sentence buffering.
/// </summary>
public sealed record Via1SessionOptions(
    float MinConfidenceThreshold = Via1SessionOptions.DefaultMinConfidenceThreshold,
    float LowConfidenceWarningThreshold = Via1SessionOptions.DefaultLowConfidenceWarningThreshold,
    long SentenceWindowSilenceMs = Via1SessionOptions.DefaultSentenceWindowSilenceMs,
    int MaxTokensPerSentence = Via1SessionOptions.DefaultMaxTokensPerSentence,
    OneEuroFilterOptions? WristFilterOptions = null)
{
    public const string MinConfidenceEnvVar = "SIGNBRIDGE_ONNX_MIN_CONFIDENCE";
    public const float DefaultMinConfidenceThreshold = 0.55f;
    public const float DefaultLowConfidenceWarningThreshold = 0.70f;
    public const long DefaultSentenceWindowSilenceMs = 1800L;
    public const int DefaultMaxTokensPerSentence = 6;

    public static OneEuroFilterOptions DefaultWristFilterOptions { get; } =
        new(MinCutoffHz: 6.0f, Beta: 0.50f, DerivativeCutoffHz: 3.0f);

    public static Via1SessionOptions Default { get; } = new(
        MinConfidenceThreshold: ResolveMinConfidenceFromEnv(),
        LowConfidenceWarningThreshold: DefaultLowConfidenceWarningThreshold,
        SentenceWindowSilenceMs: DefaultSentenceWindowSilenceMs,
        MaxTokensPerSentence: DefaultMaxTokensPerSentence,
        WristFilterOptions: DefaultWristFilterOptions);

    private static float ResolveMinConfidenceFromEnv()
    {
        string? raw = Environment.GetEnvironmentVariable(MinConfidenceEnvVar);
        if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            && float.IsFinite(parsed))
        {
            return Math.Clamp(parsed, 0f, 0.99f);
        }

        return DefaultMinConfidenceThreshold;
    }
}

/// <summary>
/// Honest camera recognition state communicated to the UI so the camera knows when not to answer.
/// </summary>
[MessagePackObject]
public sealed record Via1CameraRecognitionStatus
{
    [Key("state")]
    public required string State { get; init; }

    [Key("message")]
    public required string Message { get; init; }

    [Key("confidence")]
    public float Confidence { get; init; }

    [Key("sessionId")]
    public string? SessionId { get; init; }

    /// <summary>Signs that look like the last one that was not recognized, for the person to pick the right one.</summary>
    [Key("suggestions")]
    public IReadOnlyList<Via1SignSuggestion> Suggestions { get; init; } = [];

    /// <summary>All the signs made in a row, decided or not.</summary>
    [Key("run")]
    public Via1SignRun? Run { get; init; }
}

[MessagePackObject]
public sealed record Via1SignSuggestion
{
    /// <summary>The name of the sign, the same one the avatar uses when it knows the sign.</summary>
    [Key("gloss")]
    public required string Gloss { get; init; }

    [Key("text")]
    public required string Text { get; init; }

    /// <summary>It is not a sign but a word made letter by letter. Then the gloss is its letters: <c>A-N-A</c>.</summary>
    [Key("spelled")]
    public bool Spelled { get; init; }
}

/// <summary>
/// Provisional Stage-1 output paired with monotonic <see cref="SequenceId"/> and the Stage-2 multi-token NLP request.
/// </summary>
public sealed record Via1SegmentDispatch(
    long SequenceId,
    UnifiedTranslationResult Provisional,
    GlossToSentenceRequest RefinementRequest);

/// <summary>
/// Manages per-connection <see cref="OneEuroFilter3D"/> wrist smoothing, <see cref="KineticActionSpotter"/> state,
/// ONNX confidence thresholding, and temporal sentence buffering for continuous webcam streams.
/// </summary>
public sealed class Via1SessionCoordinator
{
    /// <summary>Marks results that are whole sentences. Lowercase, so clients never take it for a catalogue concept.</summary>
    public const string SentenceConceptId = "libras-sentence";

    private const int MostSuggestions = 4;

    /// <summary>The hand that touched the screen to choose a sign goes down, and that is not another sign.</summary>
    private const long QuietAfterTouchMs = 1200;

    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.Ordinal);
    private readonly Via1ClassifierRegistry _classifierRegistry;
    private readonly Via1SessionOptions _options;
    private readonly LibrasSequenceModel? _librasSequence;
    private readonly LibrasSignReader? _librasSigns;

    /// <param name="librasSequence">
    /// When present, Libras is read as whole sentences from the continuous stream instead of one sign per pause.
    /// </param>
    /// <param name="librasSigns">When present, reads sign by sign what no sentence covers.</param>
    public Via1SessionCoordinator(
        Via1ClassifierRegistry classifierRegistry,
        Via1SessionOptions? options = null,
        LibrasSequenceModel? librasSequence = null,
        LibrasSignReader? librasSigns = null)
    {
        ArgumentNullException.ThrowIfNull(classifierRegistry);
        _classifierRegistry = classifierRegistry;
        _options = options ?? Via1SessionOptions.Default;
        _librasSequence = librasSequence;
        _librasSigns = librasSigns;
    }

    /// <summary>Libras is read as it is signed, and not one sign per pause.</summary>
    public bool ReadsLibras => _librasSequence is not null;

    public bool TryProcessFrame(
        string connectionId,
        HolisticFramePayload frame,
        string targetLanguage,
        out Via1SegmentDispatch? dispatch)
    {
        return TryProcessFrame(connectionId, frame, targetLanguage, out dispatch, out _);
    }

    public bool TryProcessFrame(
        string connectionId,
        HolisticFramePayload frame,
        string targetLanguage,
        out Via1SegmentDispatch? dispatch,
        out Via1CameraRecognitionStatus? statusChange)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(frame);

        dispatch = null;
        statusChange = null;
        if (!HolisticFrameValidator.TryValidate(frame, out _))
        {
            return false;
        }

        SessionState state = _sessions.GetOrAdd(
            connectionId,
            _ => new SessionState(_options.WristFilterOptions ?? Via1SessionOptions.DefaultWristFilterOptions));

        SignLocale sourceLocale = ParseOrDefaultLocale(frame.SourceLanguage);
        string normalizedTargetLang = RuleBasedGlossToSentenceSynthesizer.NormalizeTargetLanguage(targetLanguage);

        KineticSegmentMetadata segment;
        SignClassificationResult classification;
        GlossTokenInput[] tokensSnapshot;
        long sequenceId;
        bool isLowConfidence;

        lock (state.SyncLock)
        {
            if (!state.TrySwitchSession(frame.SessionId))
            {
                return false;
            }
            bool hasAnyHand = frame.LeftHandWorldLandmarks.Count >= 63 || frame.RightHandWorldLandmarks.Count >= 63;
            if (!hasAnyHand)
            {
                state.ConsecutiveNoHandFrames++;
                if (state.ConsecutiveNoHandFrames == 3 && !string.Equals(state.LastReportedState, "HANDS_OUT_OF_FRAME", StringComparison.Ordinal))
                {
                    state.LastReportedState = "HANDS_OUT_OF_FRAME";
                    statusChange = new Via1CameraRecognitionStatus
                    {
                        SessionId = frame.SessionId,
                        State = "HANDS_OUT_OF_FRAME",
                        Message = "Mãos fora do quadro",
                        Confidence = 0f,
                    };
                }
            }
            else
            {
                state.ConsecutiveNoHandFrames = 0;
            }

            if (_librasSequence is not null
                && !string.Equals(sourceLocale.LanguageCode, "ASL", StringComparison.OrdinalIgnoreCase))
            {
                return TryReadSentence(
                    _librasSequence, state, frame, sourceLocale, normalizedTargetLang, hasAnyHand, out dispatch, ref statusChange);
            }

            HolisticFramePayload filteredFrame = ApplyOneEuroToWrists(state, frame);
            bool wasActive = state.Spotter.IsActive;
            if (!state.Spotter.TryProcessFrame(filteredFrame, state.SequenceBuffer, out segment))
            {
                // Show progress on each gesture instead of leaving the previous
                // recognized state visible forever. Never classify a status transition.
                string? next = hasAnyHand && !wasActive && state.Spotter.IsActive
                    ? "DETECTING_SIGN"
                    : hasAnyHand && (wasActive && !state.Spotter.IsActive
                                     || state.LastReportedState == "HANDS_OUT_OF_FRAME")
                        ? "AWAITING_SIGN"
                        : null;
                if (next is not null && !string.Equals(state.LastReportedState, next, StringComparison.Ordinal))
                {
                    state.LastReportedState = next;
                    statusChange = new Via1CameraRecognitionStatus
                    {
                        SessionId = frame.SessionId,
                        State = next,
                        Message = next == "DETECTING_SIGN" ? "Detectando novo sinal" : "Aguardando sinal",
                        Confidence = 0f,
                    };
                }
                return false;
            }

            ISignClassifier classifier = _classifierRegistry.ResolveClassifier(sourceLocale);
            classification = classifier.Classify(state.SequenceBuffer);

            if (!float.IsFinite(classification.Confidence)
                || classification.Confidence < _options.MinConfidenceThreshold)
            {
                state.LastReportedState = "UNRECOGNIZED_SIGN";
                statusChange = new Via1CameraRecognitionStatus
                {
                    SessionId = frame.SessionId,
                    State = "UNRECOGNIZED_SIGN",
                    Message = "Não reconheci este sinal",
                    Confidence = float.IsFinite(classification.Confidence) ? classification.Confidence : 0f,
                };
                return false;
            }

            bool expiredWindow = state.LastSegmentEndTimestampMs > 0
                && (segment.StartTimestampMs - state.LastSegmentEndTimestampMs > _options.SentenceWindowSilenceMs
                    || segment.StartTimestampMs < state.LastSegmentEndTimestampMs);

            bool localeOrLangChanged = state.SentenceTokens.Count > 0
                && (!string.Equals(state.LastSourceLocale, sourceLocale.Code, StringComparison.Ordinal)
                    || !string.Equals(state.LastTargetLanguage, normalizedTargetLang, StringComparison.Ordinal));

            if (expiredWindow || localeOrLangChanged || state.SentenceTokens.Count >= _options.MaxTokensPerSentence)
            {
                state.SentenceTokens.Clear();
                state.WindowHasLowConfidence = false;
            }

            string provisionalTokenGloss = RuleBasedTextToGlossSynthesizer.ResolveTargetGloss(
                classification.ConceptId,
                sourceLocale);

            state.SentenceTokens.Add(new GlossTokenInput(
                ConceptId: classification.ConceptId,
                Gloss: provisionalTokenGloss,
                DirectionalVector: segment.DirectionalVerb.WireCode,
                FacialExpressionHint: segment.FacialExpressionHint));

            state.LastSegmentEndTimestampMs = segment.EndTimestampMs;
            state.LastSourceLocale = sourceLocale.Code;
            state.LastTargetLanguage = normalizedTargetLang;
            sequenceId = ++state.NextSequenceId;
            tokensSnapshot = [.. state.SentenceTokens];

            state.WindowHasLowConfidence |= classification.Confidence < _options.LowConfidenceWarningThreshold;
            isLowConfidence = state.WindowHasLowConfidence;
            bool isLowConf = isLowConfidence;
            string nextState = isLowConf ? "PARTIAL_RESULT" : "RECOGNIZED";
            if (!string.Equals(state.LastReportedState, nextState, StringComparison.Ordinal))
            {
                state.LastReportedState = nextState;
                statusChange = isLowConf
                    ? new Via1CameraRecognitionStatus
                    {
                        SessionId = frame.SessionId,
                        State = "PARTIAL_RESULT",
                        Message = "Resultado parcial",
                        Confidence = classification.Confidence,
                    }
                    : new Via1CameraRecognitionStatus
                    {
                        SessionId = frame.SessionId,
                        State = "RECOGNIZED",
                        Message = "Sinal reconhecido",
                        Confidence = classification.Confidence,
                    };
            }
        }

        string combinedProvisionalGloss = string.Join(' ', tokensSnapshot.Select(static t => t.Gloss));
        string directionalCode = segment.DirectionalVerb.WireCode;

        var provisional = new UnifiedTranslationResult
        {
            SessionId = frame.SessionId,
            TimestampMs = segment.EndTimestampMs,
            ConceptId = classification.ConceptId,
            ProvisionalGloss = combinedProvisionalGloss,
            RefinedSentence = null,
            SourceLanguage = sourceLocale.Code,
            TargetLanguage = normalizedTargetLang,
            DirectionalVector = directionalCode,
            Confidence = classification.Confidence,
            IsFinal = false,
            SequenceId = sequenceId,
            TokenCount = tokensSnapshot.Length,
            IsLowConfidence = isLowConfidence,
        };

        var nlpRequest = new GlossToSentenceRequest(
            Tokens: tokensSnapshot,
            SourceSignLocale: sourceLocale.Code,
            TargetLanguage: normalizedTargetLang);

        dispatch = new Via1SegmentDispatch(sequenceId, provisional, nlpRequest);
        return true;
    }

    /// <summary>
    /// Continuous path: the model gives back a finished sentence, so nothing is left for the NLP stage to refine.
    /// </summary>
    private bool TryReadSentence(
        LibrasSequenceModel model,
        SessionState state,
        HolisticFramePayload frame,
        SignLocale sourceLocale,
        string targetLanguage,
        bool hasAnyHand,
        out Via1SegmentDispatch? dispatch,
        ref Via1CameraRecognitionStatus? statusChange)
    {
        dispatch = null;
        bool english = IsEnglish(targetLanguage);
        Via1SignRun? run = null;
        Span<float> features = stackalloc float[SignFeatureLayout.FeaturesPerFrame];
        if (SignFeatureLayout.TryExtractFrameFeatures(frame, features) && !state.IsQuiet(features, frame.TimestampMs))
        {
            state.SentenceReader ??= model.CreateReader(signBySign: _librasSigns is not null);
            foreach (RecognizedSentence sentence in state.SentenceReader.Push(features, frame.TimestampMs))
            {
                state.ReadySentences.Enqueue(sentence);
            }

            if (_librasSigns is not null && state.SentenceReader.TakeUnread() is { } unread)
            {
                state.Signs ??= new LibrasSignConversation(_librasSigns);
                run = state.Signs.Add(_librasSigns.Read(unread, out int used), english);
                if (!unread.Ended)
                {
                    state.SentenceReader.Used(used);
                }
            }
        }

        // One result per frame. Two sentences rarely finish together, and the next frame is milliseconds away.
        if (!state.ReadySentences.TryDequeue(out RecognizedSentence? found))
        {
            if (run is not null)
            {
                statusChange = Report(state, frame.SessionId, run);
            }
            else if (hasAnyHand && state.LastReportedState is ("IDLE" or "HANDS_OUT_OF_FRAME"))
            {
                statusChange = Report(state, frame.SessionId, "DETECTING_SIGN", "Lendo os sinais", 0f);
            }

            return false;
        }

        if (found.Confidence < model.Settings.MinConfidence)
        {
            statusChange = run is not null
                ? Report(state, frame.SessionId, run)
                : Report(state, frame.SessionId, "UNRECOGNIZED_SIGN", "Não reconheci esta frase", found.Confidence);
            return false;
        }

        state.Signs?.EndRun();

        statusChange = Report(state, frame.SessionId, "RECOGNIZED", "Frase reconhecida", found.Confidence);
        long sequenceId = ++state.NextSequenceId;
        var result = new UnifiedTranslationResult
        {
            SessionId = frame.SessionId,
            TimestampMs = found.EndTimestampMs,
            ConceptId = SentenceConceptId,
            ProvisionalGloss = found.Gloss,
            RefinedSentence = english ? found.English : found.Portuguese,
            SourceLanguage = sourceLocale.Code,
            TargetLanguage = targetLanguage,
            DirectionalVector = DirectionalVerbCodes.None,
            Confidence = found.Confidence,
            IsFinal = true,
            SequenceId = sequenceId,
            TokenCount = 1,
            IsLowConfidence = false,
        };
        dispatch = new Via1SegmentDispatch(
            sequenceId,
            result,
            new GlossToSentenceRequest(
                Tokens: [new GlossTokenInput(SentenceConceptId, found.Gloss, DirectionalVerbCodes.None, null)],
                SourceSignLocale: sourceLocale.Code,
                TargetLanguage: targetLanguage));
        return true;
    }

    /// <summary>The person says which sign one of the last run was.</summary>
    public Via1SignRun? ChooseSign(string connectionId, long signId, string gloss, string targetLanguage) =>
        ChangeSigns(connectionId, signs => signs.Choose(signId, gloss, IsEnglish(targetLanguage)));

    /// <summary>It was a word the person spelled.</summary>
    public Via1SignRun? ChooseWord(string connectionId, long signId, string word, string targetLanguage) =>
        ChangeSigns(connectionId, signs => signs.ChooseWord(signId, word, IsEnglish(targetLanguage)));

    /// <summary>What the camera took for a sign was not one.</summary>
    public Via1SignRun? RemoveSign(string connectionId, long signId, string targetLanguage) =>
        ChangeSigns(connectionId, signs => signs.Remove(signId, IsEnglish(targetLanguage)));

    /// <summary>Signs whose text starts with what the person typed.</summary>
    public IReadOnlyList<Via1SignSuggestion> FindSigns(string typed, string targetLanguage) =>
        _librasSigns?.Find(typed, IsEnglish(targetLanguage)) ?? [];

    /// <summary>What was read so far was sent or erased. Only a hand that touched the screen stops what is being signed now.</summary>
    public void EndMessage(string connectionId, bool touched)
    {
        if (_sessions.TryGetValue(connectionId, out SessionState? state))
        {
            lock (state.SyncLock)
            {
                state.Signs?.EndMessage();
                if (touched)
                {
                    state.QuietUntil(state.LastFrameMs + QuietAfterTouchMs);
                }
            }
        }
    }

    /// <summary>Another person is going to sign: how the last one makes each sign does not help any more.</summary>
    public void ForgetSigns(string connectionId)
    {
        if (_sessions.TryGetValue(connectionId, out SessionState? state))
        {
            lock (state.SyncLock)
            {
                state.Signs = null;
            }
        }
    }

    private Via1SignRun? ChangeSigns(string connectionId, Func<LibrasSignConversation, Via1SignRun?> change)
    {
        if (!_sessions.TryGetValue(connectionId, out SessionState? state))
        {
            return null;
        }

        lock (state.SyncLock)
        {
            state.QuietUntil(state.LastFrameMs + QuietAfterTouchMs);
            return state.Signs is null ? null : change(state.Signs);
        }
    }

    private static bool IsEnglish(string targetLanguage) =>
        string.Equals(targetLanguage, "en-US", StringComparison.Ordinal);

    private static Via1CameraRecognitionStatus Report(SessionState state, string sessionId, Via1SignRun run)
    {
        Via1ReadSign? open = run.Signs.LastOrDefault(static sign => sign.Chosen is null);
        Via1CameraRecognitionStatus status = open is null
            ? Report(state, sessionId, "RECOGNIZED", "Sinais reconhecidos", 0f)
            : Report(state, sessionId, "UNRECOGNIZED_SIGN", "Não reconheci este sinal", 0f);
        return status with { Run = run, Suggestions = [.. (open?.Options ?? []).Take(MostSuggestions)] };
    }

    private static Via1CameraRecognitionStatus Report(
        SessionState state, string sessionId, string code, string message, float confidence)
    {
        state.LastReportedState = code;
        return new Via1CameraRecognitionStatus
        {
            SessionId = sessionId,
            State = code,
            Message = message,
            Confidence = confidence,
        };
    }

    public void RemoveConnection(string connectionId)
    {
        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            _sessions.TryRemove(connectionId, out _);
        }
    }

    private static HolisticFramePayload ApplyOneEuroToWrists(
        SessionState state,
        HolisticFramePayload frame)
    {
        if (frame.PoseWorldLandmarks.Count < 17 * 3)
        {
            return frame;
        }

        float dt = 1f / 30f;
        if (state.HasLastTimestamp && frame.TimestampMs > state.LastTimestampMs)
        {
            dt = Math.Clamp((frame.TimestampMs - state.LastTimestampMs) / 1000f, 1e-3f, 0.25f);
        }
        state.LastTimestampMs = frame.TimestampMs;
        state.HasLastTimestamp = true;

        int len = frame.PoseWorldLandmarks.Count;
        float[] filteredPose = new float[len];
        for (int i = 0; i < len; i++)
        {
            filteredPose[i] = frame.PoseWorldLandmarks[i];
        }

        FilterWristInArray(filteredPose, 15, state.LeftWristFilter, dt);
        FilterWristInArray(filteredPose, 16, state.RightWristFilter, dt);

        return frame with { PoseWorldLandmarks = filteredPose };
    }

    private static void FilterWristInArray(float[] pose, int landmarkIdx, OneEuroFilter3D filter, float dt)
    {
        int offset = landmarkIdx * 3;
        Vector3 raw = new(pose[offset], pose[offset + 1], pose[offset + 2]);
        if (!float.IsFinite(raw.X) || !float.IsFinite(raw.Y) || !float.IsFinite(raw.Z))
        {
            return;
        }

        Vector3 smoothed = filter.Filter(raw, dt);
        pose[offset] = smoothed.X;
        pose[offset + 1] = smoothed.Y;
        pose[offset + 2] = smoothed.Z;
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

    private sealed class SessionState(OneEuroFilterOptions? wristFilterOptions)
    {
        public readonly OneEuroFilter3D LeftWristFilter = new(wristFilterOptions);
        public readonly OneEuroFilter3D RightWristFilter = new(wristFilterOptions);
        public KineticActionSpotter Spotter = new();
        public readonly float[] SequenceBuffer = new float[SignFeatureLayout.TotalFeatureCount];
        public readonly List<GlossTokenInput> SentenceTokens = new(Via1SessionOptions.DefaultMaxTokensPerSentence);
        public readonly object SyncLock = new();
        public readonly Queue<RecognizedSentence> ReadySentences = new();
        public LibrasSentenceReader? SentenceReader;
        public LibrasSignConversation? Signs; // outlives each message: it knows how this person signs
        public long LastFrameMs;
        private long? _quietUntilMs;

        public bool HasLastTimestamp;
        public long LastTimestampMs;
        public long LastSegmentEndTimestampMs;
        public string LastSourceLocale = SignLocale.LibrasBr;
        public string LastTargetLanguage = "pt-BR";
        public long NextSequenceId;
        public int ConsecutiveNoHandFrames;
        public string LastReportedState = "IDLE";
        public bool WindowHasLowConfidence;
        private string? _activeSessionId;
        private readonly Queue<string> _retiredSessions = new();

        /// <summary>Drops what was being signed and waits for the hands to go down, at most until this time.</summary>
        public void QuietUntil(long timestampMs)
        {
            SentenceReader?.Drop();
            ReadySentences.Clear();
            _quietUntilMs = timestampMs;
        }

        public bool IsQuiet(ReadOnlySpan<float> features, long timestampMs)
        {
            LastFrameMs = timestampMs;
            (bool left, bool right) = SignFeatureLayout.RaisedHands(features);
            if (_quietUntilMs is long until && (!(left || right) || timestampMs >= until))
            {
                _quietUntilMs = null;
            }

            return _quietUntilMs is not null;
        }

        // Keep the per-connection sequence number monotonic for the refinement
        // worker while resetting interpreter state at an explicit new turn.
        public bool TrySwitchSession(string sessionId)
        {
            if (string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal))
            {
                return true;
            }
            if (_retiredSessions.Contains(sessionId))
            {
                return false;
            }
            if (_activeSessionId is not null)
            {
                _retiredSessions.Enqueue(_activeSessionId);
                if (_retiredSessions.Count > 16)
                {
                    _retiredSessions.Dequeue();
                }
            }
            _activeSessionId = sessionId;
            LeftWristFilter.Reset();
            RightWristFilter.Reset();
            Spotter = new KineticActionSpotter();
            Array.Clear(SequenceBuffer);
            SentenceTokens.Clear();
            SentenceReader = null;
            Signs?.EndMessage();
            _quietUntilMs = null;
            ReadySentences.Clear();
            WindowHasLowConfidence = false;
            HasLastTimestamp = false;
            LastTimestampMs = 0;
            LastSegmentEndTimestampMs = 0;
            LastSourceLocale = SignLocale.LibrasBr;
            LastTargetLanguage = "pt-BR";
            ConsecutiveNoHandFrames = 0;
            LastReportedState = "IDLE";
            return true;
        }
    }
}

