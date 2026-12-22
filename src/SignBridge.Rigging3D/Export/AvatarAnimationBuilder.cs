using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;
using SignBridge.Core.Geometry;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Rigging3D.Export;

/// <summary>
/// Builds, resamples via hemisphere-aligned <see cref="Quaternion.Slerp"/>, exports and strictly validates
/// glTF 2.0 binary (<c>.glb</c>) animation clips targeting the <c>brunette-t.glb</c> humanoid skeleton.
/// </summary>
public static class AvatarAnimationBuilder
{
    private const uint GlbMagic = 0x46546C67u; // "glTF" little-endian
    private const uint GlbVersion2 = 2u;
    private const int GlbHeaderLength = 12;
    private const float MinimumQuaternionLengthSquared = 1e-12f;

    /// <summary>
    /// Computes the shortest-path unit quaternion interpolation between <paramref name="from"/> and <paramref name="to"/>.
    /// </summary>
    public static Quaternion SlerpShortestPath(Quaternion from, Quaternion to, float t)
    {
        EnsureValidQuaternion(from, nameof(from));
        EnsureValidQuaternion(to, nameof(to));

        if (!float.IsFinite(t))
        {
            throw new ArgumentOutOfRangeException(nameof(t), t, "Interpolation factor t must be finite.");
        }

        float clampedT = Math.Clamp(t, 0f, 1f);
        Quaternion normFrom = Quaternion.Normalize(from);
        Quaternion normTo = Quaternion.Normalize(to);

        if (Quaternion.Dot(normFrom, normTo) < 0f)
        {
            normTo = -normTo;
        }

        return Quaternion.Normalize(Quaternion.Slerp(normFrom, normTo, clampedT));
    }

    /// <summary>
    /// Resamples keyframes onto a uniform timeline at <paramref name="targetFps"/> using shortest-path SLERP,
    /// optional per-joint biomechanical clamping and optional One-Euro quaternion smoothing.
    /// </summary>
    public static IReadOnlyList<BoneKeyframe> ResampleKeyframes(
        IReadOnlyList<BoneKeyframe> keyframes,
        int targetFps = 30,
        bool applyAnatomicalClamping = true,
        bool applyOneEuroSmoothing = false,
        OneEuroFilterOptions? smoothingOptions = null)
    {
        ArgumentNullException.ThrowIfNull(keyframes);
        if (keyframes.Count < 2)
        {
            throw new ArgumentException("At least two keyframes are required to build an animation clip.", nameof(keyframes));
        }

        if (targetFps is < 1 or > 120)
        {
            throw new ArgumentOutOfRangeException(nameof(targetFps), targetFps, "Target FPS must be between 1 and 120.");
        }

        ValidateTimeline(keyframes);

        string[] animatedBones = CollectSortedAnimatedBones(keyframes);
        if (animatedBones.Length == 0)
        {
            throw new ArgumentException("Keyframes must animate at least one humanoid bone.", nameof(keyframes));
        }

        float startTime = keyframes[0].TimeSeconds;
        float endTime = keyframes[^1].TimeSeconds;
        float duration = endTime - startTime;
        float step = 1f / targetFps;
        int intervals = Math.Max(1, (int)MathF.Ceiling(duration * targetFps));

        Dictionary<string, OneEuroQuaternionFilter>? filters = applyOneEuroSmoothing
            ? animatedBones.ToDictionary(
                static bone => bone,
                _ => new OneEuroQuaternionFilter(smoothingOptions),
                StringComparer.Ordinal)
            : null;

        Dictionary<string, Quaternion> previousByBone = new(animatedBones.Length, StringComparer.Ordinal);
        List<BoneKeyframe> sampled = new(intervals + 1);

        for (int i = 0; i <= intervals; i++)
        {
            float sampleTime = i == intervals
                ? endTime
                : MathF.Min(endTime, startTime + (i * step));

            Dictionary<string, Quaternion> pose = new(animatedBones.Length, StringComparer.Ordinal);

            foreach (string boneName in animatedBones)
            {
                Quaternion q = SampleBoneAtTime(keyframes, boneName, sampleTime);

                if (applyAnatomicalClamping)
                {
                    q = JointAngleLimits.ClampQuaternion(boneName, q);
                }

                if (filters is not null)
                {
                    float dt = i == 0 ? step : MathF.Max(1e-4f, sampleTime - sampled[i - 1].TimeSeconds);
                    q = filters[boneName].Filter(q, dt);
                    if (applyAnatomicalClamping)
                    {
                        q = JointAngleLimits.ClampQuaternion(boneName, q);
                    }
                }

                if (previousByBone.TryGetValue(boneName, out Quaternion prev) && Quaternion.Dot(prev, q) < 0f)
                {
                    q = -q;
                }

                previousByBone[boneName] = q;
                pose[boneName] = q;
            }

            sampled.Add(new BoneKeyframe(sampleTime, pose));
        }

        return sampled;
    }

