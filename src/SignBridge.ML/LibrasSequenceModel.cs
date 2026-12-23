using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace SignBridge.ML;

/// <summary>A sentence recognized in the camera stream, with its text in the languages the app speaks.</summary>
public sealed record RecognizedSentence(string Portuguese, string English, string Gloss, float Confidence, long EndTimestampMs);

/// <summary>
/// Continuous Libras recognizer trained on whole sentences (<c>tools/train_libras_sequence.py</c>). Sentences,
/// texts and decoding settings travel inside the ONNX file, so model and settings cannot get out of step.
/// </summary>
public sealed class LibrasSequenceModel : IDisposable
{
    public const string FileName = "libras-sequence.onnx";
    private const string MetadataKey = "signbridge";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly InferenceSession _session;
    private readonly string _inputName;

    public LibrasSequenceModel(string modelPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        using SessionOptions options = new()
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            // Many people can be signing at once: one thread per call keeps them from fighting over cores.
            IntraOpNumThreads = 1,
        };
        _session = new InferenceSession(modelPath, options);
        try
        {
            _inputName = _session.InputMetadata.Keys.Single();
            Settings = JsonSerializer.Deserialize<LibrasSequenceSettings>(
                _session.ModelMetadata.CustomMetadataMap[MetadataKey], JsonOptions)
                ?? throw new InvalidDataException("The model has no sentence metadata.");
            Decoder = new LibrasSentenceDecoder(
                [.. Settings.Sentences.Select(static s => s.Glosses)], Settings.EntryPenalty, Settings.Temperature,
                Settings.WeakestSign, Settings.ForeignSign);
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    public LibrasSequenceSettings Settings { get; init; }

    internal LibrasSentenceDecoder Decoder { get; }

    /// <param name="signBySign">
    /// Someone also reads what no sentence covers, with <see cref="LibrasSentenceReader.TakeUnread"/>. Then a sentence of a
    /// single sign is one of those signs, and comes with them in <see cref="UnreadSigns.OneSign"/>.
    /// </param>
    public LibrasSentenceReader CreateReader(bool signBySign = false) => new(this, signBySign);

    /// <summary>Log-probabilities, <c>count × Settings.Classes</c>, for consecutive 162-value frames.</summary>
    internal float[] Run(float[] frames, int count)
    {
        var input = new DenseTensor<float>(frames, [1, count, SignFeatureLayout.FeaturesPerFrame]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, input)]);
        return [.. outputs[0].AsEnumerable<float>()];
    }

    public void Dispose() => _session.Dispose();
}

public sealed record LibrasSequenceSettings(
    string Version,
    int Fps,
    int Classes,
    int Context,
    int Lookahead,
    int Stride,
    int Window,
    double EntryPenalty,
    double Margin,
    double Temperature,
    float MinConfidence,
    IReadOnlyList<LibrasKnownSentence> Sentences,
    double WeakestSign = 0,
    double ForeignSign = 1,
    int Pause = 4);

public sealed record LibrasKnownSentence(int[] Glosses, string Gloss, string Pt, string En);

/// <param name="Frames">The signs of a left-handed person come in a mirror.</param>
/// <param name="Ended">The person stopped. If not, the last sign may not be over.</param>
/// <param name="StartMs">When the camera saw the first frame, in its own clock.</param>
/// <param name="FrameMs">Time from one frame to the next.</param>
public sealed record UnreadSigns(IReadOnlyList<float[]> Frames, bool Ended, double StartMs = 0, double FrameMs = 0)
{
    /// <summary>
    /// Sentences of a single sign, such as "Banco", that seem to be in it. They are a hint and not an answer: this model
    /// knows few signs, and takes many of the others for one of them.
    /// </summary>
    public IReadOnlyList<RecognizedSentence> OneSign { get; init; } = [];

    public long TimeOf(int frame) => (long)Math.Round(StartMs + (frame * FrameMs));
}

/// <summary>
/// One person's camera stream. Frames go in at any rate; each sentence comes out once, as soon as no competing
/// reading is left or the person stops signing. Not thread-safe: the caller holds the session lock.
/// </summary>
public sealed class LibrasSentenceReader
{
    private const long MaximumGapMs = 1000;

