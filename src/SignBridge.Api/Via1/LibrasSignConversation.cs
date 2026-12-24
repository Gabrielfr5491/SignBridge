using System.Numerics.Tensors;
using MessagePack;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Api.Via1;

/// <summary>Signs made in a row: a part of the message being written.</summary>
[MessagePackObject]
public sealed record Via1SignRun
{
    [Key("id")]
    public required long Id { get; init; }

    /// <summary>The signs already decided, as a sentence.</summary>
    [Key("text")]
    public required string Text { get; init; }

    [Key("signs")]
    public required IReadOnlyList<Via1ReadSign> Signs { get; init; }
}

[MessagePackObject]
public sealed record Via1ReadSign
{
    [Key("id")]
    public required long Id { get; init; }

    /// <summary>Null while it is a question to the person.</summary>
    [Key("chosen")]
    public Via1SignSuggestion? Chosen { get; init; }

    /// <summary>There was so little doubt that nobody was asked. The person can still change it.</summary>
    [Key("automatic")]
    public bool Automatic { get; init; }

    /// <summary>The letters that were read, with mistakes, when it is not a sign but a word the person spelled.</summary>
    [Key("spelled")]
    public string? Spelled { get; init; }

    /// <summary>What it may be, the most likely first.</summary>
    [Key("options")]
    public required IReadOnlyList<Via1SignSuggestion> Options { get; init; }

    /// <summary>
    /// When it was made, in the clock of the camera. The browser finds the movement with it when the person wants to teach
    /// the sign to the site. The server does not keep the movement.
    /// </summary>
    [Key("from")]
    public long From { get; init; }

    [Key("to")]
    public long To { get; init; }
}

/// <summary>
/// What one person signed that no known sentence covered. Every sign has options, ordered by what it looked like and by
/// the signs around it, until it is decided. A sign the person confirms becomes an example of how that person makes it,
/// so the next time it is found much more often. Only numbers about the movement are kept, only in memory and only
/// while the person is connected. Not thread-safe: the caller holds the session lock.
/// </summary>
public sealed class LibrasSignConversation(LibrasSignReader reader)
{
    private const int Candidates = 120; // signs per place that take part in the search
    private const int MostExamples = 400;
    private const int MostRuns = 8;
    private const int MostSigns = 30; // in a row, before another run starts

    private readonly List<Example> _examples = [];
    private readonly List<Run> _runs = [];
    private bool _open; // the last run goes on
    private long _nextId;

    /// <summary>Adds what was just signed to the message. Null when there was nothing in it.</summary>
    public Via1SignRun? Add(IReadOnlyList<SeenSign> signs, bool english)
    {
        if (signs.Count == 0)
        {
            return null;
        }

        if (!_open || _runs[^1].Signs.Count + signs.Count > MostSigns)
        {
            _runs.Add(new Run(++_nextId));
            _open = true;
            if (_runs.Count > MostRuns)
            {
                _runs.RemoveAt(0);
            }
        }

        Run run = _runs[^1];
        foreach (SeenSign sign in signs)
        {
            Place place = new(++_nextId, sign);
            foreach (Example example in _examples)
            {
                Remember(example, place);
            }

            run.Signs.Add(place);
        }

        return Decide(run, english);
    }

    /// <summary>The person says which sign it was. Null when the sign or the name is not there any more.</summary>
    public Via1SignRun? Choose(long signId, string gloss, bool english)
    {
        if (Find(signId) is not (Run run, Place place) || !reader.TryFindSign(gloss, out int sign))
        {
            return null;
        }

        place.Chosen = sign;
        place.Word = null;
        place.Confirmed = place.Changed = true;
        _examples.RemoveAll(e => e.Place == signId);
        Example example = new(signId, sign, place.Direction);
        _examples.Add(example);
        if (_examples.Count > MostExamples)
        {
            _examples.RemoveAt(0);
        }

        foreach (Place other in _runs.SelectMany(static r => r.Signs))
        {
            Remember(example, other);
        }

        return Decide(run, english);
    }

