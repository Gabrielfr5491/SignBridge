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

    /// <summary>In the place of a sign: a word that was spelled, which says nothing about the signs around it.</summary>
    internal const int Word = -2;

    private const int MostFound = 12;
    private const int MostJoined = 3; // pieces that may be one sign
    private const int Around = 4; // frames: a piece whose middle is this close to a spelled word is part of it

    /// <summary>
    /// How much more a movement looks like a sign that the sentence model also saw there. Measured with people that neither
    /// model was trained with: see "Os dois modelos juntos" in docs/ml/libras-signs.md.
    /// </summary>
    private const float AlsoRead = 0.2f;

    private readonly LibrasSignMatcher _matcher;
    private readonly LibrasSignSplitter? _splitter;
    private readonly LibrasSignContext? _context;
    private readonly LibrasLetterReader? _letters;
    private readonly Dictionary<string, int> _signs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _plainSigns = new(StringComparer.Ordinal); // by their names, without accents
    private readonly Dictionary<string, int> _texts = new(StringComparer.Ordinal); // Portuguese, as written in a sentence
    private readonly Dictionary<string, string> _words = new(StringComparer.Ordinal); // by their letters, without accents
    private readonly int[] _contextIds;
    private readonly (string Word, string Text)[] _searchable; // Portuguese, without accents: without its note and all of it

    /// <param name="splitter">Without it, everything between raising and lowering the hands is one sign.</param>
    /// <param name="context">Without it, only what a sign looks like counts.</param>
    /// <param name="letters">Without it, a word that is spelled is taken for signs. It needs the splitter.</param>
    public LibrasSignReader(
        LibrasSignMatcher matcher, LibrasSignSplitter? splitter = null, LibrasSignContext? context = null,
        LibrasLetterReader? letters = null)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        _matcher = matcher;
        _splitter = splitter;
        _context = context;
        _letters = letters;
        foreach (LibrasSpelledText word in letters?.Settings.Words ?? [])
        {
            _words.TryAdd(SpelledText.Letters(word.Text), word.Text);
        }

        IReadOnlyList<LibrasKnownSign> signs = matcher.Settings.Signs;
        for (int i = 0; i < signs.Count; i++)
        {
            _signs[signs[i].Gloss] = i;
            _plainSigns.TryAdd(WithoutAccents(signs[i].Gloss), i);
            _texts.TryAdd(signs[i].Pt, i);
        }

        _contextIds = [.. signs.Select(s => context?.Find(s.Gloss) ?? LibrasSignContext.Unknown)];
        _searchable = [.. signs.Select(static s => (WithoutAccents(LibrasWord.WithoutNote(s.Pt)), Searched(s.Pt)))];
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
            List<Part> parts = Arrange(_splitter.Split(frames), _letters?.Read(frames) ?? []);
            if (!unread.Ended && parts.Count > 0)
            {
                // Nobody makes one sign for half of a window, and always reading that much keeps the server from doing it often.
                used = Math.Max(frames.Count / 2, parts[^1].First - _splitter.Settings.Margin);
                parts.RemoveAt(parts.Count - 1);
            }

            signs = ReadParts(unread, parts, _splitter);
        }

        Listen(unread, used, signs);
        return [.. signs.Where(sign => sign.Spelled is not null || sign.Similarity.Max() >= Settings.MinSimilarity)];
    }

    /// <summary>
    /// What was signed, in order: spelled words, and the pieces of the signs around them. The splitter also cuts the words,
    /// and those pieces are left out.
    /// </summary>
    public static List<Part> Arrange(IReadOnlyList<(int First, int Last)> pieces, IReadOnlyList<SpelledWord> words) =>
    [
        .. pieces
            .Where(piece => !words.Any(word => IsPartOf(piece, word)))
            .Select(static piece => new Part(piece.First, piece.Last))
            .Concat(words.Select(static word => new Part(word.First, word.Last, word)))
            .OrderBy(static part => part.First),
    ];

    /// <summary>The first answer takes five times longer than the next ones, so it is given before anyone signs.</summary>
    public void WarmUp()
    {
        float[][] frames = [.. Enumerable.Range(0, Settings.Moments).Select(static _ => new float[SignFeatureLayout.FeaturesPerFrame])];
        _splitter?.Split(frames);
        _letters?.Read(frames);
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

    /// <summary>Each sign that the sentence model saw counts for the movement closest to where that sign ended.</summary>
    private void Listen(UnreadSigns unread, int used, IReadOnlyList<SeenSign> signs)
    {
        foreach (RecognizedSentence hint in unread.OneSign)
        {
            long end = hint.EndTimestampMs;
            if (signs.Count > 0 && (unread.Ended || end < unread.TimeOf(used))
                && (_signs.TryGetValue(hint.Gloss, out int sign) || _plainSigns.TryGetValue(WithoutAccents(hint.Gloss), out sign)))
            {
                signs.MinBy(seen => Math.Max(seen.FromMs - end, end - seen.ToMs))!.Similarity[sign] += AlsoRead;
            }
        }
    }

    private static bool IsPartOf((int First, int Last) piece, SpelledWord word)
    {
        double middle = (piece.First + piece.Last) / 2.0;
        return middle >= word.First - Around && middle <= word.Last + Around;
    }

    private List<SeenSign> ReadParts(UnreadSigns unread, List<Part> parts, LibrasSignSplitter splitter)
    {
        List<SeenSign> signs = [];
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Word is { } word)
            {
                // Also compared with the signs, because the person may say that it was one.
                signs.Add(_matcher.Compare([splitter.Cut(unread.Frames, word.First, word.Last)])[0] with
                {
                    FromMs = unread.TimeOf(word.First),
                    ToMs = unread.TimeOf(word.Last),
                    Spelled = word,
                });
                continue;
            }

            int next = parts.FindIndex(i, static part => part.Word is not null);
            List<Part> pieces = parts.GetRange(i, (next < 0 ? parts.Count : next) - i);
            signs.AddRange(ReadPieces(unread, pieces, splitter));
            i += pieces.Count - 1;
        }

        return signs;
    }

    private List<SeenSign> ReadPieces(UnreadSigns unread, List<Part> pieces, LibrasSignSplitter splitter)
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

    /// <summary>
    /// Every sign for the word that was typed, then those whose Portuguese text starts with it, then those with another word
    /// that does.
    /// </summary>
    public IReadOnlyList<Via1SignSuggestion> Find(string typed, bool english)
    {
        string wanted = Searched(typed.Trim());
        if (wanted.Length == 0)
        {
            return [];
        }

        return [.. _searchable
            .Select((known, sign) => (sign, known.Text, Place: Place(known.Word, known.Text, wanted)))
            .Where(static found => found.Place < 3)
            .OrderBy(static found => found.Place)
            .ThenByDescending(found => Common(found.sign))
            .ThenBy(static found => found.Text.Length)
            .Take(MostFound)
            .Select(found => Suggestion(found.sign, english))];
    }

    internal bool TryFindSign(string gloss, out int sign) => _signs.TryGetValue(gloss, out sign);

    internal LibrasKnownSign Sign(int sign) => Settings.Signs[sign];

    /// <summary>What a spelled word may be. A word with a sign of its own, as CPF has, is that sign.</summary>
    internal IReadOnlyList<Via1SignSuggestion> Suggestions(SpelledWord word, bool english) =>
        [.. SpelledText.Readings(word).Select(text =>
            _texts.TryGetValue(text, out int sign) ? Suggestion(sign, english) : SpelledText.Of(text))];

    /// <summary>
    /// The word a person typed, or null when nobody can spell it. In a hurry "jose" is how people type "José", unless they
    /// took the time for a capital letter.
    /// </summary>
    internal Via1SignSuggestion? WordTyped(string typed) => SpelledText.Read(typed) is { } text
        ? SpelledText.Of(text.Any(char.IsUpper) ? text : _words.GetValueOrDefault(SpelledText.Letters(text), text))
        : null;

    internal Via1SignSuggestion Suggestion(int sign, bool english)
    {
        LibrasKnownSign known = Settings.Signs[sign];
        return new Via1SignSuggestion { Gloss = known.Gloss, Text = Capitalized(english ? known.En : known.Pt) };
    }

    /// <summary>Probability of a sign right after another one or, for <see cref="Start"/>, at the start of a sentence.</summary>
    internal double Follow(int sign, int next) => _context?.Follow(ContextId(sign), ContextId(next)) ?? 1;

    internal static string Capitalized(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.GetCultureInfo("pt-BR")) + text[1..];

    private int ContextId(int sign) => sign switch
    {
        Start => _context!.Edge,
        Word => LibrasSignContext.Unknown,
        _ => _contextIds[sign],
    };

    private double Common(int sign) => _context?.Follow(LibrasSignContext.Unknown, _contextIds[sign]) ?? 0;

    private static string Searched(string text) => WithoutAccents(text).Replace("(", "").Replace(")", "");

    private static int Place(string word, string text, string wanted) =>
        word == wanted || text == wanted ? 0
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

/// <summary>A piece of a sign, or a whole word that was spelled.</summary>
public sealed record Part(int First, int Last, SpelledWord? Word = null);
