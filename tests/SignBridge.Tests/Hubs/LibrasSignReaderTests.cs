using System.Text.Json;
using SignBridge.Api.Via1;
using SignBridge.ML;

namespace SignBridge.Tests.Hubs;

/// <summary>
/// Uses the small untrained networks of <c>tools/train_sign_matcher.py</c>, <c>train_sign_splitter.py</c> and
/// <c>train_letter_reader.py</c>.
/// </summary>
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

    [Fact]
    public void Read_ASentenceOfOneSignIsAHintAboutTheMovementClosestToIt()
    {
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        using LibrasSignSplitter splitter = new(FixturePath("tiny-libras-segments.onnx"))
        {
            Settings = new LibrasSplitSettings("t", Inside: 0.395f, Start: 0.28f, Shortest: 1, Margin: 1), // two signs
        };
        LibrasSignReader reader = new(matcher, splitter);
        UnreadSigns unread = new(
            JsonSerializer.Deserialize<Recording>(File.ReadAllText(FixturePath("tiny-libras-segments.json")), JsonOptions)!.Frames,
            Ended: true, StartMs: 3000, FrameMs: 50);
        RecognizedSentence three = new("Três.", "Three.", "TRES", 0.9f, unread.TimeOf(33)); // two frames after the second sign
        matcher.Settings.Signs[2].Gloss.Should().Be("TRÊS");

        IReadOnlyList<SeenSign> alone = reader.Read(unread, out _);
        IReadOnlyList<SeenSign> hinted = reader.Read(unread with { OneSign = [three] }, out _);
        hinted[0].Similarity.Should().Equal(alone[0].Similarity);
        hinted[1].Similarity[..2].Should().Equal(alone[1].Similarity[..2]);
        hinted[1].Similarity[2].Should().BeGreaterThan(alone[1].Similarity[2] + 0.1f);

        // The person goes on, so the second sign is read later, and the hint about it too.
        reader.Read(unread with { OneSign = [three], Ended = false }, out _)
            .Should().ContainSingle().Which.Similarity.Should().Equal(alone[0].Similarity);

        reader.Read(unread with { OneSign = [three with { Gloss = "QUATRO" }] }, out _)[1].Similarity
            .Should().Equal(alone[1].Similarity, "it is not on the list");
    }

    [Fact]
    public void Arrange_LeavesOutThePiecesOfASpelledWord()
    {
        SpelledWord ana = new("ANA", 20, 40, []);

        // Two signs before it, the hand shapes the splitter took for signs, and a sign after it.
        LibrasSignReader.Arrange([(0, 6), (8, 14), (16, 21), (23, 30), (33, 41), (39, 44), (46, 60)], [ana])
            .Should().Equal(new Part(0, 6), new Part(8, 14), new Part(20, 40, ana), new Part(46, 60));
        LibrasSignReader.Arrange([], []).Should().BeEmpty();
    }

    [Fact]
    public void Read_GivesASpelledWordInsteadOfItsPieces()
    {
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        using LibrasSignSplitter splitter = new(FixturePath("tiny-libras-segments.onnx"))
        {
            Settings = new LibrasSplitSettings("t", Inside: 0.395f, Start: 0.28f, Shortest: 1, Margin: 1),
        };
        using LibrasLetterReader letters = new(FixturePath("tiny-libras-letters.onnx"));
        using LibrasLetterReader anything = new(FixturePath("tiny-libras-letters.onnx"))
        {
            Settings = letters.Settings with { Quiet = 100, Fewest = 1, Evidence = 0 }, // it sees letters everywhere
        };
        LibrasSignReader reader = new(matcher, splitter, letters: anything);
        float[][] frames = JsonSerializer.Deserialize<Recording>(
            File.ReadAllText(FixturePath("tiny-libras-segments.json")), JsonOptions)!.Frames;

        SeenSign word = reader.Read(new UnreadSigns(frames, Ended: true, StartMs: 3000, FrameMs: 50), out int used)
            .Should().ContainSingle().Subject;
        word.Spelled!.Letters.Should().NotBeEmpty();
        word.Similarity.Should().HaveCount(matcher.Settings.Signs.Count, "the person may say that it was a sign");
        (word.FromMs, word.ToMs).Should().Be((3000, 3000 + ((frames.Length - 1) * 50)));
        used.Should().Be(frames.Length);

        reader.Read(new UnreadSigns(frames, Ended: false), out used).Should().BeEmpty("the word may go on");
        used.Should().Be(frames.Length / 2);
    }

    [Theory]
    [InlineData("sao paulo", "São Paulo")]
    [InlineData("josé", "José")]
    [InlineData("conceicao", "Conceição")]
    [InlineData("Jose", "Jose")] // somebody who writes a capital letter knows how the name is written
    [InlineData("valdinéia", "valdinéia")] // not on the list
    public void ChooseWord_WritesAKnownWordTypedInAHurryAsTheListDoes(string typed, string text)
    {
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        using LibrasLetterReader letters = new(FixturePath("tiny-libras-letters.onnx"));
        LibrasSignConversation conversation = new(new LibrasSignReader(matcher, letters: letters));
        Via1SignRun run = conversation.Add(
            [new SeenSign(new float[3], [1]) { Spelled = new SpelledWord("ANA", 0, 0, []) }], english: false)!;

        conversation.ChooseWord(run.Signs[0].Id, typed, english: false)!.Signs[0].Chosen!.Text.Should().Be(text);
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
