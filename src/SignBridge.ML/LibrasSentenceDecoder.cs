namespace SignBridge.ML;

/// <summary>A known sentence found in a stream. Frames are half-open: <c>[Start, End)</c>.</summary>
public readonly record struct DecodedSentence(int Sentence, int Start, int End, double Confidence);

/// <summary>
/// Splits per-frame gloss probabilities into whole known sentences without needing a pause between them.
/// Mirrors <c>tools/libras_decoder.py</c>; a shared fixture checks that both give the same result.
/// </summary>
public sealed class LibrasSentenceDecoder
{
    private const int Blank = 0;

    private readonly int[] _labels;
    private readonly bool[] _skip;
    private readonly bool[] _isFirst;
    private readonly int[] _last;
    private readonly double _entryPenalty;
    private readonly double _temperature;
    private readonly double _weakestSign;
    private readonly double _foreignSign;
    private readonly IReadOnlyList<int[]> _sentences;

    /// <param name="weakestSign">A sentence needs every one of its signs seen with at least this probability.</param>
    /// <param name="foreignSign">A sentence is refused when a sign it does not have was seen above this probability.</param>
    public LibrasSentenceDecoder(
        IReadOnlyList<int[]> sentences, double entryPenalty, double temperature, double weakestSign = 0, double foreignSign = 1)
    {
        ArgumentNullException.ThrowIfNull(sentences);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(temperature);
        if (sentences.Count == 0 || sentences.Any(static s => s.Length == 0 || s.Any(static g => g <= Blank)))
        {
            throw new ArgumentException("Every sentence needs at least one gloss and no blank.", nameof(sentences));
        }

        List<int> labels = [];
        List<bool> skip = [];
        List<bool> isFirst = [];
        _last = new int[sentences.Count];
        for (int n = 0; n < sentences.Count; n++)
        {
            int[] sentence = sentences[n];
            for (int i = 0; i < sentence.Length; i++)
            {
                if (i > 0)
                {
                    labels.Add(Blank);
                    skip.Add(false);
                    isFirst.Add(false);
                }

                labels.Add(sentence[i]);
                // Two different glosses may touch; a repeated gloss needs the blank between them.
                skip.Add(i > 0 && sentence[i] != sentence[i - 1]);
                isFirst.Add(i == 0);
            }

            _last[n] = labels.Count - 1;
        }

        _labels = [.. labels];
        _skip = [.. skip];
        _isFirst = [.. isFirst];
        _entryPenalty = entryPenalty;
        _temperature = temperature;
        _weakestSign = weakestSign;
        _foreignSign = foreignSign;
        _sentences = sentences;
    }

    /// <summary>
    /// Best sequence of complete sentences. With <paramref name="margin"/>, only the leading sentences shared by
    /// every path within that log-probability of the best are returned, since later frames can still turn
    /// "Sim" into "Sim, confirmo". <paramref name="fading"/> is the last gloss already given back: its remaining
    /// frames are not a new sign.
    /// </summary>
    public IReadOnlyList<DecodedSentence> Decode(
        ReadOnlySpan<float> logProbs, int classes, double? margin = null, int? fading = null)
    {
        int frames = logProbs.Length / classes;
        int count = _labels.Length;
        double[] path = Filled(count, double.NegativeInfinity);
        double[] nextPath = new double[count];
        int[] entered = new int[count];
        int[] nextEntered = new int[count];
        int[] history = Filled(count, -1);
        int[] nextHistory = new int[count];
        double idle = 0;
        double residue = 0;
        int idleHistory = -1;
        List<(int Sentence, int Start, int End, int Previous)> records = [];

        for (int t = 0; t < frames; t++)
        {
            ReadOnlySpan<float> frame = logProbs.Slice(t * classes, classes);
            for (int s = 0; s < count; s++)
            {
                double best = path[s];
                int source = s;
                double step = _isFirst[s] ? idle - _entryPenalty : path[s - 1];
                bool fresh = false;
                if (step > best)
                {
                    best = step;
                    source = _isFirst[s] ? s : s - 1;
                    fresh = _isFirst[s];
                }

                if (_skip[s] && path[s - 2] > best)
                {
                    best = path[s - 2];
                    source = s - 2;
                }

                nextPath[s] = best + frame[_labels[s]];
                nextEntered[s] = fresh ? t : entered[source];
                nextHistory[s] = fresh ? idleHistory : history[source];
            }

            int bestEnd = BestEnd(path);
            if (path[_last[bestEnd]] > idle)
            {
                int state = _last[bestEnd];
                records.Add((bestEnd, entered[state], t, history[state]));
                idle = path[state];
                idleHistory = records.Count - 1;
            }

            if (fading is int gloss)
            {
                idle = Math.Max(idle, residue);
                residue += frame[gloss];
            }

            idle += frame[Blank];
            (path, nextPath) = (nextPath, path);
            (entered, nextEntered) = (nextEntered, entered);
            (history, nextHistory) = (nextHistory, history);
        }

        List<int> chosen;
        if (margin is double allowed)
        {
            int top = IndexOfMax(path);
            double limit = Math.Max(idle, path[top]) - allowed;
            HashSet<int> rivals = [];
            for (int s = 0; s < count; s++)
            {
                if (path[s] >= limit)
                {
                    rivals.Add(history[s]);
                }
            }

            if (idle >= limit)
            {
                rivals.Add(idleHistory);
            }

            chosen = Chain(records, idle >= path[top] ? idleHistory : history[top]);
            int agreed = chosen.Count;
            foreach (int rival in rivals)
            {
                List<int> other = Chain(records, rival);
                int same = 0;
                while (same < agreed && same < other.Count
                    && records[other[same]].Sentence == records[chosen[same]].Sentence)
                {
                    same++;
                }

                agreed = same;
            }

            chosen.RemoveRange(agreed, chosen.Count - agreed);
        }
        else
        {
            int bestEnd = BestEnd(path);
            int state = _last[bestEnd];
            if (path[state] > idle)
            {
                records.Add((bestEnd, entered[state], frames, history[state]));
                idleHistory = records.Count - 1;
            }

            chosen = Chain(records, idleHistory);
        }

        var found = new DecodedSentence[chosen.Count];
        for (int i = 0; i < found.Length; i++)
        {
            (int sentence, int start, int end, _) = records[chosen[i]];
            double confidence = Confidence(logProbs[(start * classes)..(end * classes)], classes, sentence);
            found[i] = new DecodedSentence(sentence, start, end, confidence);
        }

        return found;
    }

