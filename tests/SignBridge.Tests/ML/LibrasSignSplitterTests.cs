using System.Text.Json;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

/// <summary>
/// Uses an untrained network written by <c>tools/train_sign_splitter.py fixture</c> and what Python answers for one clip.
/// </summary>
public sealed class LibrasSignSplitterTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly LibrasSignSplitter _splitter = new(FixturePath("tiny-libras-segments.onnx"));
    private readonly Fixture _fixture = JsonSerializer.Deserialize<Fixture>(
        File.ReadAllText(FixturePath("tiny-libras-segments.json")), JsonOptions)!;

    public void Dispose() => _splitter.Dispose();

    [Fact]
    public void Probabilities_AreTheSameAsInPython()
    {
        float[] found = _splitter.Probabilities(_fixture.Frames);

        found.Should().HaveCount(_fixture.Expected.Length * 2);
        for (int i = 0; i < found.Length; i++)
        {
            found[i].Should().BeApproximately(_fixture.Expected[i / 2][i % 2], 0.001f);
        }
    }

    [Fact]
    public void Probabilities_ReadALeftHandedPersonInAMirror()
    {
        float[][] mirrored = [.. _fixture.Frames.Select(static frame =>
        {
            float[] other = new float[frame.Length];
            SignFeatureLayout.CopyMirrored(frame, other);
            return other;
        })];

        float[] found = _splitter.Probabilities(mirrored);

        for (int i = 0; i < found.Length; i++)
        {
            found[i].Should().BeApproximately(_fixture.Expected[i / 2][i % 2], 0.001f);
        }
    }

    [Fact]
    public void Pieces_EndWhenTheSignIsOverOrAnotherOneStarts()
    {
        // Three signs: a pause after the first, none between the second and the third.
        float[] inside = [.1f, .9f, .9f, .9f, .9f, .2f, .1f, .9f, .9f, .9f, .9f, .9f, .9f, .9f, .9f, .1f];
        float[] starts = [.1f, .8f, .1f, .1f, .1f, .1f, .1f, .9f, .2f, .1f, .1f, .8f, .1f, .1f, .1f, .1f];

        Pieces(inside, starts).Should().Equal((1, 4), (7, 10), (11, 14));
    }

    [Fact]
    public void Pieces_CountASignWhoseStartWasNotSeen()
    {
        float[] inside = [.9f, .9f, .9f, .9f, .2f];

        Pieces(inside, new float[5]).Should().Equal((0, 3));
        Pieces([.55f, .55f, .55f], new float[3]).Should().BeEmpty("it is never sure enough to open one");
    }

    [Fact]
    public void Split_GivesNothingWhenThereIsAlmostNothing() =>
        _splitter.Split(_fixture.Frames[..2]).Should().BeEmpty();

    [Fact]
    public void Cut_KeepsAMarginInsideTheRecording()
    {
        float[][] frames = [.. Enumerable.Range(0, 10).Select(static i => new float[] { i })];

        _splitter.Cut(frames, 3, 5).Select(static f => f[0]).Should().Equal(2, 3, 4, 5, 6);
        _splitter.Cut(frames, 0, 9).Should().HaveCount(10);
    }

    private IEnumerable<(int First, int Last)> Pieces(float[] inside, float[] starts) =>
        _splitter.Pieces([.. inside.Zip(starts).SelectMany(static p => new[] { p.First, p.Second })]);

    private static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "SignBridge.Tests", "Fixtures", name);
    }

    private sealed record Fixture(float[][] Frames, float[][] Expected);
}
