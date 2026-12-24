using System.IO.Compression;
using System.Text;
using SignBridge.Api.Via1;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Tests.Hubs;

/// <summary>Similarities are written by hand here. What the network answers is tested in LibrasSignMatcherTests.</summary>
public sealed class LibrasSignConversationTests : IDisposable
{
    private const int Eu = 0, Querer = 1, Agua = 2, Banco = 3, Pix = 4;

    // EU QUERER ÁGUA is common, BANCO opens sentences.
    private const string Counts = """
        {"version":"t","signs":["EU","QUERER","ÁGUA","BANCO","PIX"],"times":[50,50,40,20,5,60],
         "totals":[50,50,40,20,5,60],"kinds":[1,2,1,1,1,2],"starts":[0,1,3,4,5,6,8],
         "next":[1,2,4,5,5,5,0,3],"pairs":[50,40,5,40,20,5,50,10]}
        """;

    private readonly LibrasSignMatcher _matcher = new(FixturePath("tiny-libras-signs.onnx"))
    {
        Settings = new LibrasSignSettings(
            "t", 32, Options: 3, MinSimilarity: 0.5f, Shortest: 7, Longest: 60,
            [
                new("EU", "eu", "I", People: 5), new("QUERER", "querer", "want", People: 2),
                new("ÁGUA", "água", "water", People: 9), new("BANCO", "banco", "bank", People: 1), new("PIX", "Pix", "Pix"),
            ],
            Scale: 20, Sure: 0.9),
    };

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json.gz");
    private readonly LibrasSignReader _reader;
    private readonly LibrasSignConversation _conversation;

    public LibrasSignConversationTests()
    {
        using (GZipStream file = new(File.Create(_path), CompressionLevel.Fastest))
        {
            file.Write(Encoding.UTF8.GetBytes(Counts));
        }

        _reader = new LibrasSignReader(_matcher, context: LibrasSignContext.Load(_path));
        _conversation = new LibrasSignConversation(_reader);
    }

    public void Dispose()
    {
        _matcher.Dispose();
        File.Delete(_path);
    }