    // Same values as StreamingTranslator in tools/libras_decoder.py.
    private const int Repeat = 20; // frames: a sign that comes back sooner than this is still the same one
    private const double HandMemory = 0.995;
    private const double LeftHanded = -5;
    private readonly LibrasSequenceModel _model;
    private readonly double _frameMs;
    private readonly List<float[]> _frames = [];
    private readonly List<long> _times = [];
    private int _begin; // first buffered frame that does not belong to a sentence already given back
    private int? _fading; // last gloss given back, which may still be visible for a few frames
    private (int Gloss, long EndMs)? _shown; // last gloss given back with enough confidence, and when it ended
    private int _pending;
    private SigningTurn _turn;
    private double _leading; // frames the right hand signed alone minus those of the left hand, the latest counting more
    private double _nextGridMs;
    private float[]? _previous;
    private long _previousMs;
    private readonly List<float[]> _signed = []; // everything since the person started, or since what was already read
    private double _signedMs; // when the last frame of it was seen
    private int _raised; // how much of it goes up to the last raised hand
    private bool _understood; // part of it was given back with enough confidence
    private bool _used; // the signs made before it were read one by one
    private readonly bool _signBySign;
    private readonly List<RecognizedSentence> _oneSign = []; // found in _signed, and not given back yet
    private UnreadSigns? _unread;

    /// <summary>When the first frame of <see cref="_signed"/> was seen.</summary>
    private double SignedFromMs => _signedMs - ((_signed.Count - 1) * _frameMs);

    internal LibrasSentenceReader(LibrasSequenceModel model, bool signBySign)
    {
        _model = model;
        _signBySign = signBySign;
        _frameMs = 1000.0 / model.Settings.Fps;
        _turn = new SigningTurn(model.Settings.Pause);
    }

    public IReadOnlyList<RecognizedSentence> Push(ReadOnlySpan<float> frame, long timestampMs)
    {
        if (frame.Length != SignFeatureLayout.FeaturesPerFrame)
        {
            throw new ArgumentException($"Expected {SignFeatureLayout.FeaturesPerFrame} values.", nameof(frame));
        }

        if (_previous is not null && timestampMs <= _previousMs)
        {
            return [];
        }

        List<RecognizedSentence> found = [];
        if (_previous is not null && timestampMs - _previousMs > MaximumGapMs)
        {
            found.AddRange(Finish());
        }

        float[] current = frame.ToArray();
        if (_previous is null)
        {
            _nextGridMs = timestampMs;
        }

        // Nearest observation on a fixed grid, as in training. Blending would invent half-visible hands.
        for (; _nextGridMs <= timestampMs; _nextGridMs += _frameMs)
        {
            bool usePrevious = _previous is not null && _nextGridMs - _previousMs <= timestampMs - _nextGridMs;
            float[] nearest = usePrevious ? _previous! : current;
            _frames.Add(nearest);
            _times.Add((long)_nextGridMs);
            _pending++;
            bool stopped = _turn.Push(nearest);
            (bool left, bool right) = _turn.Raised;
            if (left != right)
            {
                _leading = (_leading * HandMemory) + (right ? 1 : -1);
            }

            if (_turn.Signing)
            {
                _signed.Add(nearest);
                _signedMs = _nextGridMs;
                _raised = left || right ? _signed.Count : _raised;
            }

            if (stopped || _pending >= _model.Settings.Stride)
            {
                Advance(stopped, found);
            }

            KeepUnread(stopped);
        }

        _previous = current;
        _previousMs = timestampMs;
        return found;
    }

    /// <summary>
    /// What the person signed until stopping, once, if no sentence was read in it with enough confidence. A person who
    /// goes on for a whole window is not waited for: then <see cref="Used"/> has to say how much was read.
    /// </summary>
    public UnreadSigns? TakeUnread()
    {
        UnreadSigns? unread = _understood ? null : _unread;
        _unread = null;
        return unread;
    }

    /// <summary>The other frames, of a sign that may not be over, come back with what the person signs next.</summary>
    public void Used(int frames)
    {
        ForgetSigned(Math.Min(frames, _signed.Count));
        _used = true;
    }

    /// <summary>Reads what is left when the person stops, and gets ready for a new stream.</summary>
    public IReadOnlyList<RecognizedSentence> Finish()
    {
        List<RecognizedSentence> found = [];
        Advance(ended: true, found);
        found.AddRange(_oneSign);
        Drop();
        _leading = 0;
        return found;
    }

    /// <summary>Forgets what was being signed, but not which hand the person signs with.</summary>
    public void Drop()
    {
        _frames.Clear();
        _times.Clear();
        _begin = 0;
        _fading = null;
        _shown = null;
        _pending = 0;
        _turn = new SigningTurn(_model.Settings.Pause);
        _previous = null;
        ForgetSigned(_signed.Count);
        _used = false;
        _unread = null;
    }

