using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SignBridge.Core.Data;

namespace SignBridge.Nlp;

/// <summary>One sign of a translated sentence.</summary>
/// <param name="Token">The word that gave the sign, or -1 when no word did.</param>
/// <param name="Words">How many words it stands for, from that one on: more than one for an expression.</param>
/// <param name="SignName">Name in the avatar's dictionary, or null when the word itself is shown: a number or a name.</param>
/// <param name="Denies">Whether the sign says "no" by itself, as NÃO_PODER does.</param>
public sealed record TranslatedSign(int Token, int Words, string? SignName, bool Denies = false);

/// <param name="Tokens">The sentence as it was read, with numbers as digits.</param>
public sealed record LibrasTranslation(IReadOnlyList<string> Tokens, IReadOnlyList<TranslatedSign> Signs);

/// <summary>How a word has to be said, whatever the network thinks: with that sign, or spelled when there is none.</summary>
public sealed record FixedWord(string? SignName);

/// <summary>Tells how the word at a place of a sentence has to be said, or null when the network chooses.</summary>
public delegate FixedWord? WordRule(IReadOnlyList<string> tokens, int at);

/// <summary>
/// Says a Portuguese sentence with Libras signs, in the order and with the signs that Libras uses, instead of one sign for
/// each word. A small network picks, one after the other, signs that some word of the sentence can stand for
/// (<c>tools/libras_translation</c>). It never leaves out a negation, a number or a name: without a translation that keeps
/// them all, there is none.
/// </summary>
public sealed class LibrasTranslator : IDisposable
{
    public const int LongestSentence = 60;
    private const string MetadataKey = "signbridge";
    private const int Beam = 3;
    private const double LengthPenalty = 0.7;
    private const double Insistence = 4; // what it costs to go past something that has to be said
    private const int Letters = 16;
    private const int LetterBuckets = 1 << 13;
    private const int ItselfSign = 2;
    private const int Slots = LibrasSignChoices.Slots;
    private static readonly string[] ReaderInputs = ["words", "letters", "shapes", "signs", "features"];
    private static readonly string[] ReaderOutputs = ["places", "signs_read", "keys", "prior", "empty", "needed", "words_read"];
    private static readonly string[] PickerOutputs = ["scores", "present"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly LibrasSignChoices _choices;
    private readonly InferenceSession _reader;
    private readonly InferenceSession _picker;
    private readonly NetworkSettings _settings;

    private LibrasTranslator(LibrasSignChoices choices, InferenceSession reader, InferenceSession picker)
    {
        _choices = choices;
        _reader = reader;
        _picker = picker;
        _settings = JsonSerializer.Deserialize<NetworkSettings>(picker.ModelMetadata.CustomMetadataMap[MetadataKey], JsonOptions)
            ?? throw new InvalidDataException("The translation network does not say its version.");
    }

    public string Version => _settings.Version;

    /// <summary>Where the files shipped with the application are, or null without them.</summary>
    public static string? ShippedDirectory => Path.GetDirectoryName(ModelFiles.TryFind("avatar-translation/picker.onnx"));

    public static LibrasTranslator Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        LibrasSignChoices choices = LibrasSignChoices.Load(Path.Combine(directory, "lexicon.bin.gz"));
        using SessionOptions options = new()
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 1,
        };
        InferenceSession reader = new(Path.Combine(directory, "reader.onnx"), options);
        try
        {
            return new LibrasTranslator(choices, reader, new InferenceSession(Path.Combine(directory, "picker.onnx"), options));
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The signs of a message, sentence by sentence, or null when one of the sentences has no translation that keeps its
    /// numbers, names, negations and question.
    /// </summary>
    public IReadOnlyList<LibrasTranslation>? Translate(string message, WordRule? rule = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        List<LibrasTranslation> sentences = [];
        foreach (IReadOnlyList<string> tokens in PortugueseSentences.Split(message))
        {
            if (TranslateSentence(tokens, rule) is not { } translation)
            {
                return null;
            }

            sentences.Add(translation);
        }

        return sentences;
    }

    private LibrasTranslation? TranslateSentence(IReadOnlyList<string> written, WordRule? rule)
    {
        if (written.Count > LongestSentence)
        {
            return null;
        }

        IReadOnlyList<string> tokens = _choices.RestoreAccents(written);
        WordChoices[] places = LibrasMusts.WithoutInventedNegations(tokens, _choices.For(tokens));
        List<HashSet<int>> musts = [];
        for (int at = 0; at < tokens.Count; at++)
        {
            if (rule?.Invoke(tokens, at) is not { } word)
            {
                continue;
            }

            SignChoice[] signs = [.. places[at + 1].Signs.Where(choice => choice.Sign.Text == word.SignName)];
            if (word.SignName is not null && signs.Length == 0)
            {
                return null;
            }

            places[at + 1] = new WordChoices(signs, word.SignName is null ? 0 : -1);
            if (word.SignName is not null)
            {
                musts.Add([(at + 1) * Slots]);
            }
        }

        musts.AddRange(LibrasMusts.Of(tokens, places));
        using RunOptions run = new();
        using IDisposableReadOnlyCollection<OrtValue> read = Read(run, tokens, places);

        Need[] needs =
        [
            .. musts.Select(static picks => new Need(picks, IsMust: true)),
            .. LibrasMusts.Shoulds(tokens, places, _choices.IsDroppable).Select(static picks => new Need(picks, IsMust: false)),
        ];

        // When every translation it finds leaves something out, a second search makes that expensive.
        Hypothesis best = Search(run, read, places.Length, tokens.Count, needs, insistence: 0).MinBy(LossOf)!;
        if (LossOf(best) > 0)
        {
            best = Search(run, read, places.Length, tokens.Count, needs, Insistence).Append(best).MinBy(LossOf)!;
        }

        return LossOf(best) < needs.Length + 1 ? new LibrasTranslation(tokens, SignsOf(best, places)) : null;

        // Losing one of the musts is worse than losing all the rest.
        int LossOf(Hypothesis one) => needs.Sum(need => one.Says(need) ? 0 : need.IsMust ? needs.Length + 1 : 1);
    }

    public void Dispose()
    {
        _reader.Dispose();
        _picker.Dispose();
    }

    private static TranslatedSign[] SignsOf(Hypothesis found, WordChoices[] places) =>
    [
        .. found.Picks.Select(pick =>
        {
            (int place, int slot) = Math.DivRem(pick, Slots);
            if (slot == places[place].Itself)
            {
                return new TranslatedSign(place - 1, 1, null);
            }

            SignChoice choice = places[place].Signs[slot];
            return new TranslatedSign(place - 1, LibrasSignChoices.WordsOf(choice), choice.Sign.Text, choice.Sign.Denies);
        }),
    ];

    /// <summary>Beam search: keeps the most likely beginnings and makes each one longer, a sign at a time.</summary>
    private List<Hypothesis> Search(
        RunOptions run,
        IDisposableReadOnlyCollection<OrtValue> read,
        int places,
        int words,
        Need[] needs,
        double insistence)
    {
        List<Hypothesis> beam = [new([], 0, Done: false, LastWord: 0, new long[places], new bool[needs.Length])];
        long[] pastShape = [2 * _settings.Layers, 1, _settings.Heads, 0, _settings.Size / _settings.Heads];
        using OrtValue nothing = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, pastShape);
        OrtValue past = nothing;
        long[] source = [0];
        IDisposableReadOnlyCollection<OrtValue>? before = null;
        try
        {
            int most = (int)(words * 1.3) + 3;
            for (int step = 0; step < most && beam.Exists(static one => !one.Done); step++)
            {
                List<Hypothesis> open = beam.FindAll(static one => !one.Done);
                IDisposableReadOnlyCollection<OrtValue> after = Pick(run, read, open, source, past);
                before?.Dispose();
                before = after;
                past = after[1];
                beam = Best(beam, open, after[0].GetTensorDataAsSpan<float>(), needs, insistence);
                source = [.. beam.Where(static one => !one.Done).Select(static one => (long)one.Source)];
            }
        }
        finally
        {
            before?.Dispose();
        }

        return [.. beam.OrderByDescending(static one => one.Score / Math.Pow(one.Picks.Length + 1, LengthPenalty))];
    }

