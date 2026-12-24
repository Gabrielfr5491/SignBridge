using System.Buffers.Binary;
using System.Collections.Frozen;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using SignBridge.Core.Data;
using SignBridge.Core.Geometry;

namespace SignBridge.Rigging3D.Export;

/// <summary>
/// Real Libras signs retargeted from the VLibras dictionary to <c>brunette-t.glb</c> (see <c>docs/avatar-signs.md</c>).
/// Each sign is stored compressed in <c>models/avatar-signs/signs.bin</c>, and is read and turned into a validated GLB on demand.
/// </summary>
public sealed class LibrasSignLibrary
{
    private const int SupportedFormat = 2;

    private readonly string _blobPath;
    private readonly string[] _bones;
    private readonly string[] _faceChannels;
    private readonly float _quant;
    private readonly FrozenDictionary<string, (int Offset, int Length)> _signs;
    private readonly FrozenDictionary<string, string> _signByConcept;
    private readonly FrozenDictionary<string, string> _directionalSignByConcept;

    private LibrasSignLibrary(PackHeader header, string blobPath)
    {
        if (header.Format != SupportedFormat)
        {
            throw new InvalidDataException($"Unsupported avatar sign pack format {header.Format}.");
        }

        long expected = header.Signs.Values.Max(static entry => (long)entry[0] + entry[1]);
        if (new FileInfo(blobPath) is not { Exists: true } blob || blob.Length != expected)
        {
            throw new InvalidDataException($"'{blobPath}' does not match its header; {expected} bytes were expected.");
        }

        _blobPath = blobPath;
        _bones = header.Bones;
        _faceChannels = header.Face;
        _quant = header.Quant;
        _signs = header.Signs.ToFrozenDictionary(
            static kv => kv.Key,
            static kv => (kv.Value[0], kv.Value[1]),
            StringComparer.Ordinal);
        _signByConcept = header.Concepts.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _directionalSignByConcept = header.Directions.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Library shipped with the application, loaded once.</summary>
    public static LibrasSignLibrary Default => LazyDefault.Value;

    private static readonly Lazy<LibrasSignLibrary> LazyDefault = new(static () => Load(
        ModelFiles.Find("avatar-signs/signs.json"),
        ModelFiles.Find("avatar-signs/signs.bin")));

    public IEnumerable<string> SignNames => _signs.Keys;

    public static LibrasSignLibrary Load(string headerPath, string blobPath)
    {
        PackHeader header = JsonSerializer.Deserialize<PackHeader>(File.ReadAllText(headerPath), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException($"Avatar sign pack header '{headerPath}' is empty.");
        return new LibrasSignLibrary(header, blobPath);
    }

    public bool Contains(string signName) => _signs.ContainsKey(signName);

    /// <summary>Name of the dictionary sign that shows <paramref name="conceptId"/>, if there is one.</summary>
    public string? SignForConcept(string conceptId, string directionalVector = DirectionalVerbCodes.None)
    {
        if (_directionalSignByConcept.TryGetValue(conceptId, out string? verb))
        {
            string? directed = directionalVector switch
            {
                DirectionalVerbCodes.FirstToSecond => $"1S_{verb}_2S",
                DirectionalVerbCodes.SecondToFirst => $"2S_{verb}_1S",
                _ => null,
            };
            if (directed is not null && Contains(directed))
            {
                return directed;
            }
        }

        return _signByConcept.GetValueOrDefault(conceptId);
    }

    /// <summary>Builds the validated GLB clip of <paramref name="signName"/>, or returns null when it is unknown.</summary>
    public GeneratedGlbClip? BuildClip(string signName)
    {
        if (!_signs.TryGetValue(signName, out (int Offset, int Length) entry))
        {
            return null;
        }

        byte[] compressed = new byte[entry.Length];
        using (FileStream blob = File.OpenRead(_blobPath))
        {
            blob.Position = entry.Offset;
            blob.ReadExactly(compressed);
        }

        using ZLibStream inflater = new(new MemoryStream(compressed), CompressionMode.Decompress);
        using MemoryStream inflated = new();
        inflater.CopyTo(inflated);
        return AvatarAnimationBuilder.BuildGlb(Decode(signName, inflated.ToArray()));
    }

    private SignAnimationClipRequest Decode(string signName, ReadOnlySpan<byte> data)
    {
        int frameCount = BinaryPrimitives.ReadUInt16LittleEndian(data);
        int fps = data[2];
        float signStart = BinaryPrimitives.ReadUInt16LittleEndian(data[3..]) / 1000f;
        float signEnd = BinaryPrimitives.ReadUInt16LittleEndian(data[5..]) / 1000f;
        int boneCount = data[7];
        if (boneCount != _bones.Length)
        {
            throw new InvalidDataException($"Avatar sign '{signName}' has {boneCount} bones; expected {_bones.Length}.");
        }

        ReadOnlySpan<byte> still = data.Slice(8, boneCount);
        int valueCount = 0;
        foreach (byte isStill in still)
        {
            valueCount += (isStill == 1 ? 1 : frameCount) * 4;
        }

        ReadOnlySpan<byte> low = data.Slice(8 + boneCount, valueCount);
        ReadOnlySpan<byte> high = data.Slice(8 + boneCount + valueCount, valueCount);
        int next = 0;
        Dictionary<string, Quaternion>[] poses = new Dictionary<string, Quaternion>[frameCount];
        for (int frame = 0; frame < frameCount; frame++)
        {
            poses[frame] = new Dictionary<string, Quaternion>(boneCount, StringComparer.Ordinal);
        }

        float[] components = new float[frameCount * 4];
        for (int bone = 0; bone < boneCount; bone++)
        {
            int stored = still[bone] == 1 ? 1 : frameCount;
            for (int axis = 0; axis < 4; axis++)
            {
                // The first value, the first step, and then how much each step differs from the one before.
                int value = 0;
                int step = 0;
                for (int frame = 0; frame < stored; frame++)
                {
                    int folded = low[next] | (high[next] << 8);
                    next++;
                    int change = (folded >> 1) ^ -(folded & 1);
                    step = frame < 2 ? change : step + change;
                    value += step;
                    components[(frame * 4) + axis] = value / _quant;
                }
            }

            for (int frame = 0; frame < frameCount; frame++)
            {
                int at = Math.Min(frame, stored - 1) * 4;
                poses[frame][_bones[bone]] = Quaternion.Normalize(
                    new Quaternion(components[at], components[at + 1], components[at + 2], components[at + 3]));
            }
        }

        int position = 8 + boneCount + (valueCount * 2);
        int channelCount = data[position++];
        Dictionary<string, IReadOnlyList<float>> face = new(channelCount, StringComparer.Ordinal);
        for (int channel = 0; channel < channelCount; channel++)
        {
            string name = _faceChannels[data[position++]];
            float[] weights = new float[frameCount];
            for (int frame = 0; frame < frameCount; frame++)
            {
                weights[frame] = MathF.Round(data[position++] / 255f, 3);
            }

            face[name] = weights;
        }

        BoneKeyframe[] keyframes = new BoneKeyframe[frameCount];
        for (int frame = 0; frame < frameCount; frame++)
        {
            keyframes[frame] = new BoneKeyframe(frame / (float)fps, poses[frame]);
        }

        return new SignAnimationClipRequest(
            ClipName: signName,
            Keyframes: keyframes,
            TargetFps: fps,
            ApplyAnatomicalClamping: false,
            Performance: new SignPerformance(signStart, signEnd, fps, face));
    }

    private sealed record PackHeader(
        int Format,
        float Quant,
        string[] Bones,
        string[] Face,
        Dictionary<string, string> Concepts,
        Dictionary<string, string> Directions,
        Dictionary<string, int[]> Signs);
}
