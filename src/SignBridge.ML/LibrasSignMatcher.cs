using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SignBridge.ML;

/// <param name="Similarity">With every sign of <see cref="LibrasSignSettings.Signs"/>, up to 1.</param>
/// <param name="Direction">The sign itself. Its product with the direction of another take is their similarity.</param>
/// <param name="FromMs">When it was made, in the clock of the camera.</param>
/// <param name="ToMs">When it was over.</param>
/// <param name="Spelled">It is not a sign: the person spelled a word.</param>
public sealed record SeenSign(
    float[] Similarity, float[] Direction, long FromMs = 0, long ToMs = 0, SpelledWord? Spelled = null);

/// <summary>
/// Compares a sign with examples of thousands of others (<c>tools/train_sign_matcher.py</c>). It helps when
/// <see cref="LibrasSequenceModel"/>, which needs many people per sign, does not know what was signed. It gives
/// options, never a recognition by itself: the person or the rest of the conversation decides.
/// </summary>
public sealed class LibrasSignMatcher : IDisposable
{
    public const string FileName = "libras-signs.onnx";
    private const string MetadataKey = "signbridge";
    private const string Input = "frames";
    private const string Similarity = "similarity";
    private const string Direction = "direction";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly InferenceSession _session;

    public LibrasSignMatcher(string modelPath)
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
            Settings = JsonSerializer.Deserialize<LibrasSignSettings>(
                _session.ModelMetadata.CustomMetadataMap[MetadataKey], JsonOptions)
                ?? throw new InvalidDataException("The model has no sign metadata.");
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    public LibrasSignSettings Settings { get; init; }

    /// <summary>
    /// Compares each sign with the whole list, or gives nothing when there is nothing to compare.
    /// </summary>
    /// <param name="signs">For each one, its frames at a constant rate, from where it starts to where it ends.</param>
    public IReadOnlyList<SeenSign> Compare(IReadOnlyList<IReadOnlyList<float[]>> signs)
    {
        ArgumentNullException.ThrowIfNull(signs);
        if (signs.Count == 0)
        {
            return [];
        }

        const int Values = SignFeatureLayout.FeaturesPerFrame;
        int size = Settings.Moments * Values;
        float[] input = new float[signs.Count * size];
        for (int i = 0; i < signs.Count; i++)
        {
            WriteMoments(signs[i], input.AsSpan(i * size, size));
        }

        var tensor = new DenseTensor<float>(input, [signs.Count, Settings.Moments, Values]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor(Input, tensor)], [Similarity, Direction]);
        float[][] similarity = Rows(outputs[0].AsTensor<float>());
        float[][] direction = Rows(outputs[1].AsTensor<float>());
        return [.. similarity.Zip(direction, static (s, d) => new SeenSign(s, d))];
    }

    /// <summary>Same preparation as leading_hand_right and moments in tools/sign_matcher.py.</summary>
    private void WriteMoments(IReadOnlyList<float[]> sign, Span<float> destination)
    {
        const int Values = SignFeatureLayout.FeaturesPerFrame;
        bool mirrored = SignFeatureLayout.LeadsWithLeftHand(sign);
        for (int i = 0; i < Settings.Moments; i++)
        {
            double place = i * (sign.Count - 1) / (double)(Settings.Moments - 1);
            float[] nearest = sign[(int)Math.Round(place, MidpointRounding.ToEven)];
            Span<float> moment = destination.Slice(i * Values, Values);
            if (mirrored)
            {
                SignFeatureLayout.CopyMirrored(nearest, moment);
            }
            else
            {
                nearest.CopyTo(moment);
            }
        }
    }

    private static float[][] Rows(Tensor<float> table)
    {
        int columns = table.Dimensions[1];
        ReadOnlySpan<float> values = table.ToDenseTensor().Buffer.Span;
        float[][] rows = new float[table.Dimensions[0]][];
        for (int row = 0; row < rows.Length; row++)
        {
            rows[row] = values.Slice(row * columns, columns).ToArray();
        }

        return rows;
    }

    public void Dispose() => _session.Dispose();
}

/// <param name="Scale">How much a difference in similarity counts against what is usually signed next.</param>
/// <param name="Sure">From this probability on, a sign the site knows well goes into the message without asking.</param>
/// <param name="EnoughPeople">Recordings of this many people make a sign well known.</param>
/// <param name="MinSimilarity">Below it nothing on the list looks like what was signed.</param>
/// <param name="OwnExample">Added to the similarity with what this same person confirmed before.</param>
public sealed record LibrasSignSettings(
    string Version,
    int Moments,
    int Options,
    float MinSimilarity,
    int Shortest,
    int Longest,
    IReadOnlyList<LibrasKnownSign> Signs,
    double Scale = 20,
    double Sure = 1,
    int EnoughPeople = 2,
    double OwnExample = 0);

/// <param name="Pt">As it is written inside a sentence: "água", "Brasil".</param>
/// <param name="People">How many were recorded making it. None when only the avatar or a dictionary shows the sign.</param>
public sealed record LibrasKnownSign(string Gloss, string Pt, string En, int People = 0);
