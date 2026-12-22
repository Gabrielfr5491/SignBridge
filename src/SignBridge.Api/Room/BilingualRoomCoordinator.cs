using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using SignBridge.Api.Clips;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.ML;

namespace SignBridge.Api.Room;

public sealed record RoomPeerCommandDispatch(
    string TargetConnectionId,
    TargetAvatarCommandDto Command);

public sealed record RoomFrameDispatch(
    LiveBlendshapesRelayDto LiveBlendshapes,
    IReadOnlyList<RoomPeerCommandDispatch> AvatarCommands,
    RoomTriageAlertDto? TriageAlert);

/// <summary>
/// Coordinates bounded-capacity (2-peer default) LIBRAS ↔ ASL bilingual rooms: per-participant 30 FPS filtering (<see cref="OneEuroFilter3D"/>),
/// gesture spotting (<see cref="KineticActionSpotter"/>), zero-allocation ONNX inference (<see cref="Via1ClassifierRegistry"/>),
/// zero-LLM semantic pivot translation (<see cref="CrossSignTranslationService"/>), live 52 blendshape relay, and medical triage support.
/// People signing Libras are read by the continuous <see cref="LibrasSequenceModel"/> when it is available: whole sentences,
/// delivered to the other person as text.
/// </summary>
public sealed class BilingualRoomCoordinator
{
    public const string MaxParticipantsEnvVar = "SIGNBRIDGE_ROOM_MAX_PARTICIPANTS";
    public const int DefaultMaxParticipantsPerRoom = 2;
    private const int BlendshapeCount = 52;

    private readonly ConcurrentDictionary<string, RoomState> _rooms = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ParticipantSession> _participantsByConnection = new(StringComparer.Ordinal);
    private readonly Via1ClassifierRegistry _classifierRegistry;
    private readonly CrossSignTranslationService _crossSignTranslator;
    private readonly LibrasSequenceModel? _librasSequence;
    private readonly int _maxParticipantsPerRoom;
    private readonly float _minConfidenceThreshold;

    public BilingualRoomCoordinator(
        Via1ClassifierRegistry classifierRegistry,
        CrossSignTranslationService crossSignTranslator,
        Via1SessionOptions? sessionOptions = null,
        int? maxParticipantsPerRoom = null,
        LibrasSequenceModel? librasSequence = null)
    {
        _classifierRegistry = classifierRegistry;
        _crossSignTranslator = crossSignTranslator;
        _librasSequence = librasSequence;
        _maxParticipantsPerRoom = maxParticipantsPerRoom ?? ResolveMaxParticipantsFromEnv();
        _minConfidenceThreshold = (sessionOptions ?? Via1SessionOptions.Default).MinConfidenceThreshold;
    }

    public int MaxParticipantsPerRoom => _maxParticipantsPerRoom;