    /// <summary>It was a word the person spelled. Null when the sign is not there any more or nobody could spell that.</summary>
    public Via1SignRun? ChooseWord(long signId, string word, bool english)
    {
        if (Find(signId) is not (Run run, Place place) || reader.WordTyped(word) is not { } spelled)
        {
            return null;
        }

        place.Chosen = null;
        place.Word = spelled;
        place.Confirmed = place.Changed = true;
        _examples.RemoveAll(e => e.Place == signId);
        return Decide(run, english);
    }

    /// <summary>It was not a sign.</summary>
    public Via1SignRun? Remove(long signId, bool english)
    {
        if (Find(signId) is not (Run run, Place place))
        {
            return null;
        }

        run.Signs.Remove(place);
        _examples.RemoveAll(e => e.Place == signId);
        return Decide(run, english);
    }

    /// <summary>Something else came into the message, so the next sign does not follow the last one.</summary>
    public void EndRun() => _open = false;

    /// <summary>The message was sent or erased. What the person taught stays for the next one.</summary>
    public void EndMessage()
    {
        _runs.Clear();
        _open = false;
    }

    private (Run Run, Place Place)? Find(long signId)
    {
        foreach (Run run in _runs)
        {
            if (run.Signs.Find(p => p.Id == signId) is { } place)
            {
                return (run, place);
            }
        }

        return null;
    }

    private void Remember(Example example, Place place)
    {
        float alike = TensorPrimitives.Dot<float>(example.Direction, place.Direction) + (float)reader.Settings.OwnExample;
        if (alike > place.Similarity[example.Sign])
        {
            place.Similarity[example.Sign] = alike;
            place.Changed = true;
        }
    }

    /// <summary>
    /// How likely each candidate of each place is, given the whole run (forward-backward), and what follows from it.
    /// </summary>
    private Via1SignRun Decide(Run run, bool english)
    {
        List<Place> places = run.Signs;
        int[] before = [LibrasSignReader.Start];
        double[] likely = [1];
        List<double[]> forward = [];
        foreach (Place place in places)
        {
            Prepare(place, before);
            double[] here = new double[place.Candidates.Length];
            for (int i = 0; i < before.Length; i++)
            {
                TensorPrimitives.MultiplyAdd(place.Follows[i], likely[i], here, here);
            }

            TensorPrimitives.Multiply(here, place.Looks, here);
            forward.Add(likely = OutOfOne(here));
            before = place.Candidates;
        }

        double[] later = [.. likely.Select(static _ => 1.0)]; // how well each candidate goes with what came after it
        for (int k = places.Count - 1; k >= 0; k--)
        {
            Place place = places[k];
            TensorPrimitives.Multiply(forward[k], later, forward[k]);
            Choose(place, OutOfOne(forward[k]));
            TensorPrimitives.Multiply(later, place.Looks, later);
            later = OutOfOne([.. place.Follows.Select(follows => TensorPrimitives.Dot<double>(follows, later))]);
        }

        return new Via1SignRun
        {
            Id = run.Id,
            Text = Compose(places, english),
            Signs = [.. places.Select(place => new Via1ReadSign
            {
                Id = place.Id,
                Chosen = place.Word ?? (place.Chosen is int chosen ? reader.Suggestion(chosen, english) : null),
                Automatic = place.Chosen is not null && !place.Confirmed,
                Spelled = place.Seen.Spelled?.Letters,
                Options = place.Seen.Spelled is { } spelled
                    ? reader.Suggestions(spelled, english)
                    : [.. place.Ranked.Select(s => reader.Suggestion(s, english))],
                From = place.Seen.FromMs,
                To = place.Seen.ToMs,
            })],
        };
    }

    private void Choose(Place place, double[] likely)
    {
        if (place.Confirmed || place.IsWord)
        {
            return;
        }

        int best = TensorPrimitives.IndexOfMax(likely);
        int sign = place.Candidates[best];
        place.Chosen = likely[best] >= reader.Settings.Sure && IsWellKnown(sign) ? sign : null;
        place.Ranked = [.. place.Candidates.Zip(likely).OrderByDescending(static c => c.Second)
            .Take(reader.Settings.Options).Select(static c => c.First)];
    }

