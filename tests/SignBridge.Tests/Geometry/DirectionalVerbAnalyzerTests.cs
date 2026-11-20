using System.Numerics;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Geometry;

public sealed class DirectionalVerbAnalyzerTests
{
    [Fact]
    public void Options_DefaultsAndValidation_EnforceInvariants()
    {
        DirectionalVerbAnalyzerOptions defaults = DirectionalVerbAnalyzerOptions.Default;
        defaults.EnterThreshold.Should().Be(0.25f);
        defaults.ExitThreshold.Should().Be(0.15f);
        defaults.AxisDominanceRatio.Should().Be(1.2f);

        Action invalidOrder = () => new DirectionalVerbAnalyzerOptions(0.20f, 0.20f, 1.2f).Validate();
        Action invalidNegativeExit = () => new DirectionalVerbAnalyzerOptions(0.25f, 0f, 1.2f).Validate();
        Action invalidRatio = () => new DirectionalVerbAnalyzerOptions(0.25f, 0.15f, 0.9f).Validate();

        invalidOrder.Should().Throw<ArgumentOutOfRangeException>();
        invalidNegativeExit.Should().Throw<ArgumentOutOfRangeException>();
        invalidRatio.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0f, 0f, 0.35f, DirectionalVerbDirection.FirstToSecond, "1S_TO_2S")]
    [InlineData(0f, 0f, -0.35f, DirectionalVerbDirection.SecondToFirst, "2S_TO_1S")]
    [InlineData(0.35f, 0f, 0f, DirectionalVerbDirection.LeftToRight, "LEFT_TO_RIGHT")]
    [InlineData(-0.35f, 0f, 0f, DirectionalVerbDirection.RightToLeft, "RIGHT_TO_LEFT")]
    [InlineData(0f, 0.45f, 0f, DirectionalVerbDirection.None, "NONE")]
    [InlineData(0f, -0.45f, 0f, DirectionalVerbDirection.None, "NONE")]
    public void Analyze_SingleAxisDisplacementAboveThreshold_ClassifiesXyzAxesCorrectly(
        float dx,
        float dy,
        float dz,
        DirectionalVerbDirection expectedDirection,
        string expectedWireCode)
    {
        var analyzer = new DirectionalVerbAnalyzer();
        Vector3 initial = new(0.1f, 0.2f, -0.1f);
        Vector3 final = initial + new Vector3(dx, dy, dz);

        DirectionalVerbResult result = analyzer.Analyze(initial, final);

        result.Direction.Should().Be(expectedDirection);
        result.WireCode.Should().Be(expectedWireCode);
        result.Displacement.Should().Be(final - initial);
        result.Magnitude.Should().BeApproximately((final - initial).Length(), 1e-5f);
        analyzer.CurrentDirection.Should().Be(expectedDirection);
    }

    [Fact]
    public void Analyze_BelowEnterThresholdOrAmbiguousDiagonal_RemainsNone()
    {
        var analyzer = new DirectionalVerbAnalyzer();

        DirectionalVerbResult belowThreshold = analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.24f));
        belowThreshold.Direction.Should().Be(DirectionalVerbDirection.None);
        belowThreshold.WireCode.Should().Be(DirectionalVerbCodes.None);

        DirectionalVerbResult diagonalAmbiguous = analyzer.Analyze(Vector3.Zero, new Vector3(0.30f, 0f, 0.31f));
        diagonalAmbiguous.Direction.Should().Be(DirectionalVerbDirection.None);
    }

    [Fact]
    public void Analyze_HysteresisBand_PreventsChatterAndResetsCleanly()
    {
        var analyzer = new DirectionalVerbAnalyzer();

        // Still below enter threshold -> stays None
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.20f)).Direction
            .Should().Be(DirectionalVerbDirection.None);

        // Crosses enter threshold (0.25) -> activates FirstToSecond
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.28f)).Direction
            .Should().Be(DirectionalVerbDirection.FirstToSecond);

        // Drops into hysteresis band [0.15, 0.25) -> keeps FirstToSecond
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.20f)).Direction
            .Should().Be(DirectionalVerbDirection.FirstToSecond);
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.15f)).Direction
            .Should().Be(DirectionalVerbDirection.FirstToSecond);

        // Drops below exit threshold (< 0.15) -> returns to None
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.14f)).Direction
            .Should().Be(DirectionalVerbDirection.None);

        // Re-entering band [0.15, 0.25) from None does NOT reactivate
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.22f)).Direction
            .Should().Be(DirectionalVerbDirection.None);

        // Crossing enter threshold on opposite direction transitions directly
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, 0.30f)).Direction
            .Should().Be(DirectionalVerbDirection.FirstToSecond);
        analyzer.Analyze(Vector3.Zero, new Vector3(0f, 0f, -0.30f)).Direction
            .Should().Be(DirectionalVerbDirection.SecondToFirst);

        analyzer.Reset();
        analyzer.CurrentDirection.Should().Be(DirectionalVerbDirection.None);
    }

    [Fact]
    public void Analyze_NonFiniteWristCoordinates_ThrowsArgumentException()
    {
        var analyzer = new DirectionalVerbAnalyzer();

        Action badInitial = () => analyzer.Analyze(new Vector3(float.NaN, 0f, 0f), Vector3.UnitZ);
        Action badFinal = () => analyzer.Analyze(Vector3.Zero, new Vector3(0f, float.PositiveInfinity, 0f));

        badInitial.Should().Throw<ArgumentException>();
        badFinal.Should().Throw<ArgumentException>();
    }
}