    /// <summary>
    /// Exports a validated animation-only glTF 2.0 binary (<c>.glb</c>) targeting <c>brunette-t.glb</c> bone names.
    /// Only bones explicitly referenced by <paramref name="request"/> receive rotation channels so avatar rest
    /// clavicle rotations (<c>LeftShoulder</c>/<c>RightShoulder</c>) remain intact when retargeted in Three.js.
    /// </summary>
    public static GeneratedGlbClip BuildGlb(SignAnimationClipRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClipName);

        IReadOnlyList<BoneKeyframe> resampled = ResampleKeyframes(
            request.Keyframes,
            request.TargetFps,
            request.ApplyAnatomicalClamping,
            request.ApplyOneEuroSmoothing,
            request.SmoothingOptions);

        (NodeBuilder rootNode, Dictionary<string, NodeBuilder> nodesByName) = CreateHumanoidSkeletonNodes();

        string[] animatedBones = CollectSortedAnimatedBones(resampled);
        foreach (string boneName in animatedBones)
        {
            if (!nodesByName.TryGetValue(boneName, out NodeBuilder? node))
            {
                throw new ArgumentException(
                    $"Bone '{boneName}' is not part of the canonical SignBridge humanoid skeleton.",
                    nameof(request));
            }

            var curve = node.UseRotation(request.ClipName);
            Quaternion first = resampled[0].BoneRotations[boneName];
            bool isStill = resampled.All(frame => frame.BoneRotations[boneName] == first);
            foreach (BoneKeyframe frame in isStill ? [resampled[0], resampled[^1]] : resampled)
            {
                curve.WithPoint(frame.TimeSeconds, frame.BoneRotations[boneName]);
            }
        }

        SceneBuilder scene = new(request.ClipName);
        scene.AddNode(rootNode);

        ModelRoot model = scene.ToGltf2();
        model.Asset.Generator = "SignBridge.Rigging3D AvatarAnimationBuilder";

        if (request.Performance is { } performance)
        {
            // Read by the viewer from animations[0].extras.
            model.LogicalAnimations[0].Extras = JsonSerializer.SerializeToNode(
                new
                {
                    signStart = performance.SignStartSeconds,
                    signEnd = performance.SignEndSeconds,
                    faceFps = performance.FaceFps,
                    face = performance.FaceChannels,
                });
        }

        ArraySegment<byte> segment = model.WriteGLB();
        byte[] glbBytes = segment.ToArray();

        GlbValidationResult validation = ValidateGlb(glbBytes);
        if (!validation.IsValid)
        {
            string joinedErrors = string.Join("; ", validation.Errors);
            throw new InvalidOperationException(
                $"Generated GLB clip '{request.ClipName}' failed strict glTF 2.0 validation: {joinedErrors}");
        }

        float duration = resampled[^1].TimeSeconds - resampled[0].TimeSeconds;
        string clipId = string.IsNullOrWhiteSpace(request.ClipId)
            ? request.ClipName
            : request.ClipId.Trim();

