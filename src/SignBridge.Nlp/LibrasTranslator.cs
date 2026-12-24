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
        FixedWord?[] fixedWords = [.. Enumerable.Range(0, tokens.Count).Select(at => rule?.Invoke(tokens, at))];
        WordChoices[] places = _choices.For(tokens, at => fixedWords[at] is not null);
        List<HashSet<int>> musts = [];
        for (int at = 0; at < tokens.Count; at++)
        {
            if (fixedWords[at] is not { } word)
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

        places = LibrasMusts.Fullest(tokens, LibrasMusts.WithoutInventedNegations(tokens, places));
        musts.AddRange(LibrasMusts.Of(tokens, places));
        LibrasSearch search = new(tokens, places, musts, LibrasMusts.Shoulds(tokens, places, _choices.IsDroppable));
        using RunOptions run = new();
        using IDisposableReadOnlyCollection<OrtValue> read = Read(run, tokens, places);

        // When every translation it finds leaves something out, a second search makes that expensive.
        Hypothesis best = Search(run, read, search, insists: false).MinBy(search.LossOf)!;
        if (search.LossOf(best) > 0)
        {
            best = Search(run, read, search, insists: true).Append(best).MinBy(search.LossOf)!;
        }

        return search.KeepsTheMusts(best) ? new LibrasTranslation(tokens, SignsOf(best, places)) : null;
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
    private IEnumerable<Hypothesis> Search(
        RunOptions run, IDisposableReadOnlyCollection<OrtValue> read, LibrasSearch search, bool insists)
    {
        List<Hypothesis> beam = [search.Start];
        long[] pastShape = [2 * _settings.Layers, 1, _settings.Heads, 0, _settings.Size / _settings.Heads];
        using OrtValue nothing = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, pastShape);
        OrtValue past = nothing;
        long[] source = [0];
        IDisposableReadOnlyCollection<OrtValue>? before = null;
        try
        {
            for (int step = 0; step < search.MostSigns && beam.Exists(static one => !one.Done); step++)
            {
                List<Hypothesis> open = beam.FindAll(static one => !one.Done);
                IDisposableReadOnlyCollection<OrtValue> after = Pick(run, read, open, source, past);
                before?.Dispose();
                before = after;
                past = after[1];
                beam = search.GoOn(beam, open, after[0].GetTensorDataAsSpan<float>(), insists);
                source = [.. beam.Where(static one => !one.Done).Select(static one => (long)one.Source)];
            }
        }
        finally
        {
            before?.Dispose();
        }

        return LibrasSearch.InOrder(beam);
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
        string text = $"<{LibrasSignChoices.Normal(token)}>";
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
}
