using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Numerics;
using System.Text.Json;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Export;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Api.Training;

/// <summary>
/// Dual-purpose training capture store and strict glTF clip generator adhering to LGPD privacy rules:
/// accepts landmarks only, mandates explicit participant consent, and supports complete per-participant deletion.
/// </summary>
public sealed class TrainingStudioService
{
    public const string StorageDirEnvVar = "SIGNBRIDGE_TRAINING_DATA_DIR";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private static readonly string[] SupportedLocalesList =
    [
        SignLocale.LibrasBr,
        SignLocale.LibrasBa,
        SignLocale.LibrasSp,
        SignLocale.AslUs,
    ];

    private static readonly FrozenSet<string> ForbiddenMediaFields = new[]
    {
        "video",
        "rawvideo",
        "videobase64",
        "videourl",
        "videofilepath",
        "image",
        "imagebase64",
        "audio",
        "audiobase64",
        "framedataurl",
        "rawmedia",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly string _samplesRoot;
    private readonly string _clipsRoot;
    private readonly ConcurrentDictionary<string, StoredSampleRecord> _samples = new(StringComparer.Ordinal);

    public TrainingStudioService(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        string? configuredRoot = Environment.GetEnvironmentVariable(StorageDirEnvVar);
        string baseRoot = string.IsNullOrWhiteSpace(configuredRoot)
            ? Path.Combine(environment.ContentRootPath, "training-data")
            : configuredRoot.Trim();

        _samplesRoot = Path.Combine(baseRoot, "samples");
        _clipsRoot = Path.Combine(baseRoot, "clips");
    }

    public static TrainingCatalogResponse GetCatalog()
    {
        List<TrainingConceptOptionDto> options = new(MvpSemanticSeedCatalog.Concepts.Count);
        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            string librasGloss = MvpSemanticSeedCatalog.SignVariants
                .FirstOrDefault(v => string.Equals(v.ConceptId, concept.ConceptId, StringComparison.Ordinal)
                    && string.Equals(v.LanguageCode, "LIBRAS", StringComparison.Ordinal)
                    && string.Equals(v.RegionCode, "BR", StringComparison.Ordinal))?.Gloss
                ?? concept.ConceptId;

            string aslGloss = MvpSemanticSeedCatalog.SignVariants
                .FirstOrDefault(v => string.Equals(v.ConceptId, concept.ConceptId, StringComparison.Ordinal)
                    && string.Equals(v.LanguageCode, "ASL", StringComparison.Ordinal)
                    && string.Equals(v.RegionCode, "US", StringComparison.Ordinal))?.Gloss
                ?? concept.ConceptId;

            options.Add(new TrainingConceptOptionDto(concept.ConceptId, concept.Category, librasGloss, aslGloss));
        }

        return new TrainingCatalogResponse(options, SupportedLocalesList);
    }

