using System.Globalization;
using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Evaluates per-joint angular deviations between student and reference pose quaternions
/// using double-precision geodesic distance on SO(3) and three fixed feedback bands.
/// </summary>
public static class BiomechanicalTutorEvaluator
{
    private const float MinimumQuaternionLengthSquared = 1e-12f;

    /// <summary>
    /// Computes the unsigned geodesic angular distance in degrees using
    /// <c>theta = 2 * acos(min(1, |Quaternion.Dot(q1, q2)|))</c> evaluated in <see cref="double"/> precision
    /// so self-comparison (<c>q</c> vs <c>q</c> and <c>q</c> vs <c>-q</c>) yields 0.0° within <c>1e-3°</c>.
    /// </summary>
    public static float ComputeAngularErrorDegrees(Quaternion studentRotation, Quaternion targetRotation)
    {
        EnsureValidQuaternion(studentRotation, nameof(studentRotation));
        EnsureValidQuaternion(targetRotation, nameof(targetRotation));

        double sx = studentRotation.X;
        double sy = studentRotation.Y;
        double sz = studentRotation.Z;
        double sw = studentRotation.W;
        double studentNorm = Math.Sqrt((sx * sx) + (sy * sy) + (sz * sz) + (sw * sw));

        double tx = targetRotation.X;
        double ty = targetRotation.Y;
        double tz = targetRotation.Z;
        double tw = targetRotation.W;
        double targetNorm = Math.Sqrt((tx * tx) + (ty * ty) + (tz * tz) + (tw * tw));

        double dot = ((sx * tx) + (sy * ty) + (sz * tz) + (sw * tw)) / (studentNorm * targetNorm);
        double absDot = Math.Min(1.0, Math.Abs(dot));
        double angleDegrees = 2.0 * Math.Acos(absDot) * (180.0 / Math.PI);
        return (float)angleDegrees;
    }

    /// <summary>
    /// Classifies an unsigned angular deviation in degrees into <see cref="TutorErrorBand"/>.
    /// </summary>
    public static TutorErrorBand ClassifyBand(float angularErrorDegrees)
    {
        if (!float.IsFinite(angularErrorDegrees) || angularErrorDegrees < 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(angularErrorDegrees),
                angularErrorDegrees,
                "Angular error in degrees must be finite and non-negative.");
        }

        if (angularErrorDegrees < TutorPalette.GreenMaxExclusiveDegrees)
        {
            return TutorErrorBand.Green;
        }

        if (angularErrorDegrees <= TutorPalette.AmberMaxInclusiveDegrees)
        {
            return TutorErrorBand.Amber;
        }

