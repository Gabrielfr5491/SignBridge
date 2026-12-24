namespace SignBridge.Nlp;

/// <summary>
/// Chooses how each beginning of a translation goes on, among the picks that the network proposes. No sign comes twice, and
/// the parts of the sentence stay apart: one that denies something comes after the ones before it, and is over when a later one
/// starts. In "não toque, está quente", the "no" is about touching. Same rules as <c>tools/libras_translation/translate.py</c>.
/// </summary>
/// <remarks>A pick is <c>place * Slots + slot</c>, and the last one of all ends the translation.</remarks>
internal sealed class LibrasSearch
{
    private const int Slots = LibrasSignChoices.Slots;
    private const int Beam = 3;
    private const int WiderBeam = 8; // for the search that insists: with 3, what has to be said often comes too late
    private const double LengthPenalty = 0.7;
    private const double Insistence = 4; // what it costs to go past something that has to be said
    private const int Anywhere = int.MaxValue; // the part of what comes from no word

    private readonly WordChoices[] _places;
    private readonly int[] _parts; // the part of the sentence that each place is in
    private readonly bool[] _denies; // whether the sign of each pick denies something
    private readonly Need[] _needs;

    /// <param name="musts">Without one of these, there is no translation.</param>
    /// <param name="shoulds">Without one of these, there may be a better translation.</param>
    public LibrasSearch(
        IReadOnlyList<string> tokens, WordChoices[] places, IEnumerable<HashSet<int>> musts, IEnumerable<HashSet<int>> shoulds)
    {
        _places = places;
        End = places.Length * Slots;
        _parts = new int[places.Length + 1];
        Array.Fill(_parts, Anywhere);
        IReadOnlyList<(int First, int End)> parts = SentenceParts.Of([.. tokens.Select(static token => token.ToLowerInvariant())]);
        for (int part = 0; part < parts.Count; part++)
        {
            Array.Fill(_parts, part, parts[part].First + 1, parts[part].End - parts[part].First);
        }

        _denies = new bool[End + 1];
        for (int place = 0; place < places.Length; place++)
        {
            for (int slot = 0; slot < places[place].Signs.Count; slot++)
            {
                _denies[(place * Slots) + slot] = places[place].Signs[slot].Sign.Denies;
            }
        }

        _needs = [.. musts.Select(picks => NeedOf(picks, isMust: true)), .. shoulds.Select(picks => NeedOf(picks, isMust: false))];
    }

    /// <summary>The pick that ends the translation.</summary>
    public int End { get; }

    /// <summary>The longest translation that is looked for.</summary>
    public int MostSigns => (int)((_places.Length - 1) * 1.3) + 3;

    public Hypothesis Start => new([], 0, Done: false, LastWord: 0, new long[_places.Length], new bool[_needs.Length]);

    /// <summary>How bad it is to leave out what the translation leaves out: losing one of the musts is worse than all the rest.</summary>
    public int LossOf(Hypothesis one) => _needs.Sum(need => one.Says(need) ? 0 : need.IsMust ? _needs.Length + 1 : 1);

    public bool KeepsTheMusts(Hypothesis one) => Array.TrueForAll(_needs, need => !need.IsMust || one.Says(need));

    /// <summary>The most likely first. Without the penalty, short translations would always win.</summary>
    public static IEnumerable<Hypothesis> InOrder(IEnumerable<Hypothesis> found) =>
        found.OrderByDescending(static one => one.Score / Math.Pow(one.Picks.Length + 1, LengthPenalty));

    /// <summary>The most likely beginnings, one pick longer.</summary>
    /// <param name="open">The ones of <paramref name="beam"/> that did not end.</param>
    /// <param name="scores">What the network gives to each pick, for each one of <paramref name="open"/>.</param>
    /// <param name="insists">Whether going past something that has to be said is expensive.</param>
    public List<Hypothesis> GoOn(List<Hypothesis> beam, List<Hypothesis> open, ReadOnlySpan<float> scores, bool insists)
    {
        int most = insists ? WiderBeam : Beam;
        List<(double Score, Hypothesis From, int Source, int Pick)> best = new(most + 1);
        foreach (Hypothesis done in beam.Where(static one => one.Done))
        {
            Keep(done.Score, done, 0, -1);
        }

        for (int i = 0; i < open.Count; i++)
        {
            Hypothesis one = open[i];
            double[] chances = ChancesOf(one, scores.Slice(i * (End + 1), End + 1), insists);
            for (int pick = 0; pick <= End; pick++)
            {
                Keep(one.Score + chances[pick], one, i, pick);
            }
        }

        return [.. best.Select(next => next.Pick < 0 ? next.From : Longer(next.From, next.Pick, next.Score, next.Source))];

        void Keep(double score, Hypothesis from, int source, int pick)
        {
            if (double.IsNegativeInfinity(score) || (best.Count == most && score <= best[^1].Score))
            {
                return;
            }

            int at = best.FindIndex(other => score > other.Score);
            best.Insert(at < 0 ? best.Count : at, (score, from, source, pick));
            if (best.Count > most)
            {
                best.RemoveAt(most);
            }
        }
    }