    [Fact]
    public void Add_AsksOnlyWhenThereIsDoubt()
    {
        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Seen((Pix, 0.62f), (Banco, 0.6f))], english: false)!;

        run.Signs[0].Chosen!.Text.Should().Be("Eu");
        run.Signs[0].Automatic.Should().BeTrue();
        run.Signs[1].Chosen.Should().BeNull();
        run.Signs[1].Options.Select(static o => o.Gloss).Take(2).Should().BeEquivalentTo("PIX", "BANCO");
        run.Text.Should().Be("Eu.");
    }

    [Fact]
    public void Add_TheSignsAroundTakeAwayTheDoubt()
    {
        SeenSign unclear = Seen((Querer, 0.62f), (Banco, 0.6f));

        Via1SignRun alone = _conversation.Add([unclear], english: false)!;
        _conversation.EndMessage();
        Via1SignRun between = _conversation.Add([Seen((Eu, 0.9f)), unclear, Seen((Agua, 0.9f))], english: false)!;

        alone.Signs[0].Chosen.Should().BeNull();
        between.Text.Should().Be("Eu quero água.");
    }

    [Theory]
    [InlineData(Banco)]
    [InlineData(Pix)]
    public void Add_AsksAboutASignThatFewPeopleWereRecordedMaking(int sign)
    {
        Via1SignRun run = _conversation.Add([Seen((sign, 0.95f))], english: false)!;

        run.Signs[0].Chosen.Should().BeNull();
        run.Signs[0].Options[0].Gloss.Should().Be(_matcher.Settings.Signs[sign].Gloss);
    }

    [Fact]
    public void Add_OneSignAtATimeGivesTheSameAsAllAtOnce()
    {
        SeenSign[] signs =
            [Seen((Eu, 0.7f), (Pix, 0.69f)), Seen((Banco, 0.64f), (Querer, 0.6f)), Seen((Agua, 0.7f), (Pix, 0.71f))];
        LibrasSignConversation atOnce = new(_reader);

        _conversation.Add([signs[0]], english: false);
        _conversation.Add([signs[1]], english: false);
        Via1SignRun run = _conversation.Add([signs[2]], english: false)!;
        Glosses(run).Should().Equal(Glosses(atOnce.Add(signs, english: false)!));

        run = _conversation.Remove(run.Signs[1].Id, english: false)!;
        atOnce.EndMessage();
        Glosses(run).Should().Equal(Glosses(atOnce.Add([signs[0], signs[2]], english: false)!));

        static IEnumerable<string> Glosses(Via1SignRun run) =>
            run.Signs.Select(static sign => string.Join(' ', sign.Options.Select(static option => option.Gloss)));
    }

    [Fact]
    public void Choose_PutsTheSignInTheSentenceAndHelpsTheOthers()
    {
        Via1SignRun run = _conversation.Add(
            [Seen((Pix, 0.62f), (Eu, 0.6f)), Seen((Banco, 0.64f), (Querer, 0.58f))], english: false)!;

        run = _conversation.Choose(run.Signs[0].Id, "EU", english: false)!;

        run.Signs[0].Automatic.Should().BeFalse();
        run.Signs[1].Options[0].Gloss.Should().Be("QUERER");
    }

    [Fact]
    public void Choose_TeachesHowThisPersonMakesTheSign()
    {
        float[] own = Direction(1);
        Via1SignRun first = _conversation.Add([Seen(own, (Banco, 0.6f), (Agua, 0.59f))], english: false)!;
        first.Signs[0].Options[0].Gloss.Should().NotBe("PIX");
        _conversation.Choose(first.Signs[0].Id, "PIX", english: false);
        _conversation.EndMessage();

        Via1SignRun again = _conversation.Add([Seen(own, (Banco, 0.6f), (Agua, 0.59f))], english: false)!;

        again.Signs[0].Chosen!.Gloss.Should().Be("PIX");
        again.Signs[0].Automatic.Should().BeTrue();
    }

    [Fact]
    public void Choose_WhatThePersonConfirmedWinsOverALookAlike()
    {
        LibrasSignConversation conversation = new(new LibrasSignReader(new LibrasSignMatcher(FixturePath("tiny-libras-signs.onnx"))
        {
            Settings = _matcher.Settings with { OwnExample = 0.1 },
        }));
        float[] own = Direction(1);
        Via1SignRun first = conversation.Add([Seen(own, (Banco, 0.98f))], english: false)!;
        conversation.Choose(first.Signs[0].Id, "PIX", english: false);
        conversation.EndMessage();

        Via1SignRun again = conversation.Add([Seen(own, (Banco, 0.98f))], english: false)!;

        again.Signs[0].Options[0].Gloss.Should().Be("PIX");
    }

    [Fact]
    public void Choose_ChangingTheAnswerForgetsTheWrongOne()
    {
        float[] own = Direction(1);
        Via1SignRun run = _conversation.Add([Seen(own, (Banco, 0.6f))], english: false)!;
        _conversation.Choose(run.Signs[0].Id, "PIX", english: false);
        _conversation.Choose(run.Signs[0].Id, "ÁGUA", english: false);
        _conversation.EndMessage();

        Via1SignRun again = _conversation.Add([Seen(own, (Banco, 0.6f))], english: false)!;

        again.Signs[0].Chosen!.Gloss.Should().Be("ÁGUA");
    }

    [Fact]
    public void Choose_IgnoresWhatIsNotThereAnyMore()
    {
        Via1SignRun run = _conversation.Add([Seen((Banco, 0.6f))], english: false)!;

        _conversation.Choose(run.Signs[0].Id + 1, "PIX", english: false).Should().BeNull();
        _conversation.Choose(run.Signs[0].Id, "NAVE", english: false).Should().BeNull();
        _conversation.EndMessage();
        _conversation.Choose(run.Signs[0].Id, "PIX", english: false).Should().BeNull();
    }

    [Fact]
    public void Remove_TakesTheSignOutOfTheSentence()
    {
        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Seen((Querer, 0.9f)), Seen((Agua, 0.9f))], english: false)!;

        run = _conversation.Remove(run.Signs[2].Id, english: false)!;

        run.Signs.Should().HaveCount(2);
        run.Text.Should().Be("Eu quero.");
    }

    [Fact]
    public void EndRun_StartsAnotherPartOfTheMessageButKeepsTheQuestions()
    {
        Via1SignRun first = _conversation.Add([Seen((Banco, 0.6f), (Pix, 0.6f))], english: false)!;
        _conversation.EndRun();
        Via1SignRun second = _conversation.Add([Seen((Eu, 0.9f))], english: false)!;

        second.Id.Should().NotBe(first.Id);
        second.Signs.Should().ContainSingle();
        _conversation.Choose(first.Signs[0].Id, "PIX", english: false)!.Id.Should().Be(first.Id);
    }

    [Fact]
    public void Text_InEnglishPutsTheWordsSideBySide()
    {
        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Seen((Querer, 0.9f)), Seen((Agua, 0.9f))], english: true)!;

        run.Text.Should().Be("I want water");
        run.Signs[2].Chosen!.Text.Should().Be("Water");
    }

    /// <summary>"Banco (assento)" helps to choose. In the sentence it would be strange.</summary>
    [Theory]
    [InlineData(false, "Eu quero banco.", "Banco (assento)")]
    [InlineData(true, "I want bench", "Bench (seat)")]
    public void Text_LeavesOutTheNoteThatTellsTwoSignsApart(bool english, string text, string option)
    {
        LibrasSignConversation conversation = new(ReaderOf(
            new("EU", "eu", "I", People: 5), new("QUERER", "querer", "want", People: 2),
            new("BANCO&ASSENTO", "banco (assento)", "bench (seat)", People: 9), new("BANCO", "banco", "bank"), new("PIX", "Pix", "Pix")));

        Via1SignRun run = conversation.Add([Seen((Eu, 0.9f)), Seen((Querer, 0.9f)), Seen((Agua, 0.9f))], english)!;

        run.Text.Should().Be(text);
        run.Signs[2].Chosen!.Text.Should().Be(option);
    }

    [Fact]
    public void Add_OffersTheWordsClosestToWhatWasSpelled()
    {
        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Spelled("GABRIL", "Gabriel", "Gabriela")], english: false)!;

        run.Signs[1].Spelled.Should().Be("GABRIL");
        run.Signs[1].Chosen.Should().BeNull();
        run.Signs[1].Options.Select(static o => (o.Gloss, o.Text, o.Spelled)).Should().Equal(
            ("G-A-B-R-I-E-L", "Gabriel", true), ("G-A-B-R-I-E-L-A", "Gabriela", true), ("G-A-B-R-I-L", "Gabril", true));
        run.Signs[0].Spelled.Should().BeNull();
        run.Text.Should().Be("Eu.");
    }

    [Fact]
    public void Add_ASpelledWordThatIsASignOfTheListIsThatSign()
    {
        Via1SignRun run = _conversation.Add([Spelled("PIX", "Pix", "Pio")], english: true)!;

        run.Signs[0].Options.Select(static o => (o.Gloss, o.Spelled)).Should().Equal(("PIX", false), ("P-I-O", true));
        run = _conversation.Choose(run.Signs[0].Id, "PIX", english: true)!;
        run.Signs[0].Chosen!.Gloss.Should().Be("PIX");
    }

    [Fact]
    public void ChooseWord_PutsTheWordInTheSentenceAsItWasWritten()
    {
        Via1SignRun run = _conversation.Add([Spelled("GABRIL", "Gabriel")], english: false)!;

        run = _conversation.ChooseWord(run.Signs[0].Id, " Gabriel  da Silva ", english: false)!;

        run.Signs[0].Chosen.Should().Be(
            new Via1SignSuggestion { Gloss = "G-A-B-R-I-E-L D-A S-I-L-V-A", Text = "Gabriel da Silva", Spelled = true });
        run.Signs[0].Automatic.Should().BeFalse();
        run.Text.Should().Be("Gabriel da Silva.");
    }

    [Fact]
    public void ChooseWord_AnswersForASignTheSiteDidNotRead()
    {
        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Seen((Banco, 0.6f), (Pix, 0.6f))], english: false)!;

        run = _conversation.ChooseWord(run.Signs[1].Id, "Ana", english: false)!;

        run.Signs[1].Chosen!.Text.Should().Be("Ana");
        run.Signs[1].Options.Should().NotBeEmpty("the person can still change it");
        run = _conversation.Choose(run.Signs[1].Id, "BANCO", english: false)!;
        run.Signs[1].Chosen!.Gloss.Should().Be("BANCO");
    }

    [Theory]
    [InlineData("Jose\u0301", "José")] // as some keyboards write it
    [InlineData("O'Hara", "O'Hara")]
    [InlineData("Wi-Fi", "Wi-Fi")]
    public void ChooseWord_KeepsAccentsAndMarks(string word, string text)
    {
        Via1SignRun run = _conversation.Add([Spelled("ANA", "Ana")], english: false)!;

        _conversation.ChooseWord(run.Signs[0].Id, word, english: false)!.Signs[0].Chosen!.Text.Should().Be(text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uD800")]
    [InlineData("   ")]
    [InlineData("--")]
    [InlineData("<b>Ana</b>")]
    [InlineData("Ana\u202Eanhoj")]
    [InlineData("Abcdefghijklmnopqrstuvwxyz abcdefghijklmnopqrstuvwxyz")]
    public void ChooseWord_TakesOnlySomethingThatCanBeSpelled(string word)
    {
        Via1SignRun run = _conversation.Add([Spelled("ANA", "Ana")], english: false)!;

        _conversation.ChooseWord(run.Signs[0].Id, word, english: false).Should().BeNull();
        _conversation.ChooseWord(run.Signs[0].Id + 1, "Ana", english: false).Should().BeNull();
    }

    [Fact]
    public void ChooseWord_IsNotAnExampleOfASign()
    {
        float[] own = Direction(1);
        Via1SignRun run = _conversation.Add([Seen(own, (Banco, 0.6f))], english: false)!;
        _conversation.Choose(run.Signs[0].Id, "PIX", english: false);
        _conversation.ChooseWord(run.Signs[0].Id, "Ana", english: false);
        _conversation.EndMessage();

        Via1SignRun again = _conversation.Add([Seen(own, (Banco, 0.6f))], english: false)!;

        again.Signs[0].Chosen.Should().BeNull();
        again.Signs[0].Options[0].Gloss.Should().NotBe("PIX");
    }

    [Fact]
    public void Add_ASpelledWordSaysNothingAboutTheSignsAroundIt()
    {
        SeenSign unclear = Seen((Querer, 0.62f), (Banco, 0.6f));

        Via1SignRun run = _conversation.Add([Seen((Eu, 0.9f)), Spelled("ANA", "Ana"), unclear], english: false)!;

        run.Signs[2].Chosen.Should().BeNull("EU does not come right before it any more");
        run.Signs[2].Options.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("agua", "ÁGUA")]
    [InlineData(" Ág", "ÁGUA")]
    [InlineData("P", "PIX")]
    public void Find_StartsWithWhatWasTypedWithOrWithoutAccents(string typed, string gloss) =>
        _reader.Find(typed, english: false).Should().ContainSingle().Which.Gloss.Should().Be(gloss);

    /// <summary>The names are only there for how common each one is: ÁGUA more than BANCO.</summary>
    [Theory]
    [InlineData("banco", "BANCO BANCO&ASSENTO ÁGUA")]
    [InlineData("assento", "BANCO&ASSENTO")]
    [InlineData("Banco (assento)", "BANCO&ASSENTO")]
    public void Find_GivesEverySenseOfTheWordBeforeLongerTexts(string typed, string glosses) =>
        ReaderOf(
            new("ÁGUA", "banco de dados", "database"), new("BANCO&ASSENTO", "banco (assento)", "bench"), new("BANCO", "banco", "bank"))
            .Find(typed, english: false).Select(static found => found.Gloss).Should().Equal(glosses.Split(' '));

    [Fact]
    public void Find_GivesNothingForNothing()
    {
        _reader.Find("  ", english: false).Should().BeEmpty();
        _reader.Find("zebra", english: false).Should().BeEmpty();
    }

    private LibrasSignReader ReaderOf(params LibrasKnownSign[] signs) => new(
        new LibrasSignMatcher(FixturePath("tiny-libras-signs.onnx")) { Settings = _matcher.Settings with { Signs = signs } },
        context: LibrasSignContext.Load(_path));

    /// <summary>Unlike any other direction, so only the same one is close to it.</summary>
    private static float[] Direction(int place)
    {
        float[] direction = new float[64];
        direction[place] = 1;
        return direction;
    }

    private int _others = 10;

    private SeenSign Seen(params (int Sign, float Similarity)[] close) => Seen(Direction(_others++), close);

    private SeenSign Spelled(string letters, params string[] words) =>
        Seen((Banco, 0.6f)) with { Spelled = new SpelledWord(letters, 0, 0, words) };

    private static SeenSign Seen(float[] direction, params (int Sign, float Similarity)[] close)
    {
        float[] similarity = [0.2f, 0.2f, 0.2f, 0.2f, 0.2f];
        foreach ((int sign, float value) in close)
        {
            similarity[sign] = value;
        }

        return new SeenSign(similarity, direction);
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
}
