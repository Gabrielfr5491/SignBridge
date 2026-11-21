using System.Collections.Frozen;
using System.Numerics;
using SignBridge.Core.Geometry;

namespace SignBridge.Api.Room;

/// <summary>
/// Evaluates medical triage communication-support cues by combining normalized hand-to-body anatomical collision
/// with weighted ARKit facial pain coefficients under strict LGPD and non-diagnosis rules (ADR 0005).
/// </summary>
public sealed class MedicalTriageService
{
    private static readonly FrozenSet<string> ForbiddenMediaFields = new[]
    {
        "video",
        "rawvideo",
        "videobase64",
        "videourl",
        "image",
        "imagebase64",
        "audio",
        "audiobase64",
        "framedataurl",
        "rawmedia",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly AnatomicalCollisionDetector _detector = new();

    public MedicalTriageHttpResponse Evaluate(MedicalTriageHttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidatePrivacy(request);
        Vector3 handPosGltf = ExtractNormalizedHandPosition(request);
        FacialPainBlendshapes pain = ExtractPainBlendshapes(request.FaceBlendshapes);

        MedicalTriageEvaluation eval = _detector.EvaluateTriageSupport(handPosGltf, pain);

        return new MedicalTriageHttpResponse(
            Region: eval.Collision.Region.ToString(),
            Distance: eval.Collision.Distance,
            RegionRadius: eval.Collision.RegionRadius,
            IsColliding: eval.Collision.IsColliding,
            PainScore: eval.PainScore,
            ShouldAlert: eval.ShouldAlert,
            RequiresHumanConfirmation: eval.RequiresHumanConfirmation,
            Disclaimer: eval.Disclaimer,
            SuggestedPrompt: eval.SuggestedPrompt);
    }

    public static FacialPainBlendshapes ExtractPainBlendshapes(IReadOnlyList<float>? blendshapes52)
    {
        if (blendshapes52 is null || blendshapes52.Count == 0)
        {
            return default;
        }

        // Exact 0-based indices matching frontend/src/app/contracts/arkit-blendshapes.ts
        return new FacialPainBlendshapes(
            BrowDownLeft: ReadSafeChannel(blendshapes52, 41),
            BrowDownRight: ReadSafeChannel(blendshapes52, 42),
            EyeSquintLeft: ReadSafeChannel(blendshapes52, 10),
            EyeSquintRight: ReadSafeChannel(blendshapes52, 11),
            MouthStretchLeft: ReadSafeChannel(blendshapes52, 29),
            MouthStretchRight: ReadSafeChannel(blendshapes52, 30));
    }

    private static void ValidatePrivacy(MedicalTriageHttpRequest request)
    {
        if (!request.ConsentAccepted)
        {
            throw new ArgumentException(
                "LGPD compliance requires explicit informed consent (consentAccepted=true) before triage evaluation.",
                nameof(request));
        }

        if (request.AdditionalProperties is not null)
        {
            foreach (string key in request.AdditionalProperties.Keys)
            {
                if (ForbiddenMediaFields.Contains(key))
                {
                    throw new ArgumentException(
                        $"LGPD privacy violation: raw media field '{key}' is forbidden; send only landmarks and numerical blendshapes.",
                        nameof(request));
                }
            }
        }
    }

    private static Vector3 ExtractNormalizedHandPosition(MedicalTriageHttpRequest request)
    {
        if (request.HandPositionGltf is { Count: >= 3 })
        {
            Vector3 direct = new(
                request.HandPositionGltf[0],
                request.HandPositionGltf[1],
                request.HandPositionGltf[2]);

            if (!float.IsFinite(direct.X) || !float.IsFinite(direct.Y) || !float.IsFinite(direct.Z))
            {
                throw new ArgumentException("HandPositionGltf coordinates must be finite numbers.", nameof(request));
            }

            return direct;
        }

        if (request.PoseWorldLandmarks is { Count: >= 17 * 3 })
        {
            int wristIdx = request.UseRightHand ? 16 : 15;
            Vector3 leftShoulder = ReadMpGltf(request.PoseWorldLandmarks, AnatomicalNormalizer.LeftShoulderPoseIndex);
            Vector3 rightShoulder = ReadMpGltf(request.PoseWorldLandmarks, AnatomicalNormalizer.RightShoulderPoseIndex);
            Vector3 wrist = ReadMpGltf(request.PoseWorldLandmarks, wristIdx);

            return AnatomicalNormalizer.NormalizePoint(wrist, leftShoulder, rightShoulder);
        }

        throw new ArgumentException(
            "Either HandPositionGltf (3 floats) or PoseWorldLandmarks (>= 51 floats) must be provided.",
            nameof(request));
    }

    private static Vector3 ReadMpGltf(IReadOnlyList<float> coords, int landmarkIndex)
    {
        int offset = landmarkIndex * 3;
        return CoordinateAxisConverter.MediaPipeToGltf(
            new Vector3(coords[offset], coords[offset + 1], coords[offset + 2]));
    }

    private static float ReadSafeChannel(IReadOnlyList<float> values, int index)
    {
        if (index < 0 || index >= values.Count)
        {
            return 0f;
        }

        float v = values[index];
        return float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
    }
}

