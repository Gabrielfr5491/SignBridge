using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignBridge.Api.Training;

/// <summary>
/// Landmarks-only frame payload recorded by the <c>/training</c> studio (no video or audio pixels allowed per LGPD).
/// </summary>
public sealed record TrainingFrameInputDto(
    long TimestampMs,
    IReadOnlyList<float> PoseWorldLandmarks,
    IReadOnlyList<float>? LeftHandWorldLandmarks = null,
    IReadOnlyList<float>? RightHandWorldLandmarks = null,
    IReadOnlyList<float>? FaceBlendshapes = null);

/// <summary>
/// Dual-purpose upload request persisting an anonymized landmarks sample while exporting a validated <c>.glb</c> clip.
/// Rejects raw media fields via <see cref="AdditionalProperties"/> inspection.
/// </summary>
public sealed record TrainingSampleUploadRequest
{
    public string ParticipantId { get; init; } = string.Empty;

    public string ConceptId { get; init; } = string.Empty;

    public string Locale { get; init; } = "LIBRAS-BR";

    public bool ConsentAccepted { get; init; }

    public string ConsentVersion { get; init; } = string.Empty;

    public IReadOnlyList<TrainingFrameInputDto> Frames { get; init; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public sealed record TrainingSampleResponse(
    string SampleId,
    string ParticipantId,
    string ConceptId,
    string Locale,
    int FrameCount,
    float DurationSeconds,
    bool GlbValid,
    bool LandmarksOnly,
    string ClipUrl,
    string DatasetFilePath,
    DateTimeOffset RecordedAtUtc);

public sealed record TrainingSampleSummaryDto(
    string SampleId,
    string ParticipantId,
    string ConceptId,
    string Locale,
    int FrameCount,
    float DurationSeconds,
    string ClipUrl,
    DateTimeOffset RecordedAtUtc);

public sealed record DeleteParticipantDataResponse(
    string ParticipantId,
    int DeletedSamples,
    int DeletedClips);

public sealed record TrainingConceptOptionDto(
    string ConceptId,
    string Category,
    string LibrasGloss,
    string AslGloss);

public sealed record TrainingCatalogResponse(
    IReadOnlyList<TrainingConceptOptionDto> Concepts,
    IReadOnlyList<string> Locales);

public sealed record TutorReferenceResponse(
    string ConceptId,
    bool LeftHanded,
    IReadOnlyList<float> HandWorldLandmarks,
    string Locale = "LIBRAS-BR",
    string VariantStatus = "REVIEWED",
    string ProvenanceNote = "Referência inicial do catálogo SignBridge (aguardando validação com revisor surdo)");

public sealed record TutorEvaluateRequest(
    string ConceptId,
    IReadOnlyList<float> StudentHandWorldLandmarks,
    bool IsLeftHand = false,
    bool MirrorTargetForLeftHanded = false,
    IReadOnlyList<float>? TargetHandWorldLandmarks = null,
    string? Locale = null);

public sealed record TutorJointFeedbackDto(
    string JointName,
    string FingerName,
    int PhalanxIndex,
    float AngularErrorDegrees,
    string Band,
    string ColorHex,
    string? Hint);

public sealed record TutorEvaluateResponse(
    string ConceptId,
    bool MirrorTargetForLeftHanded,
    string OverallBand,
    string OverallColorHex,
    float AverageErrorDegrees,
    float MaxErrorDegrees,
    string WorstJointName,
    double ServerEvaluationMs,
    IReadOnlyList<TutorJointFeedbackDto> Joints,
    IReadOnlyList<string> RedHints,
    string HumanSummary = "",
    string? PrimaryFingerToAdjust = null,
    string? PrimaryFingerLabelPt = null,
    string? PrimaryInstructionPt = null,
    string VariantStatus = "REVIEWED",
    string ProvenanceNote = "");

