using System.Text.Json;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

/// <summary>
/// Uses an untrained network written by <c>tools/train_letter_reader.py fixture</c> and what Python answers for one clip.
/// Where words are found is tested with answers written by hand.
/// </summary>
public sealed class LibrasLetterReaderTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly LibrasLetterReader _reader = new(FixturePath("tiny-libras-letters.onnx"));
    private readonly Fixture _fixture = JsonSerializer.Deserialize<Fixture>(
        File.ReadAllText(FixturePath("tiny-libras-letters.json")), JsonOptions)!;

    public void Dispose() => _reader.Dispose();

    [Fact]
    public void Answers_AreTheSameAsInPython() => ShouldBeExpected(_reader.Answers(_fixture.Frames));

    [Fact]
    public void Answers_ReadALeftHandedPersonInAMirror() =>
        ShouldBeExpected(_reader.Answers([.. _fixture.Frames.Select(static frame =>
        {
            float[] other = new float[frame.Length];
            SignFeatureLayout.CopyMirrored(frame, other);
            return other;
        })]));

    [Fact]
    public void Read_GivesNothingWhenThereIsAlmostNothing() => _reader.Read(_fixture.Frames[..2]).Should().BeEmpty();

    [Fact]
    public void Find_LettersThatComeSoonAfterOneAnotherAreAWord()
    {
        IReadOnlyList<SpelledWord> found = _reader.Find(Answers("....AA..NN.A...." + new string('.', 20) + "B.IA."));

        found.Select(static w => (w.Letters, w.First, w.Last)).Should().Equal(("ANA", 4, 11), ("BIA", 36, 39));
        found.Select(static w => w.Words[0]).Should().Equal("Ana", "Bia");
    }

    [Fact]
    public void Find_ALetterMadeTwiceIsReadTwice() =>
        _reader.Find(Answers("O.TT.TT.O")).Should().ContainSingle().Which.Letters.Should().Be("OTTO");

    [Fact]
    public void Find_ALetterThatLooksLikeADigitIsStillALetter()
    {
        SpelledWord found = _reader.Find(Answers("8.1.A.", second: "B.I.A.")).Should().ContainSingle().Subject;

        (found.Letters, found.First, found.Last).Should().Be(("BIA", 0, 4));
        found.Words[0].Should().Be("Bia");
    }

    [Theory]
    [InlineData("9.0.8.5.1", "M.O.S.U.I")]
    [InlineData("9.0.8.5.1.4.A", "M.O.S.U.I.L.A")] // one letter does not make it a word
    public void Find_ANumberIsNotAWord(string text, string second) =>
        _reader.Find(Answers(text, second: second)).Should().BeEmpty();

    [Theory]
    [InlineData("..A...B.....", 0.9)]
    [InlineData("............", 0.9)]
    [InlineData("A.N.A", 0.3)] // three letters, but it doubts them
    public void Find_KeepsWhatMayBeASignForTheSigns(string text, double sure) =>
        _reader.Find(Answers(text, sure)).Should().BeEmpty();

    [Theory]
    [InlineData("GG.A.B.R.I.E.L", "Gabriel")]
    [InlineData("G.A.P.R.I.E.L", "Gabriel")] // one wrong
    [InlineData("J.O.S.E.E", "José")] // one more
    [InlineData("S.A.P.A.U.L.O", "São Paulo")] // one missing
    public void Find_TheClosestWordForgivesMistakes(string text, string word)
    {
        SpelledWord found = _reader.Find(Answers(text)).Should().ContainSingle().Subject;

        found.Words.Should().HaveCount(_reader.Settings.Options);
        found.Words[0].Should().Be(word);
    }

    [Fact]
    public void Find_DoesNotOfferAWordLongerThanWhatWasSpelled() =>
        _reader.Find(Answers("ANA")).Should().ContainSingle().Which.Words.Should().Equal("Ana", "Bia");

    /// <summary>
    /// One character per frame, a dot for neither a letter nor a digit. What <paramref name="second"/> has comes after it,
    /// far less likely.
    /// </summary>
    private float[] Answers(string text, double sure = 0.9, string? second = null)
    {
        string all = "." + _reader.Settings.Letters + _reader.Settings.Digits;
        return [.. text.Zip(second ?? text).SelectMany(made => all.Select(answer => (float)Math.Log(
            answer == made.First ? (made.First == '.' ? 0.95 : sure)
            : answer == '.' ? 0.95 - sure
            : answer == made.Second ? sure / 10
            : 0.05 / (all.Length - 2))))];
    }

    private void ShouldBeExpected(float[] found)
    {
        float[] expected = [.. _fixture.Expected.SelectMany(static frame => frame)];
        found.Should().HaveCount(expected.Length);
        found.Zip(expected).Should().OnlyContain(static pair => Math.Abs(pair.First - pair.Second) < 0.001f);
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

    private sealed record Fixture(float[][] Frames, float[][] Expected);
}