    /// <summary>
    /// Every sign was seen, in order, at least once with some conviction, and no other sign with a lot. A sentence
    /// outside the list is often read as its nearest neighbour, and this is where the two differ.
    /// </summary>
    private bool Agrees(ReadOnlySpan<float> segment, int classes, int sentence)
    {
        int[] glosses = _sentences[sentence];
        double[] weakest = new double[glosses.Length + 1]; // best possible weakest peak after the first n signs
        weakest[0] = 1;
        for (int offset = 0; offset < segment.Length; offset += classes)
        {
            ReadOnlySpan<float> frame = segment.Slice(offset, classes);
            for (int gloss = Blank + 1; gloss < classes; gloss++)
            {
                if (Math.Exp(frame[gloss]) > _foreignSign && !glosses.Contains(gloss))
                {
                    return false;
                }
            }

            for (int n = glosses.Length; n > 0; n--)
            {
                weakest[n] = Math.Max(weakest[n], Math.Min(weakest[n - 1], Math.Exp(frame[glosses[n - 1]])));
            }
        }

        return weakest[^1] >= _weakestSign;
    }

    /// <summary>
    /// Share of this sentence among all known sentences competing for the same frames (0-1). Zero when the signs
    /// themselves contradict the sentence.
    /// </summary>
    private double Confidence(ReadOnlySpan<float> segment, int classes, int sentence)
    {
        if (!Agrees(segment, classes, sentence))
        {
            return 0;
        }

        double[] path = Filled(_labels.Length, double.NegativeInfinity);
        double[] next = new double[_labels.Length];
        double[] tail = Filled(_last.Length, double.NegativeInfinity);
        double lead = 0;
        for (int offset = 0; offset < segment.Length; offset += classes)
        {
            ReadOnlySpan<float> frame = segment.Slice(offset, classes);
            for (int n = 0; n < tail.Length; n++)
            {
                tail[n] = Math.Max(tail[n], path[_last[n]]) + frame[Blank];
            }

            for (int s = 0; s < path.Length; s++)
            {
                double best = Math.Max(path[s], _isFirst[s] ? lead : path[s - 1]);
                if (_skip[s])
                {
                    best = Math.Max(best, path[s - 2]);
                }

                next[s] = best + frame[_labels[s]];
            }

            lead += frame[Blank];
            (path, next) = (next, path);
        }

        double own = Math.Max(tail[sentence], path[_last[sentence]]);
        if (!double.IsFinite(own))
        {
            return 0;
        }

        double sum = 0;
        for (int n = 0; n < tail.Length; n++)
        {
            sum += Math.Exp((Math.Max(tail[n], path[_last[n]]) - own) / _temperature);
        }

        return 1 / sum;
    }

    private static List<int> Chain(List<(int Sentence, int Start, int End, int Previous)> records, int record)
    {
        List<int> chain = [];
        for (; record >= 0; record = records[record].Previous)
        {
            chain.Add(record);
        }

        chain.Reverse();
        return chain;
    }

    private int BestEnd(double[] path)
    {
        int best = 0;
        for (int n = 1; n < _last.Length; n++)
        {
            if (path[_last[n]] > path[_last[best]])
            {
                best = n;
            }
        }

        return best;
    }

    private static int IndexOfMax(double[] values)
    {
        int best = 0;
        for (int i = 1; i < values.Length; i++)
        {
            if (values[i] > values[best])
            {
                best = i;
            }
        }

        return best;
    }

    private static T[] Filled<T>(int count, T value)
    {
        var array = new T[count];
        Array.Fill(array, value);
        return array;
    }
}
