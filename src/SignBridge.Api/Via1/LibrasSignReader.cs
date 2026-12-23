using System.Globalization;
using System.Text;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Api.Via1;

/// <summary>
/// Everything the server knows about the signs no sentence covers: where each one starts and ends, what it looks like
/// and which ones usually come together. Shared by all connections; what one person signs is in
/// <see cref="LibrasSignConversation"/>.
/// </summary>
public sealed class LibrasSignReader
{
    /// <summary>In the place of a sign: the start of a sentence.</summary>
    internal const int Start = -1;

    private const int MostFound = 12;
    private const int MostJoined = 3; // pieces that may be one sign
    private readonly LibrasSignMatcher _matcher;
    private readonly LibrasSignSplitter? _splitter;
    private readonly LibrasSignContext? _context;
    private readonly Dictionary<string, int> _signs = new(StringComparer.Ordinal);
    private readonly int[] _contextIds;
    private readonly string[] _searchable; // Portuguese texts without accents

    /// <param name="splitter">Without it, everything between raising and lowering the hands is one sign.</param>
    /// <param name="context">Without it, only what a sign looks like counts.</param>
    public LibrasSignReader(LibrasSignMatcher matcher, LibrasSignSplitter? splitter = null, LibrasSignContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        _matcher = matcher;
        _splitter = splitter;
        _context = context;
        IReadOnlyList<LibrasKnownSign> signs = matcher.Settings.Signs;
        for (int i = 0; i < signs.Count; i++)
        {
            _signs[signs[i].Gloss] = i;
        }

        _contextIds = [.. signs.Select(s => context?.Find(s.Gloss) ?? LibrasSignContext.Unknown)];
        _searchable = [.. signs.Select(static s => WithoutAccents(s.Pt))];
    }

    public LibrasSignSettings Settings => _matcher.Settings;

    /// <summary>Compares each sign the person made with the whole list.</summary>
    /// <param name="used">Frames read: all of them, unless the person goes on and the last sign may not be over.</param>
    public IReadOnlyList<SeenSign> Read(UnreadSigns unread, out int used)
    {
        ArgumentNullException.ThrowIfNull(unread);
        IReadOnlyList<float[]> frames = unread.Frames;
        used = frames.Count;
        IReadOnlyList<SeenSign> signs;
        if (_splitter is null)
        {
            signs = [.. _matcher.Compare(frames.Count >= Settings.Shortest && frames.Count <= Settings.Longest ? [frames] : [])
                .Select(sign => sign with { FromMs = unread.TimeOf(0), ToMs = unread.TimeOf(frames.Count - 1) })];
        }
        else
        {
            IReadOnlyList<(int First, int Last)> pieces = _splitter.Split(frames);
            if (!unread.Ended && pieces.Count > 0)
            {
                // Nobody makes one sign for half of a window, and always reading that much keeps the server from doing it often.
                used = Math.Max(frames.Count / 2, pieces[^1].First - _splitter.Settings.Margin);
                pieces = [.. pieces.Take(pieces.Count - 1)];
            }

            signs = ReadPieces(unread, pieces, _splitter);
        }

        return [.. signs.Where(sign => sign.Similarity.Max() >= Settings.MinSimilarity)];
    }

    /// <summary>The first answer takes five times longer than the next ones, so it is given before anyone signs.</summary>
    public void WarmUp()
    {
        float[][] frames = [.. Enumerable.Range(0, Settings.Moments).Select(static _ => new float[SignFeatureLayout.FeaturesPerFrame])];
        _splitter?.Split(frames);
        new LibrasSignConversation(this).Add(_matcher.Compare([frames]), english: false);
    }