        return new GeneratedGlbClip(
            ClipId: clipId,
            ClipName: request.ClipName,
            DurationSeconds: duration,
            FrameCount: resampled.Count,
            GlbBytes: glbBytes,
            Validation: validation);
    }

    /// <summary>
    /// Validates raw <c>.glb</c> bytes against the glTF 2.0 binary container header and SharpGLTF strict schema rules.
    /// </summary>
    public static GlbValidationResult ValidateGlb(ReadOnlyMemory<byte> glbBytes)
    {
        ReadOnlySpan<byte> span = glbBytes.Span;
        if (span.Length < GlbHeaderLength)
        {
            return Invalid("GLB payload is shorter than the 12-byte glTF 2.0 binary header.");
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(span[..4]);
        if (magic != GlbMagic)
        {
            return Invalid(string.Create(CultureInfo.InvariantCulture, $"Invalid GLB magic header 0x{magic:X8}; expected 0x{GlbMagic:X8}."));
        }

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4));
        if (version != GlbVersion2)
        {
            return Invalid(string.Create(CultureInfo.InvariantCulture, $"Unsupported GLB version {version}; expected glTF 2.0."));
        }

        uint declaredLength = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(8, 4));
        if (declaredLength != (uint)span.Length)
        {
            return Invalid(string.Create(
                CultureInfo.InvariantCulture,
                $"GLB header declares {declaredLength} bytes but payload has {span.Length} bytes."));
        }

        try
        {
            using MemoryStream stream = new(glbBytes.ToArray(), writable: false);
            ReadSettings settings = new() { Validation = ValidationMode.Strict };
            ModelRoot model = ModelRoot.ReadGLB(stream, settings);

            int animationCount = model.LogicalAnimations.Count;
            int nodeCount = model.LogicalNodes.Count;
            int channelCount = 0;
            foreach (Animation animation in model.LogicalAnimations)
            {
                channelCount += animation.Channels.Count;
            }

            if (animationCount == 0 || channelCount == 0)
            {
                return new GlbValidationResult(
                    IsValid: false,
                    AnimationCount: animationCount,
                    NodeCount: nodeCount,
                    ChannelCount: channelCount,
                    Errors: ["GLB file contains no skeletal animation tracks or channels."]);
            }

            return new GlbValidationResult(
                IsValid: true,
                AnimationCount: animationCount,
                NodeCount: nodeCount,
                ChannelCount: channelCount,
                Errors: []);
        }
        catch (ModelException ex)
        {
            return Invalid(ex.Message);
        }
        catch (InvalidDataException ex)
        {
            return Invalid(ex.Message);
        }
        catch (EndOfStreamException ex)
        {
            return Invalid(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return Invalid(ex.Message);
        }
        catch (JsonException ex)
        {
            return Invalid(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return Invalid(ex.Message);
        }
    }

    private static GlbValidationResult Invalid(string error)
    {
        return new GlbValidationResult(
            IsValid: false,
            AnimationCount: 0,
            NodeCount: 0,
            ChannelCount: 0,
            Errors: [error]);
    }

    private static void ValidateTimeline(IReadOnlyList<BoneKeyframe> keyframes)
    {
        float previousTime = -1f;
        for (int i = 0; i < keyframes.Count; i++)
        {
            BoneKeyframe frame = keyframes[i];
            ArgumentNullException.ThrowIfNull(frame);
            ArgumentNullException.ThrowIfNull(frame.BoneRotations);

            if (!float.IsFinite(frame.TimeSeconds) || frame.TimeSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(keyframes),
                    frame.TimeSeconds,
                    "Keyframe timestamps must be finite and non-negative.");
            }

            if (i > 0 && frame.TimeSeconds <= previousTime)
            {
                throw new ArgumentException(
                    "Keyframe timestamps must be strictly increasing.",
                    nameof(keyframes));
            }

            foreach ((string bone, Quaternion q) in frame.BoneRotations)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(bone);
                EnsureValidQuaternion(q, nameof(keyframes));
            }

            previousTime = frame.TimeSeconds;
        }
    }

    private static string[] CollectSortedAnimatedBones(IReadOnlyList<BoneKeyframe> keyframes)
    {
        HashSet<string> bones = new(StringComparer.Ordinal);
        foreach (BoneKeyframe frame in keyframes)
        {
            foreach (string boneName in frame.BoneRotations.Keys)
            {
                bones.Add(boneName);
            }
        }

        string[] ordered = [.. bones];
        Array.Sort(ordered, StringComparer.Ordinal);
        return ordered;
    }

    private static Quaternion SampleBoneAtTime(
        IReadOnlyList<BoneKeyframe> keyframes,
        string boneName,
        float sampleTime)
    {
        if (sampleTime <= keyframes[0].TimeSeconds)
        {
            return GetBoneOrIdentity(keyframes[0], boneName);
        }

        if (sampleTime >= keyframes[^1].TimeSeconds)
        {
            return GetBoneOrIdentity(keyframes[^1], boneName);
        }

        for (int i = 0; i < keyframes.Count - 1; i++)
        {
            BoneKeyframe a = keyframes[i];
            BoneKeyframe b = keyframes[i + 1];
            if (sampleTime >= a.TimeSeconds && sampleTime <= b.TimeSeconds)
            {
                float span = b.TimeSeconds - a.TimeSeconds;
                float t = span > 1e-6f ? (sampleTime - a.TimeSeconds) / span : 0f;
                return SlerpShortestPath(
                    GetBoneOrIdentity(a, boneName),
                    GetBoneOrIdentity(b, boneName),
                    t);
            }
        }

        return GetBoneOrIdentity(keyframes[^1], boneName);
    }

    private static Quaternion GetBoneOrIdentity(BoneKeyframe frame, string boneName)
    {
        return frame.BoneRotations.TryGetValue(boneName, out Quaternion rotation)
            ? Quaternion.Normalize(rotation)
            : Quaternion.Identity;
    }

    private static (NodeBuilder Root, Dictionary<string, NodeBuilder> NodesByName) CreateHumanoidSkeletonNodes()
    {
        Dictionary<string, NodeBuilder> map = new(44, StringComparer.Ordinal);

        NodeBuilder AddChild(NodeBuilder parent, string name)
        {
            NodeBuilder child = parent.CreateNode(name);
            map[name] = child;
            return child;
        }

        NodeBuilder hips = new(HumanoidBoneNames.Hips);
        map[HumanoidBoneNames.Hips] = hips;

        NodeBuilder spine = AddChild(hips, HumanoidBoneNames.Spine);
        NodeBuilder spine1 = AddChild(spine, HumanoidBoneNames.Spine1);
        NodeBuilder spine2 = AddChild(spine1, HumanoidBoneNames.Spine2);

        NodeBuilder neck = AddChild(spine2, HumanoidBoneNames.Neck);
        _ = AddChild(neck, HumanoidBoneNames.Head);

        NodeBuilder leftShoulder = AddChild(spine2, HumanoidBoneNames.LeftShoulder);
        NodeBuilder leftArm = AddChild(leftShoulder, HumanoidBoneNames.LeftArm);
        NodeBuilder leftForeArm = AddChild(leftArm, HumanoidBoneNames.LeftForeArm);
        NodeBuilder leftHand = AddChild(leftForeArm, HumanoidBoneNames.LeftHand);
        BuildFingerChains(leftHand, HumanoidBoneNames.LeftHand, map);

        NodeBuilder rightShoulder = AddChild(spine2, HumanoidBoneNames.RightShoulder);
        NodeBuilder rightArm = AddChild(rightShoulder, HumanoidBoneNames.RightArm);
        NodeBuilder rightForeArm = AddChild(rightArm, HumanoidBoneNames.RightForeArm);
        NodeBuilder rightHand = AddChild(rightForeArm, HumanoidBoneNames.RightHand);
        BuildFingerChains(rightHand, HumanoidBoneNames.RightHand, map);

        return (hips, map);
    }

    private static void BuildFingerChains(
        NodeBuilder handNode,
        string handPrefix,
        Dictionary<string, NodeBuilder> map)
    {
        ReadOnlySpan<string> fingers = ["Thumb", "Index", "Middle", "Ring", "Pinky"];
        foreach (string finger in fingers)
        {
            string b1 = $"{handPrefix}{finger}1";
            string b2 = $"{handPrefix}{finger}2";
            string b3 = $"{handPrefix}{finger}3";

            NodeBuilder n1 = handNode.CreateNode(b1);
            NodeBuilder n2 = n1.CreateNode(b2);
            NodeBuilder n3 = n2.CreateNode(b3);

            map[b1] = n1;
            map[b2] = n2;
            map[b3] = n3;
        }
    }

    private static void EnsureValidQuaternion(Quaternion q, string paramName)
    {
        if (!float.IsFinite(q.X)
            || !float.IsFinite(q.Y)
            || !float.IsFinite(q.Z)
            || !float.IsFinite(q.W)
            || q.LengthSquared() <= MinimumQuaternionLengthSquared)
        {
            throw new ArgumentException("Quaternion must be finite and have non-zero magnitude.", paramName);
        }
    }
}
