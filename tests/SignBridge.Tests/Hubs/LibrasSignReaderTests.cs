using System.Text.Json;
using SignBridge.Api.Via1;
using SignBridge.ML;

namespace SignBridge.Tests.Hubs;

/// <summary>Uses the small untrained networks of <c>tools/train_sign_matcher.py</c> and <c>train_sign_splitter.py</c>.</summary>
public sealed class LibrasSignReaderTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Join_MakesOneSignOfMovementsThatLookMoreLikeOneTogether()
    {
        // "Bom dia" and another sign. Alone, each half of the greeting looks a little like something else.
        double Likeness(int first, int last) => (first, last) switch
        {
            (0, 0) => 0.6,
            (1, 1) => 0.7,
            (0, 1) => 0.8,
            (2, 2) => 0.9,
            _ => 0.3,
        };

        LibrasSignReader.Join(3, Likeness).Should().Equal((0, 1), (2, 2));
    }

    [Fact]
    public void Join_KeepsSignsApartWhenEachOneIsClearer()
    {
        LibrasSignReader.Join(4, static (first, last) => first == last ? 0.7 : 0.65)
            .Should().Equal((0, 0), (1, 1), (2, 2), (3, 3));
        LibrasSignReader.Join(4, static (_, _) => 0.7).Should().HaveCount(4, "a tie is not a reason to join");
        LibrasSignReader.Join(0, static (_, _) => 0).Should().BeEmpty();
    }

    [Fact]
    public void Join_NeverMakesOneSignOfALongSentence() =>
        LibrasSignReader.Join(5, static (first, last) => last - first).Should().OnlyContain(static sign => sign.Last - sign.First < 3);

    [Fact]
    public void Read_ComparesWhatTheSplitterFound()
    {
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        using LibrasSignSplitter splitter = new(FixturePath("tiny-libras-segments.onnx"))
        {
            Settings = new LibrasSplitSettings("t", Inside: 0, Start: 1, Shortest: 4, Margin: 1), // all of it is one sign
        };
        LibrasSignReader reader = new(matcher, splitter);
        float[][] frames = JsonSerializer.Deserialize<Recording>(
            File.ReadAllText(FixturePath("tiny-libras-segments.json")), JsonOptions)!.Frames;

        SeenSign sign = reader.Read(new UnreadSigns(frames, Ended: true, StartMs: 3000, FrameMs: 50), out int used)
            .Should().ContainSingle().Subject;
        sign.Similarity.Should().HaveCount(matcher.Settings.Signs.Count);
        sign.FromMs.Should().Be(3000);
        sign.ToMs.Should().Be(3000 + ((frames.Length - 1) * 50));
        used.Should().Be(frames.Length);
        reader.Read(new UnreadSigns(frames[..2], Ended: true), out _).Should().BeEmpty();
    }

    [Fact]
    public void Read_LeavesTheLastSignOfAPersonWhoGoesOn()
    {
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        using LibrasSignSplitter splitter = new(FixturePath("tiny-libras-segments.onnx"))
        {
            Settings = new LibrasSplitSettings("t", Inside: 0.395f, Start: 0.28f, Shortest: 1, Margin: 1),
        };
        LibrasSignReader reader = new(matcher, splitter);
        float[][] frames = JsonSerializer.Deserialize<Recording>(
            File.ReadAllText(FixturePath("tiny-libras-segments.json")), JsonOptions)!.Frames;
        splitter.Split(frames).Should().Equal((0, 3), (31, 31));

        SeenSign first = reader.Read(new UnreadSigns(frames, Ended: false, FrameMs: 50), out int used)
            .Should().ContainSingle().Subject;
        (first.FromMs, first.ToMs).Should().Be((0, 3 * 50));

        used.Should().Be(30, "the last sign and the frame before it are read when it is over");
    }

    private static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "SignBridge.Tests", "Fixtures", name);
    }

    private sealed record Recording(float[][] Frames);
}