    public async Task<TrainingSampleResponse> SaveDualPurposeSampleAsync(
        TrainingSampleUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidatePrivacyAndMediaConstraints(request);
        string safeParticipantId = SanitizeParticipantId(request.ParticipantId);
        SignLocale locale = SignLocale.Parse(request.Locale);
        string conceptId = ValidateConceptId(request.ConceptId);

        if (request.Frames is null || request.Frames.Count < 2)
        {
            throw new ArgumentException("At least 2 holistic landmark frames are required.", nameof(request));
        }

        IReadOnlyList<BoneKeyframe> keyframes = ExtractKeyframesFromLandmarks(request.Frames);
        string sampleId = $"trn_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..32];

        GeneratedGlbClip clip = AvatarAnimationBuilder.BuildGlb(new SignAnimationClipRequest(
            ClipName: $"{conceptId}_{locale.Code}_{sampleId}",
            Keyframes: keyframes,
            TargetFps: 30,
            ApplyAnatomicalClamping: true,
            ApplyOneEuroSmoothing: true,
            ClipId: sampleId));

        GlbValidationResult glbCheck = AvatarAnimationBuilder.ValidateGlb(clip.GlbBytes);
        if (!glbCheck.IsValid)
        {
            throw new InvalidOperationException(
                $"Generated clip failed strict glTF 2.0 validation: {string.Join("; ", glbCheck.Errors)}");
        }

        string participantSampleDir = Path.Combine(_samplesRoot, safeParticipantId);
        string participantClipDir = Path.Combine(_clipsRoot, safeParticipantId);
        Directory.CreateDirectory(participantSampleDir);
        Directory.CreateDirectory(participantClipDir);

        string datasetFilePath = Path.Combine(participantSampleDir, $"{sampleId}.json");
        string clipFilePath = Path.Combine(participantClipDir, $"{sampleId}.glb");
        DateTimeOffset recordedAtUtc = DateTimeOffset.UtcNow;

        var persistedDatasetRecord = new
        {
            sampleId,
            signerId = safeParticipantId,
            participantId = safeParticipantId,
            conceptId,
            locale = locale.Code,
            language = locale.LanguageCode,
            consentAccepted = true,
            consentVersion = request.ConsentVersion.Trim(),
            landmarksOnly = true,
            recordedAtUtc,
            frames = request.Frames,
        };

        await File.WriteAllBytesAsync(clipFilePath, clip.GlbBytes.ToArray(), cancellationToken).ConfigureAwait(false);
        string serializedJson = JsonSerializer.Serialize(persistedDatasetRecord, JsonOptions);
        await File.WriteAllTextAsync(datasetFilePath, serializedJson, cancellationToken).ConfigureAwait(false);

        string clipUrl = $"/api/training/clips/{sampleId}.glb";
        var summary = new TrainingSampleSummaryDto(
            SampleId: sampleId,
            ParticipantId: safeParticipantId,
            ConceptId: conceptId,
            Locale: locale.Code,
            FrameCount: request.Frames.Count,
            DurationSeconds: clip.DurationSeconds,
            ClipUrl: clipUrl,
            RecordedAtUtc: recordedAtUtc);

        _samples[sampleId] = new StoredSampleRecord(summary, datasetFilePath, clipFilePath);

        return new TrainingSampleResponse(
            SampleId: sampleId,
            ParticipantId: safeParticipantId,
            ConceptId: conceptId,
            Locale: locale.Code,
            FrameCount: request.Frames.Count,
            DurationSeconds: clip.DurationSeconds,
            GlbValid: true,
            LandmarksOnly: true,
            ClipUrl: clipUrl,
            DatasetFilePath: datasetFilePath,
            RecordedAtUtc: recordedAtUtc);
    }

    public IReadOnlyList<TrainingSampleSummaryDto> ListSamples(string? participantId = null)
    {
        IEnumerable<StoredSampleRecord> query = _samples.Values;
        if (!string.IsNullOrWhiteSpace(participantId))
        {
            string safeId = SanitizeParticipantId(participantId);
            query = query.Where(r => string.Equals(r.Summary.ParticipantId, safeId, StringComparison.Ordinal));
        }

        return query
            .Where(static r => File.Exists(r.ClipFilePath))
            .Select(static r => r.Summary)
            .OrderByDescending(static s => s.RecordedAtUtc)
            .ToArray();
    }

