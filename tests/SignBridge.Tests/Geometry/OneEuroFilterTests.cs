using System.Numerics;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Geometry;

public sealed class OneEuroFilterTests
{
    [Fact]
    public void Options_DefaultsMatchSpecAndRejectInvalidValues()
    {
        OneEuroFilterOptions defaults = OneEuroFilterOptions.Default;
        defaults.MinCutoffHz.Should().Be(1.0f);
        defaults.Beta.Should().Be(0.007f);
        defaults.DerivativeCutoffHz.Should().Be(1.0f);

        Action badMinCutoff = () => new OneEuroFilterOptions(0f, 0.007f, 1.0f).Validate();
        Action badBeta = () => new OneEuroFilterOptions(1.0f, -0.01f, 1.0f).Validate();
        Action badDerivativeCutoff = () => new OneEuroFilterOptions(1.0f, 0.007f, float.NaN).Validate();

        badMinCutoff.Should().Throw<ArgumentOutOfRangeException>();
        badBeta.Should().Throw<ArgumentOutOfRangeException>();
        badDerivativeCutoff.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Vector3Filter_FirstFrameAndReset_BehaveDeterministically()
    {
        var filter = new OneEuroFilter3D();
        filter.IsInitialized.Should().BeFalse();

        Vector3 first = new(0.25f, -0.50f, 1.25f);
        Vector3 output1 = filter.Filter(first, 1f / 30f);

        filter.IsInitialized.Should().BeTrue();
        output1.Should().Be(first);

        filter.Reset();
        filter.IsInitialized.Should().BeFalse();

        Vector3 nextFirst = new(-1.0f, 2.0f, 0.5f);
        filter.Filter(nextFirst, 1f / 30f).Should().Be(nextFirst);
    }

    [Fact]
    public void Vector3Filter_NoisySinusoidalSignal_ReducesJitterSignificantly()
    {
        var filter = new OneEuroFilter3D();
        const float dt = 1f / 60f;
        const int sampleCount = 300; // 5 seconds at 60 Hz

        double rawSqError = 0.0;
        double filteredSqError = 0.0;
        double rawStepDiffSq = 0.0;
        double filteredStepDiffSq = 0.0;

        Vector3 prevNoisy = Vector3.Zero;
        Vector3 prevFiltered = Vector3.Zero;

        for (int i = 0; i < sampleCount; i++)
        {
            float t = i * dt;
            Vector3 clean = new(
                0.20f * MathF.Sin(2f * MathF.PI * 0.12f * t),
                0.15f * MathF.Cos(2f * MathF.PI * 0.10f * t),
                0.20f * MathF.Sin(2f * MathF.PI * 0.08f * t));

            Vector3 jitter = new(
                0.055f * MathF.Sin(2f * MathF.PI * 17f * t) + 0.035f * MathF.Cos(2f * MathF.PI * 23f * t),
                0.055f * MathF.Cos(2f * MathF.PI * 19f * t) + 0.035f * MathF.Sin(2f * MathF.PI * 29f * t),
                0.055f * MathF.Sin(2f * MathF.PI * 21f * t));

            Vector3 noisy = clean + jitter;
            Vector3 filtered = filter.Filter(noisy, dt);

            if (i >= 30)
            {
                rawSqError += Vector3.DistanceSquared(noisy, clean);
                filteredSqError += Vector3.DistanceSquared(filtered, clean);
                rawStepDiffSq += Vector3.DistanceSquared(noisy, prevNoisy);
                filteredStepDiffSq += Vector3.DistanceSquared(filtered, prevFiltered);
            }

            prevNoisy = noisy;
            prevFiltered = filtered;
        }

        double rawRms = Math.Sqrt(rawSqError / (sampleCount - 30));
        double filteredRms = Math.Sqrt(filteredSqError / (sampleCount - 30));
        double rawStepRms = Math.Sqrt(rawStepDiffSq / (sampleCount - 30));
        double filteredStepRms = Math.Sqrt(filteredStepDiffSq / (sampleCount - 30));

        filteredRms.Should().BeLessThan(rawRms * 0.50);
        filteredStepRms.Should().BeLessThan(rawStepRms * 0.20);
    }

    [Fact]
    public void Vector3Filter_FastMovement_HasLowLagAndBeatsStaticLowPassFilter()
    {
        var dynamicFilter = new OneEuroFilter3D(new OneEuroFilterOptions(1.0f, 0.5f, 1.0f));
        var staticLpf = new OneEuroFilter3D(new OneEuroFilterOptions(1.0f, 0.0f, 1.0f));

        // Wait less than 40ms lag during fast 6.0 units/s steady ramp (equivalent to ~240mm at 20x speed)
        const float dt = 1f / 60f;
        const float speed = 6.0f;

        Vector3 lastDynamic = Vector3.Zero;
        Vector3 lastStatic = Vector3.Zero;
        Vector3 lastTarget = Vector3.Zero;

        for (int i = 0; i < 60; i++)
        {
            float t = i * dt;
            lastTarget = new Vector3(speed * t, 0f, 0f);
            lastDynamic = dynamicFilter.Filter(lastTarget, dt);
            lastStatic = staticLpf.Filter(lastTarget, dt);
        }

        float dynamicLagSeconds = (lastTarget.X - lastDynamic.X) / speed;
        float staticLagSeconds = (lastTarget.X - lastStatic.X) / speed;

        dynamicLagSeconds.Should().BeLessThan(0.055f);
        dynamicLagSeconds.Should().BeLessThan(staticLagSeconds * 0.5f);
    }

    [Fact]
    public void QuaternionFilter_NoisySinusoidAndAntipodalStream_ReducesJitterWithout360Flip()
    {
        OneEuroQuaternionFilter filter = OneEuroFilter3D.CreateQuaternionFilter();
        filter.IsInitialized.Should().BeFalse();

        const float dt = 1f / 60f;
        const int sampleCount = 240;

        double rawSqAngleDeg = 0.0;
        double filteredSqAngleDeg = 0.0;

        for (int i = 0; i < sampleCount; i++)
        {
            float t = i * dt;
            float cleanAngleRad = 0.35f * MathF.Sin(2f * MathF.PI * 0.15f * t);
            float jitterAngleRad = 0.14f * MathF.Sin(2f * MathF.PI * 19f * t);

            Quaternion clean = Quaternion.CreateFromAxisAngle(Vector3.UnitY, cleanAngleRad);
            Quaternion noisy = Quaternion.CreateFromAxisAngle(Vector3.UnitY, cleanAngleRad + jitterAngleRad);

            // Alternate antipodal sign (-q represents the same 3D orientation as q)
            if (i % 2 == 1)
            {
                noisy = -noisy;
            }

            Quaternion filtered = filter.Filter(noisy, dt);
            filtered.Length().Should().BeApproximately(1.0f, 1e-4f);

            if (i >= 30)
            {
                double rawErr = ComputeUnsignedAngleDegrees(noisy, clean);
                double filteredErr = ComputeUnsignedAngleDegrees(filtered, clean);
                rawSqAngleDeg += rawErr * rawErr;
                filteredSqAngleDeg += filteredErr * filteredErr;
            }
        }

        double rawRmsDeg = Math.Sqrt(rawSqAngleDeg / (sampleCount - 30));
        double filteredRmsDeg = Math.Sqrt(filteredSqAngleDeg / (sampleCount - 30));

        filter.IsInitialized.Should().BeTrue();
        filteredRmsDeg.Should().BeLessThan(rawRmsDeg * 0.45);

        filter.Reset();
        filter.IsInitialized.Should().BeFalse();
    }

    [Fact]
    public void QuaternionFilter_FastRotation_AdaptsCutoffAndReducesPhaseLag()
    {
        var dynamicFilter = new OneEuroQuaternionFilter(OneEuroFilterOptions.Default);
        var staticLpf = new OneEuroQuaternionFilter(new OneEuroFilterOptions(1.0f, 0.0f, 1.0f));

        // 360 deg/s rotation around +Z across 0.45s (162 degrees total) so dot remains well behaved frame-to-frame
        const float dt = 1f / 60f;
        const float degPerSec = 360.0f;

        Quaternion lastDynamic = Quaternion.Identity;
        Quaternion lastStatic = Quaternion.Identity;
        Quaternion lastTarget = Quaternion.Identity;

        for (int i = 0; i < 27; i++)
        {
            float t = i * dt;
            float angleRad = degPerSec * t * (MathF.PI / 180f);
            lastTarget = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angleRad);
            lastDynamic = dynamicFilter.Filter(lastTarget, dt);
            lastStatic = staticLpf.Filter(lastTarget, dt);
        }

        double dynamicLagDegrees = ComputeUnsignedAngleDegrees(lastDynamic, lastTarget);
        double staticLagDegrees = ComputeUnsignedAngleDegrees(lastStatic, lastTarget);
        double dynamicLagSeconds = dynamicLagDegrees / degPerSec;

        dynamicLagSeconds.Should().BeLessThan(0.065);
        dynamicLagDegrees.Should().BeLessThan(staticLagDegrees * 0.65);
    }

