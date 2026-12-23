using System.Collections.Frozen;
using System.IO.Compression;
using System.Text.Json;

namespace SignBridge.Nlp;

/// <summary>
/// How often each Libras sign follows another in translated sentences (<c>tools/count_sign_pairs.py</c>). To the camera
/// many signs look alike, and what was said before and after tells most of them apart.
/// </summary>
public sealed class LibrasSignContext
{
    public const string FileName = "libras-context.json.gz";

    /// <summary>In the place of a sign: nothing is known about it, so only how common the other one is counts.</summary>
    public const int Unknown = -1;

    private const double Unseen = 0.3; // what a sign that never appears counts as
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Counts _counts;
    private readonly FrozenDictionary<string, int> _ids;
    private readonly double _total;

    private LibrasSignContext(Counts counts)
    {
        int rows = counts.Signs.Count + 1;
        if (counts.Times.Length != rows || counts.Totals.Length != rows || counts.Kinds.Length != rows
            || counts.Starts.Length != rows + 1 || counts.Starts[^1] != counts.Next.Length
            || counts.Next.Length != counts.Pairs.Length)
        {
            throw new InvalidDataException("The sign pairs do not match the list of signs.");
        }

        _counts = counts;
        _ids = counts.Signs.Select(static (gloss, id) => (gloss, id))
            .ToFrozenDictionary(static s => s.gloss, static s => s.id, StringComparer.Ordinal);
        _total = counts.Times.Sum(static times => times + Unseen);
    }

    /// <summary>The place before the first sign of a sentence and after the last one.</summary>
    public int Edge => _counts.Signs.Count;

    public string Version => _counts.Version;

    public static LibrasSignContext Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using FileStream file = File.OpenRead(path);
        using GZipStream json = new(file, CompressionMode.Decompress);
        return new LibrasSignContext(JsonSerializer.Deserialize<Counts>(json, JsonOptions)
            ?? throw new InvalidDataException("The file has no sign pairs."));
    }

    public int Find(string gloss) => _ids.GetValueOrDefault(gloss, Unknown);

    /// <summary>
    /// Probability of <paramref name="next"/> right after <paramref name="sign"/>. A pair that was never seen falls
    /// back to how common the second sign is (Witten-Bell).
    /// </summary>
    public double Follow(int sign, int next)
    {
        double common = ((next == Unknown ? 0 : _counts.Times[next]) + Unseen) / _total;
        if (sign == Unknown || _counts.Totals[sign] == 0)
        {
            return common;
        }

        int first = _counts.Starts[sign];
        int found = Array.BinarySearch(_counts.Next, first, _counts.Starts[sign + 1] - first, next);
        double times = found < 0 ? 0 : _counts.Pairs[found];
        double kinds = _counts.Kinds[sign];
        return (times + (kinds * common)) / (_counts.Totals[sign] + kinds);
    }

    /// <param name="Times">How often each sign appears. The last value of this and of the next three is <see cref="Edge"/>.</param>
    /// <param name="Totals">How many signs were seen after each one, listed or not.</param>
    /// <param name="Kinds">How many different ones.</param>
    /// <param name="Starts">Where the pairs of each sign start in <paramref name="Next"/>, which is in order.</param>
    /// <param name="Pairs">How often each pair of <paramref name="Next"/> appears.</param>
    private sealed record Counts(
        string Version, IReadOnlyList<string> Signs, int[] Times, int[] Totals, int[] Kinds, int[] Starts, int[] Next, int[] Pairs);
}