    public bool TryGetClipBytes(string rawSampleId, out byte[]? glbBytes)
    {
        glbBytes = null;
        if (string.IsNullOrWhiteSpace(rawSampleId))
        {
            return false;
        }

        string sampleId = rawSampleId.Trim();
        if (sampleId.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
        {
            sampleId = sampleId[..^4];
        }

        if (!_samples.TryGetValue(sampleId, out StoredSampleRecord? record) || !File.Exists(record.ClipFilePath))
        {
            return false;
        }

        byte[] bytes = File.ReadAllBytes(record.ClipFilePath);
        if (!AvatarAnimationBuilder.ValidateGlb(bytes).IsValid)
        {
            return false;
        }

        glbBytes = bytes;
        return true;
    }

    public DeleteParticipantDataResponse DeleteParticipantData(string participantId)
    {
        string safeParticipantId = SanitizeParticipantId(participantId);
        int deletedSamples = 0;
        int deletedClips = 0;

        foreach ((string sampleId, StoredSampleRecord record) in _samples.ToArray())
        {
            if (!string.Equals(record.Summary.ParticipantId, safeParticipantId, StringComparison.Ordinal))
            {
                continue;
            }

            _samples.TryRemove(sampleId, out _);

            if (File.Exists(record.DatasetFilePath))
            {
                File.Delete(record.DatasetFilePath);
                deletedSamples++;
            }

            if (File.Exists(record.ClipFilePath))
            {
                File.Delete(record.ClipFilePath);
                deletedClips++;
            }
        }

        string sampleDir = Path.Combine(_samplesRoot, safeParticipantId);
        if (Directory.Exists(sampleDir))
        {
            deletedSamples += Directory.GetFiles(sampleDir, "*.json", SearchOption.AllDirectories).Length;
            Directory.Delete(sampleDir, recursive: true);
        }

        string clipDir = Path.Combine(_clipsRoot, safeParticipantId);
        if (Directory.Exists(clipDir))
        {
            deletedClips += Directory.GetFiles(clipDir, "*.glb", SearchOption.AllDirectories).Length;
            Directory.Delete(clipDir, recursive: true);
        }

        return new DeleteParticipantDataResponse(safeParticipantId, deletedSamples, deletedClips);
    }

    private static void ValidatePrivacyAndMediaConstraints(TrainingSampleUploadRequest request)
    {
        if (!request.ConsentAccepted || string.IsNullOrWhiteSpace(request.ConsentVersion))
        {
            throw new ArgumentException(
                "LGPD compliance requires explicit informed consent (consentAccepted=true and consentVersion).",
                nameof(request));
        }

        if (request.AdditionalProperties is not null)
        {
            foreach (string key in request.AdditionalProperties.Keys)
            {
                if (ForbiddenMediaFields.Contains(key))
                {
                    throw new ArgumentException(
                        $"LGPD landmarks-only violation: forbidden raw media field '{key}' cannot be transmitted or stored.",
                        nameof(request));
                }
            }
        }
    }

    private static string ValidateConceptId(string rawConceptId)
    {
        if (string.IsNullOrWhiteSpace(rawConceptId))
        {
            throw new ArgumentException("Field 'conceptId' must be specified.", nameof(rawConceptId));
        }

        string normalized = rawConceptId.Trim().ToUpperInvariant();
        if (!TutorReferencePoseCatalog.TryGetConcept(normalized, out _))
        {
            throw new ArgumentException($"Unknown MVP conceptId '{rawConceptId}'.", nameof(rawConceptId));
        }

        return normalized;
    }

    private static string SanitizeParticipantId(string rawParticipantId)
    {
        if (string.IsNullOrWhiteSpace(rawParticipantId))
        {
            throw new ArgumentException("ParticipantId must be non-empty.", nameof(rawParticipantId));
        }

        string trimmed = rawParticipantId.Trim();
        if (trimmed.Length > 64)
        {
            throw new ArgumentException("ParticipantId must not exceed 64 characters.", nameof(rawParticipantId));
        }

        foreach (char ch in trimmed)
        {
            bool valid = char.IsAsciiLetterOrDigit(ch) || ch == '-' || ch == '_';
            if (!valid)
            {
                throw new ArgumentException(
                    "ParticipantId must contain only ASCII letters, digits, '-' or '_'.",
                    nameof(rawParticipantId));
            }
        }

        return trimmed;
    }

    private static List<BoneKeyframe> ExtractKeyframesFromLandmarks(IReadOnlyList<TrainingFrameInputDto> frames)
    {
        List<BoneKeyframe> keyframes = new(frames.Count);
        long firstTimestamp = frames[0].TimestampMs;
        float previousTime = -1f;

        for (int i = 0; i < frames.Count; i++)
        {
            TrainingFrameInputDto frame = frames[i];
            Vector3[] poseGltf = frame.PoseWorldLandmarks is { Count: >= 17 * 3 }
                ? TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(frame.PoseWorldLandmarks)
                : [];

            Vector3[] leftGltf = frame.LeftHandWorldLandmarks is { Count: >= 21 * 3 }
                ? TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(frame.LeftHandWorldLandmarks)
                : [];

            Vector3[] rightGltf = frame.RightHandWorldLandmarks is { Count: >= 21 * 3 }
                ? TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(frame.RightHandWorldLandmarks)
                : [];

            if (poseGltf.Length == 0 && leftGltf.Length == 0 && rightGltf.Length == 0)
            {
                throw new ArgumentException($"Frame {i} does not contain valid pose or hand landmarks.", nameof(frames));
            }

            IReadOnlyDictionary<string, Quaternion> boneRotations = BoneKinematicsCalculator.ComputeFromLandmarks(
                poseGltf,
                leftGltf,
                rightGltf,
                applyAnatomicalClamping: true);

            float rawTimeSec = MathF.Max(0f, (frame.TimestampMs - firstTimestamp) / 1000f);
            float timeSec = i == 0
                ? 0f
                : MathF.Max(rawTimeSec, previousTime + (1f / 30f));
            previousTime = timeSec;

            keyframes.Add(new BoneKeyframe(timeSec, boneRotations));
        }

        return keyframes;
    }

    private sealed record StoredSampleRecord(
        TrainingSampleSummaryDto Summary,
        string DatasetFilePath,
        string ClipFilePath);
}