    [Fact]
    public void Filters_InvalidInputs_ThrowAppropriateExceptions()
    {
        var vFilter = new OneEuroFilter3D();
        var qFilter = new OneEuroQuaternionFilter();

        Action badDtV = () => vFilter.Filter(Vector3.UnitX, 0f);
        Action nanVec = () => vFilter.Filter(new Vector3(float.NaN, 0f, 0f), 0.016f);
        Action badDtQ = () => qFilter.Filter(Quaternion.Identity, -0.01f);
        Action zeroQuat = () => qFilter.Filter(default(Quaternion), 0.016f);

        badDtV.Should().Throw<ArgumentOutOfRangeException>();
        nanVec.Should().Throw<ArgumentException>();
        badDtQ.Should().Throw<ArgumentOutOfRangeException>();
        zeroQuat.Should().Throw<ArgumentException>();
    }

    private static double ComputeUnsignedAngleDegrees(Quaternion q1, Quaternion q2)
    {
        Quaternion n1 = Quaternion.Normalize(q1);
        Quaternion n2 = Quaternion.Normalize(q2);
        double dot = Math.Abs(
            ((double)n1.X * n2.X)
            + ((double)n1.Y * n2.Y)
            + ((double)n1.Z * n2.Z)
            + ((double)n1.W * n2.W));
        return 2.0 * Math.Acos(Math.Min(1.0, dot)) * (180.0 / Math.PI);
    }
}

