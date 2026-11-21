using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SignBridge.Core.Pivot;

namespace SignBridge.ML;

/// <summary>
/// Thread-safe singleton ONNX Runtime sign classifier using pre-pinned buffers, <see cref="OrtValue"/>
/// and <see cref="OrtIoBinding"/> with <see cref="ArrayPool{T}"/> resampling for near-zero heap
/// allocations on the real-time inference hot path.
/// </summary>
public sealed class OnnxSignClassifier : ISignClassifier
{
    private static readonly long[] InputShape = [1, SignFeatureLayout.SequenceLength, SignFeatureLayout.FeaturesPerFrame];
    private static readonly long[] OutputShape = [1, SignFeatureLayout.MvpClassCount];

    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();
    private readonly string _inputName;
    private readonly string _outputName;
    private readonly string[] _conceptLabels;
    private readonly ConcurrentBag<InferenceSlot> _slotPool = new();
    private bool _disposed;

    public OnnxSignClassifier(string modelPath, IReadOnlyList<string>? conceptLabels = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"ONNX model file not found at '{modelPath}'.", modelPath);
        }

        _conceptLabels = ResolveConceptLabels(conceptLabels);

        using SessionOptions sessionOptions = new()
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };

        _session = new InferenceSession(modelPath, sessionOptions);
        _inputName = ResolveFirstName(_session.InputMetadata.Keys, "landmarks");
        _outputName = ResolveFirstName(_session.OutputMetadata.Keys, "logits");

        // Pre-warm two zero-allocation slots so initial steady-state requests incur zero slot construction.
        _slotPool.Add(new InferenceSlot(_session, _inputName, _outputName));
        _slotPool.Add(new InferenceSlot(_session, _inputName, _outputName));
    }

    public bool IsUsingZeroAllocationBinding => true;

    /// <summary>
    /// Classifies an already resampled <c>4860</c>-float normalized sequence using pre-pinned
    /// <see cref="OrtValue"/> and <see cref="OrtIoBinding"/> without managed allocations or LINQ.
    /// </summary>
    public SignClassificationResult Classify(ReadOnlySpan<float> normalizedSequence4860)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (normalizedSequence4860.Length < SignFeatureLayout.TotalFeatureCount)
        {
            throw new ArgumentException(
                $"Sequence span must contain at least {SignFeatureLayout.TotalFeatureCount} floats.",
                nameof(normalizedSequence4860));
        }

        long t0 = Stopwatch.GetTimestamp();
        if (!_slotPool.TryTake(out InferenceSlot? slot))
        {
            slot = new InferenceSlot(_session, _inputName, _outputName);
        }

        try
        {
            normalizedSequence4860[..SignFeatureLayout.TotalFeatureCount].CopyTo(slot.InputBuffer);
            _session.RunWithBinding(_runOptions, slot.IoBinding);

            (int bestIdx, float confidence) = ComputeSoftmaxArgmax(slot.OutputBuffer);
            long elapsedUs = (Stopwatch.GetTimestamp() - t0) * 1_000_000L / Stopwatch.Frequency;
            return new SignClassificationResult(bestIdx, _conceptLabels[bestIdx], confidence, elapsedUs);
        }
        finally
        {
            if (_disposed)
            {
                slot.Dispose();
            }
            else
            {
                _slotPool.Add(slot);
            }
        }
    }

    /// <summary>
    /// Resamples variable-length frame windows via <see cref="ArrayPool{T}.Shared"/> and runs
    /// <see cref="Classify"/> with zero net heap allocation.
    /// </summary>
    public SignClassificationResult ClassifyRawFrames(ReadOnlySpan<float> rawNormalizedFrames, int frameCount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        float[] pooled = ArrayPool<float>.Shared.Rent(SignFeatureLayout.TotalFeatureCount);
        try
        {
            Span<float> sequence = pooled.AsSpan(0, SignFeatureLayout.TotalFeatureCount);
            SignFeatureLayout.ResampleFrames(rawNormalizedFrames, frameCount, sequence);
            return Classify(sequence);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(pooled);
        }
    }

    /// <summary>
    /// Naive baseline kept strictly for before/after <c>BenchmarkDotNet</c> comparison:
    /// allocates per-call input array copy, <see cref="DenseTensor{T}"/>, <see cref="NamedOnnxValue"/> list
    /// and LINQ materializations.
    /// </summary>
    public SignClassificationResult ClassifyNaiveForBenchmark(float[] normalizedSequence4860)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(normalizedSequence4860);
        if (normalizedSequence4860.Length < SignFeatureLayout.TotalFeatureCount)
        {
            throw new ArgumentException(
                $"Sequence array must contain at least {SignFeatureLayout.TotalFeatureCount} floats.",
                nameof(normalizedSequence4860));
        }

        long t0 = Stopwatch.GetTimestamp();
        float[] copy = new float[SignFeatureLayout.TotalFeatureCount];
        Array.Copy(normalizedSequence4860, copy, SignFeatureLayout.TotalFeatureCount);

        var tensor = new DenseTensor<float>(
            copy,
            [1, SignFeatureLayout.SequenceLength, SignFeatureLayout.FeaturesPerFrame]);

        var inputs = new List<NamedOnnxValue>(1)
        {
            NamedOnnxValue.CreateFromTensor(_inputName, tensor),
        };

        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = _session.Run(inputs);
        float[] logits = [.. outputs[0].AsEnumerable<float>()];

        float maxLogit = logits.Max();
        double[] exps = logits.Select(v => Math.Exp(v - maxLogit)).ToArray();
        double sum = exps.Sum();
        int bestIdx = Array.IndexOf(exps, exps.Max());
        float confidence = sum > 0.0 ? (float)(exps[bestIdx] / sum) : 0f;
        long elapsedUs = (Stopwatch.GetTimestamp() - t0) * 1_000_000L / Stopwatch.Frequency;

        return new SignClassificationResult(bestIdx, _conceptLabels[bestIdx], confidence, elapsedUs);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        while (_slotPool.TryTake(out InferenceSlot? slot))
        {
            slot.Dispose();
        }

        _runOptions.Dispose();
        _session.Dispose();
    }

    private static (int BestIndex, float Confidence) ComputeSoftmaxArgmax(ReadOnlySpan<float> logits)
    {
        float maxLogit = logits[0];
        int bestIdx = 0;

        for (int i = 1; i < logits.Length; i++)
        {
            float val = logits[i];
            if (val > maxLogit)
            {
                maxLogit = val;
                bestIdx = i;
            }
        }

        double sumExp = 0.0;
        double bestExp = 0.0;
        for (int i = 0; i < logits.Length; i++)
        {
            double exp = Math.Exp(logits[i] - maxLogit);
            sumExp += exp;
            if (i == bestIdx)
            {
                bestExp = exp;
            }
        }

        float confidence = sumExp > 0.0 ? (float)(bestExp / sumExp) : 0f;
        return (bestIdx, confidence);
    }

    private static string[] ResolveConceptLabels(IReadOnlyList<string>? provided)
    {
        if (provided is not null)
        {
            if (provided.Count != SignFeatureLayout.MvpClassCount)
            {
                throw new ArgumentException(
                    $"Expected exactly {SignFeatureLayout.MvpClassCount} concept labels.",
                    nameof(provided));
            }

            return [.. provided];
        }

        string[] labels = new string[SignFeatureLayout.MvpClassCount];
        for (int i = 0; i < SignFeatureLayout.MvpClassCount; i++)
        {
            labels[i] = MvpSemanticSeedCatalog.Concepts[i].ConceptId;
        }

        return labels;
    }

    private static string ResolveFirstName(IEnumerable<string> keys, string fallback)
    {
        using IEnumerator<string> enumerator = keys.GetEnumerator();
        return enumerator.MoveNext() ? enumerator.Current : fallback;
    }

    private sealed class InferenceSlot : IDisposable
    {
        public readonly float[] InputBuffer;
        public readonly float[] OutputBuffer;
        public readonly OrtValue InputOrtValue;
        public readonly OrtValue OutputOrtValue;
        public readonly OrtIoBinding IoBinding;

        public InferenceSlot(InferenceSession session, string inputName, string outputName)
        {
            InputBuffer = GC.AllocateArray<float>(SignFeatureLayout.TotalFeatureCount, pinned: true);
            OutputBuffer = GC.AllocateArray<float>(SignFeatureLayout.MvpClassCount, pinned: true);

            InputOrtValue = OrtValue.CreateTensorValueWithData(
                OrtMemoryInfo.DefaultInstance,
                TensorElementType.Float,
                InputShape,
                Marshal.UnsafeAddrOfPinnedArrayElement(InputBuffer, 0),
                (long)InputBuffer.Length * sizeof(float));

            OutputOrtValue = OrtValue.CreateTensorValueWithData(
                OrtMemoryInfo.DefaultInstance,
                TensorElementType.Float,
                OutputShape,
                Marshal.UnsafeAddrOfPinnedArrayElement(OutputBuffer, 0),
                (long)OutputBuffer.Length * sizeof(float));

            IoBinding = session.CreateIoBinding();
            IoBinding.BindInput(inputName, InputOrtValue);
            IoBinding.BindOutput(outputName, OutputOrtValue);
        }

        public void Dispose()
        {
            IoBinding.Dispose();
            OutputOrtValue.Dispose();
            InputOrtValue.Dispose();
        }
    }
}
