using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SignBridge.ML;

/// <summary>A name or another word spelled with one hand, a letter after the other.</summary>
/// <param name="Letters">As they were read, which is not always what was made.</param>
/// <param name="First">Frame of the first letter.</param>
/// <param name="Last">Frame of the last one.</param>
/// <param name="Words">Words of the list that come closest to it, the closest first.</param>
public sealed record SpelledWord(string Letters, int First, int Last, IReadOnlyList<string> Words);

/// <summary>
/// Finds the words a person spells and reads them (<c>tools/train_letter_reader.py</c>). Like
/// <see cref="LibrasSignMatcher"/>, it gives options and the person decides.
/// </summary>
public sealed class LibrasLetterReader : IDisposable
{
    public const string FileName = "libras-letters.onnx";
    private const string MetadataKey = "signbridge";
    private const int None = 0; // the answer when nothing is spelled; then come the letters and the digits
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly int _answers; // per frame
    private readonly int[][] _words; // the letters of each word, as the network numbers them

    public LibrasLetterReader(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        using SessionOptions options = new()
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 1,
        };
        _session = new InferenceSession(modelPath, options);
        try
        {
            _inputName = _session.InputMetadata.Keys.Single();
            Settings = JsonSerializer.Deserialize<LibrasLetterSettings>(
                _session.ModelMetadata.CustomMetadataMap[MetadataKey], JsonOptions)
                ?? throw new InvalidDataException("The model has no list of words.");
            _answers = 1 + Settings.Letters.Length + Settings.Digits.Length;
            _words = [.. Settings.Words.Select(word =>
                word.Letters.Select(letter => 1 + Settings.Letters.IndexOf(letter, StringComparison.Ordinal)).ToArray())];
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    public LibrasLetterSettings Settings { get; init; }

    /// <param name="frames">Frames at a constant rate, from the first to the last raised hand.</param>
    public IReadOnlyList<SpelledWord> Read(IReadOnlyList<float[]> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        return frames.Count < Settings.Fewest ? [] : Find(Answers(frames));
    }

    /// <summary>For each frame, the log-probability of nothing, of each letter and of each digit.</summary>
    public float[] Answers(IReadOnlyList<float[]> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        float[] input = SignFeatureLayout.WithLeadingHandRight(frames);
        var tensor = new DenseTensor<float>(input, [1, frames.Count, SignFeatureLayout.FeaturesPerFrame]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);
        return [.. outputs[0].AsEnumerable<float>()];
    }

    /// <summary>
    /// A word is letters that come soon after one another, with little doubt that they are letters. With more digits than
    /// letters it is a number. Same rule as <c>spellings</c> in tools/letter_reader.py.
    /// </summary>
    public IReadOnlyList<SpelledWord> Find(float[] answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        List<SpelledWord> found = [];
        List<char> letters = [];
        int digits = 0, first = 0, last = 0, latest = 0, before = None;
        int count = answers.Length / _answers;
        for (int t = 0; t < count; t++)
        {
            int made = Best(answers.AsSpan(t * _answers, _answers));
            if (made != None)
            {
                if (t - latest > Settings.Gap)
                {
                    Close();
                }

                latest = t;
            }

            if (made > Settings.Letters.Length)
            {
                digits += made == before ? 0 : 1;
            }
            else if (made != None)
            {
                first = letters.Count == 0 ? t : first;
                last = t;
                if (made != before)
                {
                    letters.Add(Settings.Letters[made - 1]);
                }
            }

            before = made;
        }

        Close();
        return found;

        void Close()
        {
            if (letters.Count >= Math.Max(Settings.Fewest, digits) && Evidence(answers, first, last) >= Settings.Evidence)
            {
                found.Add(new SpelledWord(string.Concat(letters), first, last, Closest(answers, count, first, last)));
            }

            letters.Clear();
            digits = 0;
        }
    }

    public void Dispose() => _session.Dispose();

    /// <summary>The network says "nothing" too often about people it never saw, so that answer counts less.</summary>
    private int Best(ReadOnlySpan<float> answers)
    {
        int best = None;
        double most = answers[None] - Settings.Quiet;
        for (int answer = 1; answer < answers.Length; answer++)
        {
            if (answers[answer] > most)
            {
                (best, most) = (answer, answers[answer]);
            }
        }

        return best;
    }

    /// <summary>How many frames have a letter, each one counting its probability.</summary>
    private double Evidence(float[] answers, int first, int last)
    {
        double sum = 0;
        for (int t = first; t <= last; t++)
        {
            foreach (float letter in answers.AsSpan((t * _answers) + 1, Settings.Letters.Length))
            {
                sum += Math.Exp(letter);
            }
        }

        return sum;
    }

    /// <summary>
    /// The words that explain best these frames, whatever the letters read one by one. Same numbers as
    /// <c>likelihoods</c> in tools/letter_reader.py (CTC).
    /// </summary>
    private IReadOnlyList<string> Closest(float[] answers, int count, int first, int last)
    {
        first = Math.Max(0, first - Settings.Margin);
        last = Math.Min(count - 1, last + Settings.Margin);
        double[] chances = new double[(last - first + 1) * _answers];
        for (int t = first; t <= last; t++)
        {
            ReadOnlySpan<float> frame = answers.AsSpan(t * _answers, _answers);
            int best = Best(frame);
            double most = best == None ? frame[None] - Settings.Quiet : frame[best];
            for (int answer = 0; answer < _answers; answer++)
            {
                double value = answer == None ? frame[None] - Settings.Quiet : frame[answer];
                chances[((t - first) * _answers) + answer] = Math.Exp(value - most);
            }
        }

        double[] room = new double[(2 * _words.Max(static word => word.Length)) + 1];
        return [.. _words
            .Select((letters, word) => (word, likelihood: Likelihood(chances, letters, room)))
            .Where(static w => w.likelihood > 0)
            .OrderByDescending(static w => w.likelihood)
            .Take(Settings.Options)
            .Select(w => Settings.Words[w.word].Text)];
    }

    /// <summary>
    /// Sum over all the ways to make these letters, in order, in these frames. Before, between and after them there may
    /// be frames without a letter, and there must be some between two equal letters.
    /// </summary>
    private double Likelihood(ReadOnlySpan<double> chances, int[] letters, double[] room)
    {
        Span<double> states = room.AsSpan(0, (2 * letters.Length) + 1); // no letter, first letter, no letter, second letter...
        states.Clear();
        states[0] = chances[None];
        states[1] = chances[letters[0]];
        for (int at = _answers; at < chances.Length; at += _answers)
        {
            ReadOnlySpan<double> now = chances.Slice(at, _answers);
            for (int state = states.Length - 1; state >= 0; state--)
            {
                int letter = state / 2; // of the state, or the one after it when there is none
                double before = states[state] + (state > 0 ? states[state - 1] : 0);
                if (state % 2 == 1 && letter > 0 && letters[letter] != letters[letter - 1])
                {
                    before += states[state - 2];
                }

                states[state] = before * now[state % 2 == 1 ? letters[letter] : None];
            }
        }

        return states[^1] + states[^2];
    }
}

/// <param name="Letters">In the order the network answers them, after "nothing".</param>
/// <param name="Digits">Answered after the letters.</param>
/// <param name="Quiet">Taken from the logarithm of the answer "nothing".</param>
/// <param name="Gap">Frames without letters that end a word.</param>
/// <param name="Fewest">Letters a word has at least.</param>
/// <param name="Evidence">Frames with a letter that a word has at least, each one counting its probability.</param>
/// <param name="Margin">Frames read before the first letter and after the last one.</param>
/// <param name="Options">Words offered to the person.</param>
public sealed record LibrasLetterSettings(
    string Version,
    string Letters,
    string Digits,
    double Quiet,
    int Gap,
    int Fewest,
    double Evidence,
    int Margin,
    int Options,
    IReadOnlyList<LibrasSpelledText> Words);

/// <param name="Letters">"SAOPAULO".</param>
/// <param name="Text">As it is written inside a sentence: "São Paulo", "conta".</param>
public sealed record LibrasSpelledText(string Letters, string Text);