    private static List<Hypothesis> Best(
        List<Hypothesis> beam,
        List<Hypothesis> open,
        ReadOnlySpan<float> scores,
        Need[] needs,
        double insistence)
    {
        int answers = scores.Length / open.Count;
        List<(double Score, Hypothesis From, int Source, int Answer)> best = new(Beam + 1);
        foreach (Hypothesis done in beam.Where(static one => one.Done))
        {
            Keep(done.Score, done, 0, -1);
        }

        for (int i = 0; i < open.Count; i++)
        {
            Hypothesis one = open[i];
            float[] row = scores.Slice(i * answers, answers).ToArray();
            foreach (int pick in one.Picks)
            {
                row[pick] = float.NegativeInfinity;
            }

            double highest = row.Max();
            double all = highest + Math.Log(row.Sum(score => Math.Exp(score - highest)));
            for (int answer = 0; answer < answers; answer++)
            {
                double score = one.Score + row[answer] - all;
                if (insistence > 0 && score > double.NegativeInfinity)
                {
                    score -= insistence * CostOf(one, answer, answers - 1, needs);
                }

                Keep(score, one, i, answer);
            }
        }

        return [.. best.Select(next => next.Answer < 0 ? next.From : next.From.With(next.Answer, next.Score, next.Source, answers - 1, needs))];

        void Keep(double score, Hypothesis from, int source, int answer)
        {
            if (best.Count == Beam && score <= best[^1].Score)
            {
                return;
            }

            int at = best.FindIndex(other => score > other.Score);
            best.Insert(at < 0 ? best.Count : at, (score, from, source, answer));
            if (best.Count > Beam)
            {
                best.RemoveAt(Beam);
            }
        }
    }

