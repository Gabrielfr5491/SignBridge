using System.IO.Compression;
using System.Text;
using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class LibrasSignContextTests : IDisposable
{
    // "EU QUERER ÁGUA" three times, "EU QUERER BANCO" once and "BANCO" once. One more sign, not listed, followed QUERER.
    private const string Counts = """
        {"version":"t","signs":["EU","QUERER","ÁGUA","BANCO"],"times":[4,4,3,2,5],"totals":[4,5,3,2,5],"kinds":[1,3,1,1,2],
         "starts":[0,1,3,4,5,7],"next":[1,2,3,4,4,0,3],"pairs":[4,3,1,3,2,4,1]}
        """;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json.gz");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Follow_PrefersWhatWasSeenTogether()
    {
        LibrasSignContext context = Load(Counts);
        int want = context.Find("QUERER");
        int water = context.Find("ÁGUA");
        int bank = context.Find("BANCO");

        context.Follow(want, water).Should().BeGreaterThan(context.Follow(want, bank));
        context.Follow(context.Edge, context.Find("EU")).Should().BeGreaterThan(context.Follow(context.Edge, bank));
        context.Follow(bank, context.Edge).Should().BeGreaterThan(context.Follow(want, context.Edge));
    }

    [Fact]
    public void Follow_NeverRulesOutAPairItDidNotSee()
    {
        LibrasSignContext context = Load(Counts);

        context.Follow(context.Find("ÁGUA"), context.Find("EU")).Should().BeInRange(0.01, 0.2);
        context.Follow(context.Find("EU"), LibrasSignContext.Unknown).Should().BeInRange(0.001, 0.1);
    }

    [Fact]
    public void Follow_GoesByHowCommonTheSignIsWhenTheOtherWasNotUnderstood()
    {
        LibrasSignContext context = Load(Counts);

        context.Follow(LibrasSignContext.Unknown, context.Find("EU"))
            .Should().BeGreaterThan(context.Follow(LibrasSignContext.Unknown, context.Find("BANCO")));
    }

    [Fact]
    public void Follow_AddsUpToOne()
    {
        LibrasSignContext context = Load(Counts);

        double listed = Enumerable.Range(0, context.Edge + 1).Sum(next => context.Follow(context.Find("EU"), next));

        listed.Should().BeApproximately(1, 1e-9);
    }

    [Fact]
    public void Find_KnowsOnlyListedSigns() =>
        Load(Counts).Find("NAVE").Should().Be(LibrasSignContext.Unknown);

    [Fact]
    public void Load_RefusesCountsThatDoNotMatch()
    {
        Action load = () => Load(Counts.Replace("\"times\":[4,", "\"times\":[", StringComparison.Ordinal));

        load.Should().Throw<InvalidDataException>();
    }

    private LibrasSignContext Load(string json)
    {
        using (GZipStream file = new(File.Create(_path), CompressionLevel.Fastest))
        {
            file.Write(Encoding.UTF8.GetBytes(json));
        }

        return LibrasSignContext.Load(_path);
    }
}
