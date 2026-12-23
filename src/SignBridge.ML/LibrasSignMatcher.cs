using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SignBridge.ML;

/// <summary>A sign that looks like the one just made, for the person to confirm. Never a recognition by itself.</summary>
public sealed record SuggestedSign(string Gloss, string Portuguese, string English, float Similarity);

/// <summary>
/// Compares a finished sign with examples of a few hundred others (<c>tools/train_sign_matcher.py</c>). It helps when
/// <see cref="LibrasSequenceModel"/>, which needs many people per sign, does not know what was signed.
/// </summary>
public sealed class LibrasSignMatcher : IDisposable
{
    public const string FileName = "libras-signs.onnx";
    private const string MetadataKey = "signbridge";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly InferenceSession _session;
    private readonly string _inputName;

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
            _inputName = _session.InputMetadata.Keys.Single();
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

    public LibrasSignSettings Settings { get; }

    /// <summary>
    /// The signs closest to this one, best first, or nothing when it is too short or long to be a single sign or
    /// does not look like any of them.
    /// </summary>
    /// <param name="sign">Frames at a constant rate, from the first to the last raised hand.</param>
    public IReadOnlyList<SuggestedSign> Suggest(IReadOnlyList<float[]> sign)
    {
        ArgumentNullException.ThrowIfNull(sign);
        if (sign.Count < Settings.Shortest || sign.Count > Settings.Longest)
        {
            return [];
        }

        float[] similarity = Compare(sign);
        if (similarity.Max() < Settings.MinSimilarity)
        {
            return [];
        }

        return [.. similarity
            .Select((value, index) => (value, sign: Settings.Signs[index]))
            .OrderByDescending(static candidate => candidate.value)
            .Take(Settings.Options)
            .Select(static candidate => new SuggestedSign(
                candidate.sign.Gloss, candidate.sign.Pt, candidate.sign.En, candidate.value))];
    }

    /// <summary>Similarity with every sign of <see cref="LibrasSignSettings.Signs"/>.</summary>
    public float[] Compare(IReadOnlyList<float[]> sign)
    {
        const int Values = SignFeatureLayout.FeaturesPerFrame;
        int leading = 0; // frames only the left hand was up, minus those of the right hand
        foreach (float[] frame in sign)
        {
            (bool left, bool right) = SignFeatureLayout.RaisedHands(frame);
            leading += left == right ? 0 : left ? 1 : -1;
        }

        // Same preparation as leading_hand_right and moments in tools/sign_matcher.py.
        float[] input = new float[Settings.Moments * Values];
        for (int i = 0; i < Settings.Moments; i++)
        {
            double place = i * (sign.Count - 1) / (double)(Settings.Moments - 1);
            float[] nearest = sign[(int)Math.Round(place, MidpointRounding.ToEven)];
            Span<float> destination = input.AsSpan(i * Values, Values);
            if (leading > 3)
            {
                SignFeatureLayout.CopyMirrored(nearest, destination);
            }
            else
            {
                nearest.CopyTo(destination);
            }
        }

        var tensor = new DenseTensor<float>(input, [1, Settings.Moments, Values]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);
        return [.. outputs[0].AsEnumerable<float>()];
    }

    public void Dispose() => _session.Dispose();
}

public sealed record LibrasSignSettings(
    string Version,
    int Moments,
    int Options,
    float MinSimilarity,
    int Shortest,
    int Longest,
    IReadOnlyList<LibrasKnownSign> Signs);

public sealed record LibrasKnownSign(string Gloss, string Pt, string En);