    /// <summary>
    /// Going past a word that has to be said, to a later one or to the end, costs. Saying it after all gives that back.
    /// </summary>
    private static double CostOf(Hypothesis one, int answer, int end, Need[] needs)
    {
        double cost = 0;
        for (int i = 0; i < needs.Length; i++)
        {
            if (one.Says(needs[i]))
            {
                continue;
            }

            if (answer == end && needs[i].IsMust)
            {
                return double.PositiveInfinity;
            }

            bool says = needs[i].Picks.Contains(answer);
            cost += one.Paid[i] ? (says ? -1 : 0) : needs[i].IsPassedBy(answer) ? 1 : 0;
        }

        return cost;
    }

    private IDisposableReadOnlyCollection<OrtValue> Read(RunOptions run, IReadOnlyList<string> tokens, WordChoices[] places)
    {
        long[] words = [.. tokens.Select(token => (long)_choices.IdOf(token))];
        long[] letters = [.. tokens.SelectMany(LettersOf)];
        long[] shapes = [.. tokens.Select(ShapeOf)];
        long[] signs = new long[places.Length * Slots];
        float[] features = new float[signs.Length * LibrasSignChoices.Features];
        for (int place = 0; place < places.Length; place++)
        {
            for (int slot = 0; slot < places[place].Signs.Count; slot++)
            {
                SignChoice choice = places[place].Signs[slot];
                Put(place, slot, choice.Sign.Id, choice.Features);
            }

            if (places[place].Itself >= 0)
            {
                Put(place, places[place].Itself, ItselfSign, LibrasSignChoices.ItselfFeatures(tokens[place - 1]));
            }
        }

        using OrtValue wordsIn = OrtValue.CreateTensorValueFromMemory(words, [1, tokens.Count]);
        using OrtValue lettersIn = OrtValue.CreateTensorValueFromMemory(letters, [1, tokens.Count, Letters]);
        using OrtValue shapesIn = OrtValue.CreateTensorValueFromMemory(shapes, [1, tokens.Count]);
        using OrtValue signsIn = OrtValue.CreateTensorValueFromMemory(signs, [1, places.Length, Slots]);
        using OrtValue featuresIn =
            OrtValue.CreateTensorValueFromMemory(features, [1, places.Length, Slots, LibrasSignChoices.Features]);
        return _reader.Run(run, ReaderInputs, [wordsIn, lettersIn, shapesIn, signsIn, featuresIn], ReaderOutputs);

        void Put(int place, int slot, int sign, byte[] known)
        {
            int at = (place * Slots) + slot;
            signs[at] = sign;
            for (int feature = 0; feature < known.Length; feature++)
            {
                features[(at * known.Length) + feature] = known[feature] / 255f;
            }
        }
    }

