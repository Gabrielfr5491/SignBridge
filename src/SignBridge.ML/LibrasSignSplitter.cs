using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SignBridge.ML;

/// <summary>
/// Finds each sign when several are made one after the other without lowering the hands
/// (<c>tools/train_sign_splitter.py</c>). It knows nothing about which signs they are.
/// </summary>
public sealed class LibrasSignSplitter : IDisposable
{
    public const string FileName = "libras-segments.onnx";
    private const string MetadataKey = "signbridge";
    private const int Outputs = 2; // inside a sign, first frame of a sign
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly InferenceSession _session;
    private readonly string _inputName;

    public LibrasSignSplitter(string modelPath)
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
            Settings = JsonSerializer.Deserialize<LibrasSplitSettings>(
                _session.ModelMetadata.CustomMetadataMap[MetadataKey], JsonOptions)
                ?? throw new InvalidDataException("The model has no metadata.");
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    public LibrasSplitSettings Settings { get; init; }

    /// <summary>
    /// First and last frame of each piece, in order. A piece is a sign or, in signs made of two movements such as "bom
    /// dia", a part of one. Frames in between, when the hands only move to the next sign, are in none.
    /// </summary>
    /// <param name="frames">Frames at a constant rate, from the first to the last raised hand.</param>
    public IReadOnlyList<(int First, int Last)> Split(IReadOnlyList<float[]> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        return frames.Count < Settings.Shortest
            ? []
            : [.. Pieces(Probabilities(frames)).Where(piece => piece.Last - piece.First + 1 >= Settings.Shortest)];
    }

    /// <summary>The frames of a piece, or of several neighbours, with a small margin.</summary>
    public IReadOnlyList<float[]> Cut(IReadOnlyList<float[]> frames, int first, int last)
    {
        ArgumentNullException.ThrowIfNull(frames);
        int start = Math.Max(0, first - Settings.Margin);
        int end = Math.Min(frames.Count - 1, last + Settings.Margin);
        return [.. frames.Skip(start).Take(end - start + 1)];
    }

    /// <summary>For each frame, whether it is inside a sign and whether one starts there.</summary>
    public float[] Probabilities(IReadOnlyList<float[]> frames)
    {
        const int Values = SignFeatureLayout.FeaturesPerFrame;
        bool mirrored = SignFeatureLayout.LeadsWithLeftHand(frames);
        float[] input = new float[frames.Count * Values];
        for (int i = 0; i < frames.Count; i++)
        {
            Span<float> destination = input.AsSpan(i * Values, Values);
            if (mirrored)
            {
                SignFeatureLayout.CopyMirrored(frames[i], destination);
            }
            else
            {
                frames[i].CopyTo(destination);
            }
        }

        var tensor = new DenseTensor<float>(input, [1, frames.Count, Values]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);
        return [.. outputs[0].AsEnumerable<float>()];
    }

    /// <summary>Same rule as <c>pieces</c> in tools/sign_splitter.py: a sign lasts until it is over or another one starts.</summary>
    public IEnumerable<(int First, int Last)> Pieces(float[] probabilities)
    {
        int count = probabilities.Length / Outputs;
        int? open = null;
        for (int t = 0; t < count; t++)
        {
            float inside = probabilities[t * Outputs];
            bool starts = StartsAt(t);
            if (open is int first && (inside < Settings.Inside || (starts && t - first >= 2)))
            {
                yield return (first, t - 1);
                open = null;
            }

            if (open is null && (starts || inside >= Settings.Inside + 0.1f))
            {
                open = t;
            }
        }

        if (open is int left)
        {
            yield return (left, count - 1);
        }

        bool StartsAt(int t)
        {
            float here = Start(t);
            if (here <= Settings.Start)
            {
                return false;
            }

            for (int near = Math.Max(0, t - 2); near <= Math.Min(count - 1, t + 2); near++)
            {
                if (Start(near) > here)
                {
                    return false;
                }
            }

            return true;
        }

        float Start(int t) => probabilities[(t * Outputs) + 1];
    }

    public void Dispose() => _session.Dispose();
}

/// <param name="Inside">From this probability on, a frame belongs to a sign.</param>
/// <param name="Start">From this probability on, a frame may be where a sign starts.</param>
/// <param name="Shortest">Frames a sign has at least.</param>
/// <param name="Margin">Frames kept on each side of a sign.</param>
public sealed record LibrasSplitSettings(string Version, float Inside, float Start, int Shortest, int Margin);