    /// <summary>The logarithm of the chance of each pick, minus what it costs.</summary>
    private double[] ChancesOf(Hypothesis one, ReadOnlySpan<float> scores, bool insists)
    {
        Need[] left = insists ? Array.FindAll(_needs, need => need.IsMust && !one.Says(need)) : [];
        double[] chances = new double[scores.Length];
        double highest = double.NegativeInfinity;
        for (int pick = 0; pick < scores.Length; pick++)
        {
            chances[pick] = IsClosed(one, pick, left) ? double.NegativeInfinity : scores[pick];
            highest = Math.Max(highest, chances[pick]);
        }

        if (double.IsNegativeInfinity(highest))
        {
            return chances;
        }

        double all = highest + Math.Log(chances.Sum(score => Math.Exp(score - highest)));
        for (int pick = 0; pick < chances.Length; pick++)
        {
            chances[pick] -= all + (insists ? Insistence * CostOf(one, pick) : 0);
        }

        return chances;
    }

    /// <summary>Whether that pick cannot come now: it was said, it is too late for it, or it makes it too late for a must.</summary>
    private bool IsClosed(Hypothesis one, int pick, Need[] left)
    {
        int part = _parts[pick / Slots];
        if (Array.IndexOf(one.Picks, pick) >= 0 || (one.Latest > part && (_denies[pick] || one.Denied >= part)))
        {
            return true;
        }

        if (left.Length == 0)
        {
            return false;
        }

        (int latest, int denied) = After(one, pick);
        return Array.Exists(left, need => !need.Picks.Contains(pick) && need.IsLateAfter(latest, denied));
    }

    /// <summary>
    /// Going past a word that has to be said, to a later one or to the end, costs. Saying it after all gives that back.
    /// </summary>
    private double CostOf(Hypothesis one, int pick)
    {
        double cost = 0;
        for (int i = 0; i < _needs.Length; i++)
        {
            if (one.Says(_needs[i]))
            {
                continue;
            }

            if (pick == End && _needs[i].IsMust)
            {
                return double.PositiveInfinity;
            }

            bool says = _needs[i].Picks.Contains(pick);
            cost += one.Paid[i] ? (says ? -1 : 0) : IsPassedBy(_needs[i], pick) ? 1 : 0;
        }

        return cost;
    }

    private static bool IsPassedBy(Need need, int pick) => pick / Slots > need.LastPlace && !need.Picks.Contains(pick);

    private Hypothesis Longer(Hypothesis one, int pick, double score, int source)
    {
        if (pick == End)
        {
            return one with { Score = score, Done = true };
        }

        int place = pick / Slots;
        long[] times = [.. one.Times];
        times[place]++;
        bool[] paid = [.. one.Paid.Select((was, i) => was || IsPassedBy(_needs[i], pick))];
        (int latest, int denied) = After(one, pick);
        return new Hypothesis([.. one.Picks, pick], score, false, place == 0 ? one.LastWord : place, times, paid, source, latest, denied);
    }

    /// <summary>The last part that said something, and the last one that denied something.</summary>
    private (int Latest, int Denied) After(Hypothesis one, int pick)
    {
        int part = _parts[pick / Slots];
        return part == Anywhere ? (one.Latest, one.Denied)
            : (Math.Max(one.Latest, part), _denies[pick] ? Math.Max(one.Denied, part) : one.Denied);
    }

    private Need NeedOf(HashSet<int> picks, bool isMust)
    {
        return new Need(picks, isMust, picks.Max() / Slots, LastPart(denies: true), LastPart(denies: false));

        int LastPart(bool denies) => picks.Where(pick => _denies[pick] == denies).Select(pick => _parts[pick / Slots]).DefaultIfEmpty(-1).Max();
    }
}

/// <summary>Something that has to be said: one of these picks says it.</summary>
/// <param name="IsMust">Without it there is no translation.</param>
/// <param name="LastPlace">The last word that can say it.</param>
/// <param name="LastNo">The last part of the sentence that can say it with a sign that denies, or -1.</param>
/// <param name="LastYes">The same with the other signs.</param>
internal sealed record Need(HashSet<int> Picks, bool IsMust, int LastPlace, int LastNo, int LastYes)
{
    /// <summary>Whether nothing can say it any more, once those parts said and denied something.</summary>
    public bool IsLateAfter(int latest, int denied) => latest > LastNo && latest > LastYes && denied >= LastYes;
}

/// <summary>The beginning of a translation.</summary>
/// <param name="Picks">Places of the picks, counted over all the slots of all the words.</param>
/// <param name="LastWord">The last place that gave a sign, other than "no word".</param>
/// <param name="Times">How many signs each place gave.</param>
/// <param name="Paid">Which needs it went past.</param>
/// <param name="Source">Which of the beginnings of the step before it goes on from.</param>
/// <param name="Latest">The last part of the sentence that said something, or -1.</param>
/// <param name="Denied">The last part that denied something, or -1.</param>
internal sealed record Hypothesis(
    int[] Picks, double Score, bool Done, int LastWord, long[] Times, bool[] Paid, int Source = 0, int Latest = -1, int Denied = -1)
{
    public bool Says(Need need) => Array.Exists(Picks, need.Picks.Contains);
}