    private void KeepUnread(bool stopped)
    {
        int window = _model.Settings.Window;
        if (stopped || (_signed.Count >= window && _unread is null))
        {
            if (_understood)
            {
                _unread = null;
                ForgetSigned(_signed.Count);
                _used = false;
                return;
            }

            _unread = new UnreadSigns(AsRightHanded(_signed.GetRange(0, _raised)), stopped, SignedFromMs, _frameMs)
            {
                OneSign = [.. _oneSign],
            };
            if (stopped)
            {
                Used(_signed.Count);
            }
        }
        else if (_signed.Count >= 2 * window)
        {
            ForgetSigned(window); // nobody wants the signs
        }
    }

    private void ForgetSigned(int frames)
    {
        _signed.RemoveRange(0, frames);
        _raised = Math.Max(0, _raised - frames);
        _understood = false;
        _oneSign.RemoveAll(sentence => _signed.Count == 0 || sentence.EndTimestampMs < SignedFromMs);
    }

    private List<float[]> AsRightHanded(List<float[]> frames) => _leading >= LeftHanded
        ? frames
        : frames.ConvertAll(static frame =>
        {
            float[] mirrored = new float[frame.Length];
            SignFeatureLayout.CopyMirrored(frame, mirrored);
            return mirrored;
        });

    private void Advance(bool ended, List<RecognizedSentence> found)
    {
        LibrasSequenceSettings settings = _model.Settings;
        _pending = 0;
        // The newest outputs change while their right context is missing, so they do not vote yet.
        int usable = _frames.Count - (ended ? 0 : settings.Lookahead);
        if (usable <= _begin)
        {
            return;
        }

        float[] input = new float[_frames.Count * SignFeatureLayout.FeaturesPerFrame];
        for (int i = 0; i < _frames.Count; i++)
        {
            Span<float> destination = input.AsSpan(i * SignFeatureLayout.FeaturesPerFrame, SignFeatureLayout.FeaturesPerFrame);
            if (_leading < LeftHanded)
            {
                // Everyone in the training data leads with the right hand, so a left-handed person is read in a mirror.
                SignFeatureLayout.CopyMirrored(_frames[i], destination);
            }
            else
            {
                _frames[i].CopyTo(destination);
            }
        }

        float[] logProbs = _model.Run(input, _frames.Count);
        int classes = settings.Classes;
        ReadOnlySpan<float> open = logProbs.AsSpan((_begin * classes)..(usable * classes));
        IReadOnlyList<DecodedSentence> ready = _model.Decoder.Decode(open, classes, ended ? null : settings.Margin, _fading);
        if (ready.Count == 0 && _frames.Count - _begin > settings.Window)
        {
            // Out of room with readings still competing: give the oldest sentence of the best one, not silence.
            ready = [.. _model.Decoder.Decode(open, classes, fading: _fading).Take(1)];
        }

        foreach (DecodedSentence sentence in ready)
        {
            LibrasKnownSentence known = settings.Sentences[sentence.Sentence];
            bool sure = sentence.Confidence >= settings.MinConfidence;
            long end = _times[_begin + sentence.End - 1];
            // A sign that repeats its movement, or that the camera lost for a moment, is read again before it is over.
            bool goesOn = _shown is (int gloss, long before) && known.Glosses.SequenceEqual([gloss])
                && _times[_begin + sentence.Start] - before < (Repeat + 1.5) * _frameMs;
            if (sure || goesOn)
            {
                _shown = (known.Glosses[^1], end);
            }

            RecognizedSentence read = new(known.Pt, known.En, known.Gloss, (float)sentence.Confidence, end);
            // It may belong to what the person signed before. The hand going up, just before it counts as raised, does not.
            bool late = _signed.Count == 0 || end < SignedFromMs - (2 * _frameMs);
            if (_signBySign && sure && !_understood && known.Glosses.Length == 1 && (_used || !late))
            {
                if (!goesOn && !late)
                {
                    _oneSign.Add(read);
                }

                continue;
            }

            if (sure && !late)
            {
                _understood = true;
                found.AddRange(_oneSign);
                _oneSign.Clear();
            }

            if (!goesOn)
            {
                found.Add(read);
            }
        }

        if (ready.Count > 0)
        {
            _begin += ready[^1].End;
            _fading = settings.Sentences[ready[^1].Sentence].Glosses[^1];
        }

        _begin = Math.Max(_begin, _frames.Count - settings.Window);
        int drop = Math.Max(0, _begin - settings.Context);
        _frames.RemoveRange(0, drop);
        _times.RemoveRange(0, drop);
        _begin -= drop;
    }
}