    private IDisposableReadOnlyCollection<OrtValue> Pick(
        RunOptions run, IDisposableReadOnlyCollection<OrtValue> read, List<Hypothesis> open, long[] source, OrtValue past)
    {
        long[] picked = [.. open.Select(static one => one.Picks.Length == 0 ? 0L : one.Picks[^1] + 1)];
        long[] last = [.. open.Select(static one => (long)one.LastWord)];
        long[] times = [.. open.SelectMany(static one => one.Times)];
        using OrtValue pickedIn = OrtValue.CreateTensorValueFromMemory(picked, [open.Count]);
        using OrtValue lastIn = OrtValue.CreateTensorValueFromMemory(last, [open.Count]);
        using OrtValue timesIn = OrtValue.CreateTensorValueFromMemory(times, [open.Count, times.Length / open.Count]);
        using OrtValue sourceIn = OrtValue.CreateTensorValueFromMemory(source, [open.Count]);
        return _picker.Run(
            run,
            [.. ReaderOutputs, "picked", "last", "times", "source", "past"],
            [.. read, pickedIn, lastIn, timesIn, sourceIn, past],
            PickerOutputs);
    }

    /// <summary>Pieces of 3 to 5 letters, so that a word never seen looks like its relatives.</summary>
    private static long[] LettersOf(string token)
    {
        string text = $"<{(char.IsAsciiDigit(token[0]) ? "0" : token.ToLowerInvariant())}>";
        long[] pieces = new long[Letters];
        int found = 0;
        for (int size = 3; size <= 5; size++)
        {
            for (int at = 0; at + size <= text.Length && found < Letters; at++)
            {
                uint hash = 2166136261;
                foreach (byte value in Encoding.UTF8.GetBytes(text.Substring(at, size)))
                {
                    hash = (hash ^ value) * 16777619;
                }

                pieces[found++] = 1 + (hash % (LetterBuckets - 1));
            }
        }

        return pieces;
    }

    /// <summary>A capital letter in the middle of a sentence is probably a name.</summary>
    private static long ShapeOf(string token, int at) =>
        char.IsAsciiDigit(token[0]) ? 4
        : !char.IsLetter(token[0]) ? 5
        : token.Length > 1 && token.All(char.IsUpper) ? 3
        : !char.IsUpper(token[0]) ? 0
        : at == 0 ? 1 : 2;

    private sealed record NetworkSettings(string Version, int Layers, int Heads, int Size);

    /// <summary>Something that has to be said: one of these picks says it.</summary>
    /// <param name="IsMust">Without it there is no translation.</param>
    private sealed record Need(HashSet<int> Picks, bool IsMust)
    {
        private readonly int _lastPlace = Picks.Max() / Slots;

        public bool IsPassedBy(int answer) => answer / Slots > _lastPlace && !Picks.Contains(answer);
    }

    /// <summary>The beginning of a translation.</summary>
    /// <param name="Picks">Places of the picks, counted over all the slots of all the words.</param>
    /// <param name="LastWord">The last place that gave a sign, other than "no word".</param>
    /// <param name="Times">How many signs each place gave.</param>
    /// <param name="Paid">Which needs it went past.</param>
    /// <param name="Source">Which of the beginnings of the step before it goes on from.</param>
    private sealed record Hypothesis(
        int[] Picks, double Score, bool Done, int LastWord, long[] Times, bool[] Paid, int Source = 0)
    {
        public bool Says(Need need) => Array.Exists(Picks, need.Picks.Contains);

        public Hypothesis With(int answer, double score, int source, int end, Need[] needs)
        {
            if (answer == end)
            {
                return this with { Score = score, Done = true };
            }

            int place = answer / Slots;
            long[] times = [.. Times];
            times[place]++;
            bool[] paid = [.. Paid.Select((was, i) => was || needs[i].IsPassedBy(answer))];
            return new Hypothesis([.. Picks, answer], score, false, place == 0 ? LastWord : place, times, paid, source);
        }
    }
}