    /// <summary>
    /// Which neighbouring pieces are one sign: together they look more like a sign of the list than each of them does,
    /// on average. Same rule as <c>join</c> in tools/sign_splitter.py.
    /// </summary>
    /// <param name="likeness">Similarity of the pieces from the first to the last one, as one sign, with the closest sign.</param>
    /// <returns>First and last piece of each sign.</returns>
    public static IReadOnlyList<(int First, int Last)> Join(int pieces, Func<int, int, double> likeness)
    {
        double[] best = new double[pieces + 1];
        int[] starts = new int[pieces];
        for (int last = 0; last < pieces; last++)
        {
            best[last + 1] = double.NegativeInfinity;
            for (int first = last; first >= Math.Max(0, last - MostJoined + 1); first--)
            {
                double value = best[first] + ((last - first + 1) * likeness(first, last));
                if (value > best[last + 1])
                {
                    best[last + 1] = value;
                    starts[last] = first;
                }
            }
        }

        List<(int First, int Last)> signs = [];
        for (int last = pieces - 1; last >= 0; last = starts[last] - 1)
        {
            signs.Insert(0, (starts[last], last));
        }

        return signs;
    }

    private List<SeenSign> ReadPieces(
        UnreadSigns unread, IReadOnlyList<(int First, int Last)> pieces, LibrasSignSplitter splitter)
    {
        List<(int First, int Last)> spans = [.. Enumerable.Range(0, pieces.Count).SelectMany(first =>
            Enumerable.Range(first, Math.Min(MostJoined, pieces.Count - first)).Select(last => (first, last)))];
        IReadOnlyList<SeenSign> seen = _matcher.Compare(
            [.. spans.Select(span => splitter.Cut(unread.Frames, pieces[span.First].First, pieces[span.Last].Last))]);
        Dictionary<(int First, int Last), SeenSign> of = spans.Zip(seen).ToDictionary(static s => s.First, static s => s.Second);
        return [.. Join(pieces.Count, (first, last) => of[(first, last)].Similarity.Max()).Select(sign => of[sign] with
        {
            FromMs = unread.TimeOf(pieces[sign.First].First),
            ToMs = unread.TimeOf(pieces[sign.Last].Last),
        })];
    }

    /// <summary>Signs whose Portuguese text starts with what was typed, then those with a word that does.</summary>
    public IReadOnlyList<Via1SignSuggestion> Find(string typed, bool english)
    {
        string wanted = WithoutAccents(typed.Trim());
        if (wanted.Length == 0)
        {
            return [];
        }

        return [.. _searchable
            .Select((text, sign) => (sign, text, place: Place(text, wanted)))
            .Where(static found => found.place < 3)
            .OrderBy(static found => found.place)
            .ThenByDescending(found => Common(found.sign))
            .ThenBy(static found => found.text.Length)
            .Take(MostFound)
            .Select(found => Suggestion(found.sign, english))];
    }

    internal bool TryFindSign(string gloss, out int sign) => _signs.TryGetValue(gloss, out sign);

    internal LibrasKnownSign Sign(int sign) => Settings.Signs[sign];

    internal Via1SignSuggestion Suggestion(int sign, bool english)
    {
        LibrasKnownSign known = Settings.Signs[sign];
        return new Via1SignSuggestion { Gloss = known.Gloss, Text = Capitalized(english ? known.En : known.Pt) };
    }

    /// <summary>Probability of a sign right after another one or, for <see cref="Start"/>, at the start of a sentence.</summary>
    internal double Follow(int sign, int next) =>
        _context?.Follow(sign == Start ? _context.Edge : _contextIds[sign], _contextIds[next]) ?? 1;

    internal static string Capitalized(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.GetCultureInfo("pt-BR")) + text[1..];

    private double Common(int sign) => _context?.Follow(LibrasSignContext.Unknown, _contextIds[sign]) ?? 0;

    private static int Place(string text, string wanted) =>
        text == wanted ? 0
        : text.StartsWith(wanted, StringComparison.Ordinal) ? 1
        : text.Contains(' ' + wanted, StringComparison.Ordinal) ? 2
        : 3;

    private static string WithoutAccents(string text)
    {
        StringBuilder plain = new(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(char.ToLowerInvariant(c));
            }
        }

        return plain.ToString();
    }
}