        return TutorErrorBand.Red;
    }

    /// <summary>
    /// Maps a <see cref="TutorErrorBand"/> to its canonical hex color token.
    /// </summary>
    public static string GetBandColorHex(TutorErrorBand band)
    {
        return band switch
        {
            TutorErrorBand.Green => TutorPalette.GreenHex,
            TutorErrorBand.Amber => TutorPalette.AmberHex,
            TutorErrorBand.Red => TutorPalette.RedHex,
            _ => throw new ArgumentOutOfRangeException(nameof(band), band, "Unknown tutor error band."),
        };
    }

    /// <summary>
    /// Evaluates a single joint orientation against a reference orientation, with optional sagittal mirroring
    /// for left-handed signers and an actionable Portuguese hint when deviation exceeds 25 degrees.
    /// </summary>
    public static JointEvaluationResult EvaluateJoint(
        string jointName,
        Quaternion studentRotation,
        Quaternion targetRotation,
        bool mirrorTargetForLeftHanded = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jointName);

        Quaternion effectiveTarget = mirrorTargetForLeftHanded
            ? CoordinateAxisConverter.MirrorHorizontal(targetRotation)
            : targetRotation;

        float angularError = ComputeAngularErrorDegrees(studentRotation, effectiveTarget);
        TutorErrorBand band = ClassifyBand(angularError);
        string colorHex = GetBandColorHex(band);

        string? hint = band == TutorErrorBand.Red
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Ajuste a articulação '{jointName}': desvio de {angularError:F1}° (acima de 25°).")
            : null;

        return new JointEvaluationResult(jointName, angularError, band, colorHex, hint);
    }

    /// <summary>
    /// Evaluates every joint in <paramref name="targetJoints"/> against <paramref name="studentJoints"/>,
    /// mapping <c>Left*</c> and <c>Right*</c> prefixes when <paramref name="mirrorTargetForLeftHanded"/> is enabled.
    /// </summary>
    public static PoseEvaluationResult EvaluatePose(
        IReadOnlyDictionary<string, Quaternion> studentJoints,
        IReadOnlyDictionary<string, Quaternion> targetJoints,
        bool mirrorTargetForLeftHanded = false)
    {
        ArgumentNullException.ThrowIfNull(studentJoints);
        ArgumentNullException.ThrowIfNull(targetJoints);

        if (targetJoints.Count == 0)
        {
            throw new ArgumentException("Target joints dictionary must contain at least one joint.", nameof(targetJoints));
        }

        List<JointEvaluationResult> results = new(targetJoints.Count);
        double errorSum = 0.0;
        float maxError = -1f;
        string worstJointName = string.Empty;

        foreach ((string targetJointName, Quaternion targetRotation) in targetJoints)
        {
            string resolvedStudentJointName = ResolveStudentJointName(
                studentJoints,
                targetJointName,
                mirrorTargetForLeftHanded);

            if (!studentJoints.TryGetValue(resolvedStudentJointName, out Quaternion studentRotation))
            {
                throw new KeyNotFoundException(
                    $"Student pose does not contain expected joint '{resolvedStudentJointName}'.");
            }

            JointEvaluationResult jointResult = EvaluateJoint(
                resolvedStudentJointName,
                studentRotation,
                targetRotation,
                mirrorTargetForLeftHanded);

            results.Add(jointResult);
            errorSum += jointResult.AngularErrorDegrees;

            if (jointResult.AngularErrorDegrees > maxError)
            {
                maxError = jointResult.AngularErrorDegrees;
                worstJointName = jointResult.JointName;
            }
        }

        float averageError = (float)(errorSum / results.Count);
        TutorErrorBand overallBand = ClassifyBand(maxError);
        string overallColorHex = GetBandColorHex(overallBand);

        return new PoseEvaluationResult(
            Joints: results,
            AverageErrorDegrees: averageError,
            MaxErrorDegrees: maxError,
            WorstJointName: worstJointName,
            OverallBand: overallBand,
            OverallColorHex: overallColorHex);
    }

    private static string ResolveStudentJointName(
        IReadOnlyDictionary<string, Quaternion> studentJoints,
        string targetJointName,
        bool mirrorTargetForLeftHanded)
    {
        if (!mirrorTargetForLeftHanded)
        {
            return targetJointName;
        }

        string swapped = SwapHandPrefix(targetJointName);
        return studentJoints.ContainsKey(swapped) ? swapped : targetJointName;
    }

    private static string SwapHandPrefix(string jointName)
    {
        const string leftPrefix = "Left";
        const string rightPrefix = "Right";

        if (jointName.StartsWith(leftPrefix, StringComparison.Ordinal))
        {
            return string.Concat(rightPrefix, jointName.AsSpan(leftPrefix.Length));
        }

        if (jointName.StartsWith(rightPrefix, StringComparison.Ordinal))
        {
            return string.Concat(leftPrefix, jointName.AsSpan(rightPrefix.Length));
        }

        return jointName;
    }

    private static void EnsureValidQuaternion(Quaternion value, string paramName)
    {
        if (!float.IsFinite(value.X)
            || !float.IsFinite(value.Y)
            || !float.IsFinite(value.Z)
            || !float.IsFinite(value.W)
            || value.LengthSquared() <= MinimumQuaternionLengthSquared)
        {
            throw new ArgumentException("Quaternion must be finite and have non-zero magnitude.", paramName);
        }
    }
}
