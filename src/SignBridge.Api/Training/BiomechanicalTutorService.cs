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

        (string variantStatus, string provenanceNote, bool isUnvalidatedRegionalPilot) =
            TutorReferencePoseCatalog.DescribeLocaleProvenance(conceptId, request.Locale);

        IReadOnlyList<float[]> candidateTargets = request.TargetHandWorldLandmarks is { Count: >= 21 * 3 }
            ? [[.. request.TargetHandWorldLandmarks]]
            : TutorReferencePoseCatalog.GetAcceptedReferencePosesMediaPipe(conceptId, leftHanded: false, request.Locale);

        PoseEvaluationResult? bestEvaluation = null;
        foreach (float[] candidateMediaPipe in candidateTargets)
        {
            Vector3[] targetGltf = TutorReferencePoseCatalog.ConvertMediaPipeFloatsToGltfVectors(candidateMediaPipe);
            IReadOnlyDictionary<string, Quaternion> targetJoints = BoneKinematicsCalculator.ComputeHandBones(
                targetGltf,
                isLeftHand: false,
                applyAnatomicalClamping: false);

            PoseEvaluationResult candidateEval = BiomechanicalTutorEvaluator.EvaluatePose(
                studentJoints,
                targetJoints,
                request.MirrorTargetForLeftHanded);

            if (bestEvaluation is null || candidateEval.MaxErrorDegrees < bestEvaluation.MaxErrorDegrees)
            {
                bestEvaluation = candidateEval;
            }
        }

        PoseEvaluationResult evaluation = bestEvaluation!;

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

        string effectiveBand = evaluation.OverallBand.ToString();
        string effectiveColorHex = evaluation.OverallColorHex;
        if (isUnvalidatedRegionalPilot && evaluation.OverallBand == TutorErrorBand.Red)
        {
            // Do not mark unvalidated regional variant differences as errors.
            effectiveBand = TutorErrorBand.Amber.ToString();
            effectiveColorHex = TutorPalette.AmberHex;
        }

        (string humanSummary, string? primaryFinger, string? primaryFingerLabelPt, string? primaryInstructionPt) =
            BuildConcreteGuidance(evaluation, jointDtos, isUnvalidatedRegionalPilot);

        double elapsedMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        return new TutorEvaluateResponse(
            ConceptId: conceptId,
            MirrorTargetForLeftHanded: request.MirrorTargetForLeftHanded,
            OverallBand: effectiveBand,
            OverallColorHex: effectiveColorHex,
            AverageErrorDegrees: evaluation.AverageErrorDegrees,
            MaxErrorDegrees: evaluation.MaxErrorDegrees,
            WorstJointName: evaluation.WorstJointName,
            ServerEvaluationMs: Math.Round(elapsedMs, 3),
            Joints: jointDtos,
            RedHints: redHints,
            HumanSummary: humanSummary,
            PrimaryFingerToAdjust: primaryFinger,
            PrimaryFingerLabelPt: primaryFingerLabelPt,
            PrimaryInstructionPt: primaryInstructionPt,
            VariantStatus: variantStatus,
            ProvenanceNote: provenanceNote);
    }

    private static (string Summary, string? FingerKey, string? FingerLabelPt, string? InstructionPt) BuildConcreteGuidance(
        PoseEvaluationResult evaluation,
        IReadOnlyList<TutorJointFeedbackDto> joints,
        bool isUnvalidatedRegionalPilot)
    {
        if (evaluation.OverallBand == TutorErrorBand.Green)
        {
            return (
                "A posição da mão está próxima da referência.",
                null,
                null,
                "Mantenha essa posição inicial e observe o movimento completo do sinal.");
        }

        TutorJointFeedbackDto? worst = joints
            .OrderByDescending(static j => j.AngularErrorDegrees)
            .FirstOrDefault();

        string? fingerKey = worst?.FingerName;
        string fingerPt = fingerKey switch
        {
            "Thumb" => "polegar",
            "Index" => "indicador",
            "Middle" => "dedo médio",
            "Ring" => "anelar",
            "Pinky" => "dedo mínimo",
            _ => "dedo",
        };
        string fingerTitlePt = fingerKey switch
        {
            "Thumb" => "Polegar",
            "Index" => "Indicador",
            "Middle" => "Médio",
            "Ring" => "Anelar",
            "Pinky" => "Mínimo",
            _ => "Mão",
        };

        if (isUnvalidatedRegionalPilot && evaluation.OverallBand == TutorErrorBand.Red)
        {
            return (
                "Variante regional em revisão (diferença não marcada como erro).",
                fingerKey,
                fingerTitlePt,
                $"Se estiver praticando a forma padrão, ajuste a posição do {fingerPt} na direção da seta.");
        }

        string instruction = fingerKey is null
            ? "Aproxime a mão do modelo de referência."
            : $"Ajuste a posição do {fingerPt} na direção da seta.";

        return (
            $"Ajuste sugerido no {fingerPt}.",
            fingerKey,
            fingerTitlePt,
            instruction);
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
