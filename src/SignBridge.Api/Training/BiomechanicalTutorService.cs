using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Api.Training;

/// <summary>
/// Real-time biomechanical sign tutor service computing geodesic quaternion deviations
/// across all 15 hand articulations (<c>Thumb/Index/Middle/Ring/Pinky 1..3</c>) using
/// <see cref="BiomechanicalTutorEvaluator"/> and optional left-handed mirroring.
/// </summary>
public sealed class BiomechanicalTutorService
{
    public TutorEvaluateResponse Evaluate(TutorEvaluateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ConceptId))
        {
            throw new ArgumentException("ConceptId must be specified.", nameof(request));
        }

        string conceptId = request.ConceptId.Trim().ToUpperInvariant();
        if (!TutorReferencePoseCatalog.TryGetConcept(conceptId, out _))
        {
            throw new ArgumentException($"Unknown MVP conceptId '{request.ConceptId}'.", nameof(request));
        }

        if (request.StudentHandWorldLandmarks is null || request.StudentHandWorldLandmarks.Count < 21 * 3)
        {
            throw new ArgumentException("StudentHandWorldLandmarks must contain at least 63 floats (21 landmarks × 3).", nameof(request));
        }

        long t0 = Stopwatch.GetTimestamp();

        Vector3[] studentGltf = TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(request.StudentHandWorldLandmarks);
        IReadOnlyDictionary<string, Quaternion> studentJoints = BoneKinematicsCalculator.ComputeHandBones(
            studentGltf,
            request.IsLeftHand,
            applyAnatomicalClamping: false);

        float[] targetMediaPipe = request.TargetHandWorldLandmarks is { Count: >= 21 * 3 }
            ? [.. request.TargetHandWorldLandmarks]
            : TutorReferencePoseCatalog.GetReferenceHandMediaPipe(conceptId, leftHanded: false);

        Vector3[] targetGltf = TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(targetMediaPipe);
        IReadOnlyDictionary<string, Quaternion> targetJoints = BoneKinematicsCalculator.ComputeHandBones(
            targetGltf,
            isLeftHand: false,
            applyAnatomicalClamping: false);

        PoseEvaluationResult evaluation = BiomechanicalTutorEvaluator.EvaluatePose(
            studentJoints,
            targetJoints,
            request.MirrorTargetForLeftHanded);

        List<TutorJointFeedbackDto> jointDtos = new(evaluation.Joints.Count);
        List<string> redHints = [];

        foreach (JointEvaluationResult joint in evaluation.Joints)
        {
            (string fingerName, int phalanxIndex) = ParseJointName(joint.JointName);
            jointDtos.Add(new TutorJointFeedbackDto(
                JointName: joint.JointName,
                FingerName: fingerName,
                PhalanxIndex: phalanxIndex,
                AngularErrorDegrees: joint.AngularErrorDegrees,
                Band: joint.Band.ToString(),
                ColorHex: joint.ColorHex,
                Hint: joint.Hint));

            if (joint.Band == TutorErrorBand.Red && !string.IsNullOrWhiteSpace(joint.Hint))
            {
                redHints.Add(joint.Hint);
            }
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        return new TutorEvaluateResponse(
            ConceptId: conceptId,
            MirrorTargetForLeftHanded: request.MirrorTargetForLeftHanded,
            OverallBand: evaluation.OverallBand.ToString(),
            OverallColorHex: evaluation.OverallColorHex,
            AverageErrorDegrees: evaluation.AverageErrorDegrees,
            MaxErrorDegrees: evaluation.MaxErrorDegrees,
            WorstJointName: evaluation.WorstJointName,
            ServerEvaluationMs: Math.Round(elapsedMs, 3),
            Joints: jointDtos,
            RedHints: redHints);
    }

    private static (string FingerName, int PhalanxIndex) ParseJointName(string jointName)
    {
        string trimmed = jointName.StartsWith("LeftHand", StringComparison.Ordinal)
            ? jointName["LeftHand".Length..]
            : jointName.StartsWith("RightHand", StringComparison.Ordinal)
                ? jointName["RightHand".Length..]
                : jointName;

        if (trimmed.Length >= 2 && char.IsDigit(trimmed[^1]))
        {
            int phalanx = int.Parse(trimmed.AsSpan(trimmed.Length - 1, 1), CultureInfo.InvariantCulture);
            return (trimmed[..^1], phalanx);
        }

        return (trimmed, 1);
    }
}