    public RoomJoinedDto JoinRoom(string roomId, string connectionId, string displayName, string locale)
    {
        string safeRoomId = NormalizeRoomId(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        SignLocale parsedLocale = ParseOrDefaultLocale(locale);
        string safeName = string.IsNullOrWhiteSpace(displayName) ? "Participante" : displayName.Trim();

        RoomState room = _rooms.GetOrAdd(safeRoomId, static _ => new RoomState());
        lock (room.CapacityLock)
        {
            if (!room.Participants.ContainsKey(connectionId)
                && room.Participants.Count >= _maxParticipantsPerRoom)
            {
                throw new InvalidOperationException(
                    $"Room '{safeRoomId}' reached maximum capacity ({_maxParticipantsPerRoom} participants).");
            }

            var session = new ParticipantSession(safeRoomId, connectionId, safeName, parsedLocale);
            room.Participants[connectionId] = session;
            _participantsByConnection[connectionId] = session;
        }

        return new RoomJoinedDto
        {
            RoomId = safeRoomId,
            SelfConnectionId = connectionId,
            Participants = SnapshotParticipants(room),
        };
    }

    public IReadOnlyList<RoomParticipantDto> UpdateLocale(string roomId, string connectionId, string newLocale)
    {
        string safeRoomId = NormalizeRoomId(roomId);
        SignLocale parsed = ParseOrDefaultLocale(newLocale);

        if (_participantsByConnection.TryGetValue(connectionId, out ParticipantSession? session)
            && string.Equals(session.RoomId, safeRoomId, StringComparison.Ordinal))
        {
            session.Locale = parsed;
        }

        return _rooms.TryGetValue(safeRoomId, out RoomState? room)
            ? SnapshotParticipants(room)
            : [];
    }

    public IReadOnlyList<RoomParticipantDto> GetParticipants(string roomId)
    {
        string safeRoomId = NormalizeRoomId(roomId);
        return _rooms.TryGetValue(safeRoomId, out RoomState? room)
            ? SnapshotParticipants(room)
            : [];
    }

    public string GetParticipantDisplayName(string roomId, string connectionId)
    {
        string safeRoomId = NormalizeRoomId(roomId);
        if (_rooms.TryGetValue(safeRoomId, out RoomState? room)
            && room.Participants.TryGetValue(connectionId, out ParticipantSession? participant))
        {
            return participant.DisplayName;
        }

        return "Participante";
    }

    public (string? RoomId, IReadOnlyList<RoomParticipantDto> Remaining) RemoveConnection(string connectionId)
    {
        if (!_participantsByConnection.TryRemove(connectionId, out ParticipantSession? removed))
        {
            return (null, []);
        }

        if (_rooms.TryGetValue(removed.RoomId, out RoomState? room))
        {
            room.Participants.TryRemove(connectionId, out _);
            RoomParticipantDto[] remaining = SnapshotParticipants(room);
            if (remaining.Length == 0)
            {
                _rooms.TryRemove(removed.RoomId, out _);
            }

            return (removed.RoomId, remaining);
        }

        return (removed.RoomId, []);
    }

    public static float[] SanitizeBlendshapes(IReadOnlyList<float>? rawBlendshapes)
    {
        float[] clean = new float[BlendshapeCount];
        if (rawBlendshapes is null || rawBlendshapes.Count == 0)
        {
            return clean;
        }

        int count = Math.Min(BlendshapeCount, rawBlendshapes.Count);
        for (int i = 0; i < count; i++)
        {
            float v = rawBlendshapes[i];
            clean[i] = float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
        }

        return clean;
    }

    public async Task<IReadOnlyList<RoomPeerCommandDispatch>> TranslateDirectConceptAsync(
        string senderConnectionId,
        DirectConceptSignRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string safeRoomId = NormalizeRoomId(request.RoomId);

        if (!_rooms.TryGetValue(safeRoomId, out RoomState? room))
        {
            return [];
        }

        ParticipantSession[] peers = room.Participants.Values
            .Where(p => !string.Equals(p.ConnectionId, senderConnectionId, StringComparison.Ordinal))
            .ToArray();

        if (peers.Length == 0)
        {
            return [];
        }

        SignLocale sourceLocale = ParseOrDefaultLocale(request.SourceLocale);
        float[] blendshapes = SanitizeBlendshapes(request.FaceBlendshapes);
        long timestampMs = request.TimestampMs > 0
            ? request.TimestampMs
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        return await TranslateForPeersAsync(
            safeRoomId,
            senderConnectionId,
            timestampMs,
            sourceLocale,
            request.ConceptId,
            request.SourceGloss,
            request.DirectionalVector ?? DirectionalVerbCodes.None,
            request.IsProperNoun,
            request.ProperNounText,
            blendshapes,
            peers,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<RoomFrameDispatch?> ProcessHolisticFrameAsync(
        string roomId,
        string senderConnectionId,
        HolisticFramePayload frame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!HolisticFrameValidator.TryValidate(frame, out _))
        {
            return null;
        }

        string safeRoomId = NormalizeRoomId(roomId);

        if (!_rooms.TryGetValue(safeRoomId, out RoomState? room))
        {
            return null;
        }

        if (!room.Participants.TryGetValue(senderConnectionId, out ParticipantSession? sender))
        {
            lock (room.CapacityLock)
            {
                if (!room.Participants.TryGetValue(senderConnectionId, out sender))
                {
                    if (room.Participants.Count >= _maxParticipantsPerRoom)
                    {
                        return null;
                    }

                    sender = new ParticipantSession(
                        safeRoomId,
                        senderConnectionId,
                        "Participante",
                        ParseOrDefaultLocale(frame.SourceLanguage));
                    room.Participants[senderConnectionId] = sender;
                    _participantsByConnection[senderConnectionId] = sender;
                }
            }
        }

        float[] blendshapes = SanitizeBlendshapes(frame.FaceBlendshapes);
        var liveRelay = new LiveBlendshapesRelayDto
        {
            RoomId = safeRoomId,
            SenderId = senderConnectionId,
            TimestampMs = frame.TimestampMs,
            FaceBlendshapes = blendshapes,
        };

        bool completedSegment = false;
        KineticSegmentMetadata segment = default;
        SignClassificationResult classification = default;
        RoomTriageAlertDto? triageAlert = null;
        SignLocale sourceLocale = ParseOrDefaultLocale(
            string.IsNullOrWhiteSpace(frame.SourceLanguage) ? sender.Locale.Code : frame.SourceLanguage);

        LibrasSequenceModel? sentenceModel = sourceLocale.LanguageCode == SignLocale.Libras ? _librasSequence : null;
        IReadOnlyList<RecognizedSentence> sentences = [];

        lock (sender.SyncLock)
        {
            HolisticFramePayload filteredFrame = ApplyOneEuroToWrists(sender, frame);
            triageAlert = EvaluateFrameTriage(safeRoomId, senderConnectionId, filteredFrame, blendshapes, sender.TriageDetector);

            if (sentenceModel is not null)
            {
                sentences = ReadSentences(sentenceModel, sender, frame);
            }
            else if (sender.Spotter.TryProcessFrame(filteredFrame, sender.SequenceBuffer, out segment))
            {
                ISignClassifier classifier = _classifierRegistry.ResolveClassifier(sourceLocale);
                classification = classifier.Classify(sender.SequenceBuffer);
                completedSegment = float.IsFinite(classification.Confidence)
                    && classification.Confidence >= _minConfidenceThreshold;
            }
        }

        if (!completedSegment && sentences.Count == 0)
        {
            return new RoomFrameDispatch(liveRelay, [], triageAlert);
        }

        ParticipantSession[] peers = room.Participants.Values
            .Where(p => !string.Equals(p.ConnectionId, senderConnectionId, StringComparison.Ordinal))
            .ToArray();

        if (sentenceModel is not null)
        {
            return new RoomFrameDispatch(
                liveRelay,
                [.. sentences.SelectMany(s => peers.Select(p => new RoomPeerCommandDispatch(
                    p.ConnectionId, SentenceCommand(s, sender, p.Locale, blendshapes))))],
                triageAlert);
        }

        IReadOnlyList<RoomPeerCommandDispatch> peerCommands = peers.Length > 0
            ? await TranslateForPeersAsync(
                safeRoomId,
                senderConnectionId,
                segment.EndTimestampMs,
                sourceLocale,
                classification.ConceptId,
                sourceGloss: null,
                segment.DirectionalVerb.WireCode,
                isProperNoun: false,
                properNounText: null,
                blendshapes,
                peers,
                cancellationToken).ConfigureAwait(false)
            : [];

        return new RoomFrameDispatch(liveRelay, peerCommands, triageAlert);
    }

    /// <summary>Finished sentences the model is sure of. The reader needs the camera's own coordinates, not smoothed ones.</summary>
    private static IReadOnlyList<RecognizedSentence> ReadSentences(
        LibrasSequenceModel model, ParticipantSession sender, HolisticFramePayload frame)
    {
        Span<float> features = stackalloc float[SignFeatureLayout.FeaturesPerFrame];
        if (!SignFeatureLayout.TryExtractFrameFeatures(frame, features))
        {
            return [];
        }

        sender.SentenceReader ??= model.CreateReader();
        return [.. sender.SentenceReader.Push(features, frame.TimestampMs)
            .Where(s => s.Confidence >= model.Settings.MinConfidence)];
    }

    /// <summary>A sentence goes to the other person as text: it has no single concept or clip for the avatar.</summary>
    private static TargetAvatarCommandDto SentenceCommand(
        RecognizedSentence sentence, ParticipantSession sender, SignLocale target, float[] blendshapes) => new()
        {
            CommandId = $"{sender.ConnectionId}:{sentence.EndTimestampMs}",
            TimestampMs = sentence.EndTimestampMs,
            TargetLanguage = target.Code,
            ConceptId = Via1SessionCoordinator.SentenceConceptId,
            FaceBlendshapes = blendshapes,
            SubtitleText = target.LanguageCode == SignLocale.Libras ? sentence.Portuguese : sentence.English,
            SenderName = sender.DisplayName,
            OriginLabel = "Tradução automática",
        };

    private async Task<IReadOnlyList<RoomPeerCommandDispatch>> TranslateForPeersAsync(
        string roomId,
        string senderId,
        long timestampMs,
        SignLocale sourceLocale,
        string? conceptId,
        string? sourceGloss,
        string directionalVector,
        bool isProperNoun,
        string? properNounText,
        float[] blendshapes,
        ParticipantSession[] peers,
        CancellationToken cancellationToken)
    {
        Dictionary<string, TargetAvatarCommandDto> byTargetLocale = new(StringComparer.Ordinal);
        List<RoomPeerCommandDispatch> dispatches = new(peers.Length);

        foreach (ParticipantSession peer in peers)
        {
            string targetLocaleCode = peer.Locale.Code;
            if (!byTargetLocale.TryGetValue(targetLocaleCode, out TargetAvatarCommandDto? command))
            {
                CrossSignTranslationResult translated = await _crossSignTranslator.TranslateAsync(
                    new CrossSignTranslationRequest
                    {
                        RoomId = roomId,
                        SenderId = senderId,
                        TimestampMs = timestampMs,
                        SourceLocale = sourceLocale.Code,
                        TargetLocale = targetLocaleCode,
                        ConceptId = conceptId,
                        SourceGloss = sourceGloss,
                        DirectionalVector = directionalVector,
                        IsProperNoun = isProperNoun,
                        ProperNounText = properNounText,
                        FaceBlendshapes = blendshapes,
                    },
                    cancellationToken).ConfigureAwait(false);

                string? clipUrl = translated.AvatarCommand.AnimationClipUrl;
                if (string.IsNullOrWhiteSpace(clipUrl) && !translated.IsFingerspelled)
                {
                    clipUrl = ConceptClipUrl.For(translated.ConceptId, peer.Locale, directionalVector);
                }
                else if (!string.IsNullOrWhiteSpace(clipUrl) && !clipUrl.Contains("locale=", StringComparison.OrdinalIgnoreCase))
                {
                    string sep = clipUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
                    clipUrl = $"{clipUrl}{sep}locale={Uri.EscapeDataString(targetLocaleCode)}";
                }

                string senderDisplayName = GetParticipantDisplayName(roomId, senderId);
                string originLabel = string.Equals(sourceLocale.LanguageCode, peer.Locale.LanguageCode, StringComparison.Ordinal)
                    ? "Original"
                    : "Tradução automática";

                command = translated.AvatarCommand with
                {
                    AnimationClipUrl = clipUrl,
                    FaceBlendshapes = blendshapes,
                    SenderName = senderDisplayName,
                    OriginLabel = originLabel,
                };
                byTargetLocale[targetLocaleCode] = command;
            }

            dispatches.Add(new RoomPeerCommandDispatch(peer.ConnectionId, command));
        }

        return dispatches;
    }

    private static HolisticFramePayload ApplyOneEuroToWrists(
        ParticipantSession session,
        HolisticFramePayload frame)
    {
        if (frame.PoseWorldLandmarks.Count < 17 * 3)
        {
            return frame;
        }

        float dt = 1f / 30f;
        if (session.HasLastTimestamp && frame.TimestampMs > session.LastTimestampMs)
        {
            dt = Math.Clamp((frame.TimestampMs - session.LastTimestampMs) / 1000f, 1e-3f, 0.25f);
        }
        session.LastTimestampMs = frame.TimestampMs;
        session.HasLastTimestamp = true;

        int len = frame.PoseWorldLandmarks.Count;
        float[] filteredPose = new float[len];
        for (int i = 0; i < len; i++)
        {
            filteredPose[i] = frame.PoseWorldLandmarks[i];
        }

        FilterWristInArray(filteredPose, 15, session.LeftWristFilter, dt);
        FilterWristInArray(filteredPose, 16, session.RightWristFilter, dt);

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

    private static RoomTriageAlertDto? EvaluateFrameTriage(
        string roomId,
        string senderId,
        HolisticFramePayload frame,
        float[] blendshapes,
        AnatomicalCollisionDetector detector)
    {
        if (frame.PoseWorldLandmarks.Count < 17 * 3)
        {
            return null;
        }

        Vector3 leftShoulder = ReadMpGltf(frame.PoseWorldLandmarks, AnatomicalNormalizer.LeftShoulderPoseIndex);
        Vector3 rightShoulder = ReadMpGltf(frame.PoseWorldLandmarks, AnatomicalNormalizer.RightShoulderPoseIndex);
        float span = Vector3.Distance(leftShoulder, rightShoulder);
        if (!float.IsFinite(span) || span < AnatomicalNormalizer.MinimumShoulderSpanMeters)
        {
            return null;
        }

        int wristIdx = frame.RightHandWorldLandmarks.Count >= 63 ? 16 : 15;
        Vector3 wrist = ReadMpGltf(frame.PoseWorldLandmarks, wristIdx);
        Vector3 normalizedHand = AnatomicalNormalizer.NormalizePoint(wrist, leftShoulder, rightShoulder);

        FacialPainBlendshapes pain = MedicalTriageService.ExtractPainBlendshapes(blendshapes);
        MedicalTriageEvaluation eval = detector.EvaluateTriageSupport(normalizedHand, pain);
        if (!eval.ShouldAlert)
        {
            return null;
        }

        return new RoomTriageAlertDto
        {
            RoomId = roomId,
            SenderId = senderId,
            TimestampMs = frame.TimestampMs,
            Region = eval.Collision.Region.ToString(),
            PainScore = eval.PainScore,
            ShouldAlert = true,
            RequiresHumanConfirmation = eval.RequiresHumanConfirmation,
            Disclaimer = eval.Disclaimer,
            SuggestedPrompt = eval.SuggestedPrompt,
        };
    }

    private static Vector3 ReadMpGltf(IReadOnlyList<float> coords, int landmarkIndex)
    {
        int offset = landmarkIndex * 3;
        return CoordinateAxisConverter.MediaPipeToGltf(
            new Vector3(coords[offset], coords[offset + 1], coords[offset + 2]));
    }

    private static RoomParticipantDto[] SnapshotParticipants(RoomState room)
    {
        return room.Participants.Values
            .OrderBy(static p => p.JoinedOrder)
            .Select(static p => new RoomParticipantDto
            {
                ConnectionId = p.ConnectionId,
                DisplayName = p.DisplayName,
                Locale = p.Locale.Code,
            })
            .ToArray();
    }

    private static string NormalizeRoomId(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return roomId.Trim();
    }

    private static SignLocale ParseOrDefaultLocale(string? rawLocale)
    {
        if (string.IsNullOrWhiteSpace(rawLocale))
        {
            return SignLocale.Parse(SignLocale.LibrasBr);
        }

        try
        {
            return SignLocale.Parse(rawLocale.Trim());
        }
        catch (ArgumentException)
        {
            return SignLocale.Parse(SignLocale.LibrasBr);
        }
    }

    private static int ResolveMaxParticipantsFromEnv()
    {
        string? raw = Environment.GetEnvironmentVariable(MaxParticipantsEnvVar);
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 2)
        {
            return Math.Min(parsed, 16);
        }

        return DefaultMaxParticipantsPerRoom;
    }

    private sealed class RoomState
    {
        public readonly object CapacityLock = new();
        public readonly ConcurrentDictionary<string, ParticipantSession> Participants = new(StringComparer.Ordinal);
    }

    private sealed class ParticipantSession
    {
        private static long _globalOrder;

        public ParticipantSession(string roomId, string connectionId, string displayName, SignLocale locale)
        {
            RoomId = roomId;
            ConnectionId = connectionId;
            DisplayName = displayName;
            Locale = locale;
            JoinedOrder = Interlocked.Increment(ref _globalOrder);
        }

        public string RoomId { get; }
        public string ConnectionId { get; }
        public string DisplayName { get; }
        public long JoinedOrder { get; }
        public SignLocale Locale { get; set; }

        public readonly OneEuroFilter3D LeftWristFilter = new();
        public readonly OneEuroFilter3D RightWristFilter = new();
        public readonly KineticActionSpotter Spotter = new();
        public readonly AnatomicalCollisionDetector TriageDetector = new();
        public readonly float[] SequenceBuffer = new float[SignFeatureLayout.TotalFeatureCount];
        public readonly object SyncLock = new();
        public LibrasSentenceReader? SentenceReader;
        public bool HasLastTimestamp;
        public long LastTimestampMs;
    }
}