    /// <summary>
    /// Several people were recorded making it, or this person confirmed it before. With the avatar or a dictionary as
    /// the only example, the site is wrong too often when it looks sure, so it asks.
    /// </summary>
    private bool IsWellKnown(int sign) =>
        reader.Sign(sign).People >= reader.Settings.EnoughPeople || _examples.Exists(e => e.Sign == sign);

    /// <summary>What does not depend on the rest of the run is computed once: adding a sign takes the same time in a long run.</summary>
    private void Prepare(Place place, int[] before)
    {
        if (place.Changed)
        {
            place.Changed = false;
            int[] candidates = place.IsWord ? [LibrasSignReader.Word]
                : place.Confirmed ? [place.Chosen!.Value]
                : [.. Enumerable.Range(0, place.Similarity.Length)
                    .OrderByDescending(s => place.Similarity[s]).Take(Candidates).Order()];
            place.Looks = candidates is [_] ? [1] : LooksOf(place, candidates);
            if (!candidates.SequenceEqual(place.Candidates))
            {
                place.Candidates = candidates;
                place.After = null;
            }
        }

        if (place.After != before)
        {
            place.After = before;
            place.Follows = [.. before.Select(first => place.Candidates.Select(next => reader.Follow(first, next)).ToArray())];
        }
    }

    private double[] LooksOf(Place place, int[] candidates)
    {
        float most = candidates.Max(s => place.Similarity[s]);
        return [.. candidates.Select(s => Math.Exp(reader.Settings.Scale * (place.Similarity[s] - most)))];
    }

    private static double[] OutOfOne(double[] values)
    {
        TensorPrimitives.Divide(values, TensorPrimitives.Sum<double>(values), values);
        return values;
    }

    private string Compose(List<Place> places, bool english)
    {
        List<LibrasWord> words = [];
        foreach (Place place in places)
        {
            if (place.Word is { } word)
            {
                words.Add(new LibrasWord(word.Gloss, word.Text, Spelled: true));
            }
            else if (place.Chosen is int chosen)
            {
                LibrasKnownSign sign = reader.Sign(chosen);
                words.Add(new LibrasWord(sign.Gloss, english ? sign.En : sign.Pt));
            }
        }

        return english
            ? LibrasSignReader.Capitalized(string.Join(' ', words.Select(static w => LibrasWord.WithoutNote(w.Text))))
            : LibrasSentenceComposer.Compose(words);
    }

    private sealed record Example(long Place, int Sign, float[] Direction);

    private sealed record Run(long Id)
    {
        public List<Place> Signs { get; } = [];
    }

    private sealed class Place(long id, SeenSign seen)
    {
        public long Id { get; } = id;
        public SeenSign Seen { get; } = seen;

        /// <summary>Goes up when the person confirms a sign like this one.</summary>
        public float[] Similarity { get; } = [.. seen.Similarity];
        public float[] Direction => Seen.Direction;
        public IReadOnlyList<int> Ranked { get; set; } = [];
        public int? Chosen { get; set; }

        /// <summary>Chosen instead of a sign: what the person says that was spelled.</summary>
        public Via1SignSuggestion? Word { get; set; }
        public bool Confirmed { get; set; }

        /// <summary>It was spelled, unless the person says that it was a sign.</summary>
        public bool IsWord => Word is not null || (Chosen is null && Seen.Spelled is not null);

        /// <summary>The next three have to be computed again.</summary>
        public bool Changed { get; set; } = true;
        public int[] Candidates { get; set; } = [];

        /// <summary>For each candidate, how much it looks like it. The best one has 1.</summary>
        public double[] Looks { get; set; } = [];

        /// <summary>Probability of each candidate right after each one of <see cref="After"/>, the ones of the place before.</summary>
        public double[][] Follows { get; set; } = [];
        public int[]? After { get; set; }
    }
}
