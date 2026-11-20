using System.Reflection;
using System.Runtime.CompilerServices;
using MessagePack;
using SignBridge.Core.Contracts;

namespace SignBridge.Tests.Contracts;

public sealed class BinaryContractsSerializationTests
{
    private static readonly Type[] ContractTypes =
    [
        typeof(HolisticFramePayload),
        typeof(HolisticEchoDto),
        typeof(UnifiedTranslationResult),
        typeof(SignToSignPacketDto),
        typeof(TargetAvatarCommandDto),
    ];

    [Fact]
    public void AllBinaryContracts_ShouldBeSealedImmutableRecordsWithMessagePackStringKeys()
    {
        foreach (Type contractType in ContractTypes)
        {
            contractType.IsSealed.Should().BeTrue($"{contractType.Name} should be sealed");
            contractType.GetCustomAttribute<MessagePackObjectAttribute>()
                .Should().NotBeNull($"{contractType.Name} must declare [MessagePackObject]");

            PropertyInfo[] properties = contractType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            properties.Should().NotBeEmpty();

            foreach (PropertyInfo property in properties)
            {
                KeyAttribute? keyAttribute = property.GetCustomAttribute<KeyAttribute>();
                keyAttribute.Should().NotBeNull($"{contractType.Name}.{property.Name} must declare [Key]");
                keyAttribute!.StringKey.Should().NotBeNullOrWhiteSpace(
                    $"{contractType.Name}.{property.Name} must use a camelCase string key for SignalR JS interop");

                if (property.SetMethod is not null)
                {
                    Type[] modifiers = property.SetMethod.ReturnParameter.GetRequiredCustomModifiers();
                    modifiers.Should().Contain(
                        typeof(IsExternalInit),
                        $"{contractType.Name}.{property.Name} must be init-only (immutable)");
                }
            }
        }
    }

    [Fact]
    public void HolisticFramePayload_RoundTripMessagePack_PreservesAllCoordinatesAndBlendshapes()
    {
        float[] poseWorld = Enumerable.Range(0, 99).Select(static i => i * 0.01f).ToArray();
        float[] leftHandWorld = Enumerable.Range(0, 63).Select(static i => -i * 0.005f).ToArray();
        float[] rightHandWorld = Enumerable.Range(0, 63).Select(static i => i * 0.005f).ToArray();
        float[] blendshapes = Enumerable.Range(0, 52).Select(static i => i / 52.0f).ToArray();

        var original = new HolisticFramePayload
        {
            SessionId = "sess-001",
            TimestampMs = 1795123456789L,
            SourceLanguage = "LIBRAS-BR",
            IsMirrored = false,
            PoseWorldLandmarks = poseWorld,
            LeftHandWorldLandmarks = leftHandWorld,
            RightHandWorldLandmarks = rightHandWorld,
            FaceBlendshapes = blendshapes,
        };

        byte[] bytes = MessagePackSerializer.Serialize(original);
        HolisticFramePayload restored = MessagePackSerializer.Deserialize<HolisticFramePayload>(bytes);
        string wireJson = MessagePackSerializer.ConvertToJson(bytes);

        restored.SessionId.Should().Be(original.SessionId);
        restored.TimestampMs.Should().Be(original.TimestampMs);
        restored.SourceLanguage.Should().Be(original.SourceLanguage);
        restored.IsMirrored.Should().BeFalse();
        restored.PoseWorldLandmarks.Should().Equal(poseWorld);
        restored.LeftHandWorldLandmarks.Should().Equal(leftHandWorld);
        restored.RightHandWorldLandmarks.Should().Equal(rightHandWorld);
        restored.FaceBlendshapes.Should().Equal(blendshapes);
        wireJson.Should().Contain("\"timestampMs\"");
        wireJson.Should().Contain("\"poseWorldLandmarks\"");
        wireJson.Should().Contain("\"faceBlendshapes\"");
    }

    [Fact]
    public void UnifiedTranslationResult_RoundTripMessagePack_PreservesProvisionalAndRefinedPayloads()
    {
        var original = new UnifiedTranslationResult
        {
            SessionId = "sess-001",
            TimestampMs = 42000L,
            ConceptId = "VERB_HELP",
            ProvisionalGloss = "AJUDAR",
            RefinedSentence = "Eu te ajudo",
            SourceLanguage = "LIBRAS-BR",
            TargetLanguage = "PT-BR",
            DirectionalVector = "1S_TO_2S",
            Confidence = 0.94f,
            IsFinal = true,
        };

        byte[] bytes = MessagePackSerializer.Serialize(original);
        UnifiedTranslationResult restored = MessagePackSerializer.Deserialize<UnifiedTranslationResult>(bytes);

        restored.Should().BeEquivalentTo(original);
    }

    [Fact]
    public void SignToSignPacketDto_RoundTripMessagePack_PreservesPivotAndOptionalFingerspelling()
    {
        float[] blendshapes = [0.1f, 0.5f, 0.9f];
        var original = new SignToSignPacketDto
        {
            RoomId = "room-42",
            SenderId = "user-a",
            TimestampMs = 99001L,
            SourceLanguage = "LIBRAS-BA",
            TargetLanguage = "ASL-US",
            ConceptId = "VERB_HELP",
            Gloss = "HELP",
            DirectionalVector = "2S_TO_1S",
            FingerspellingWord = "MARIA",
            FaceBlendshapes = blendshapes,
        };

        byte[] bytes = MessagePackSerializer.Serialize(original);
        SignToSignPacketDto restored = MessagePackSerializer.Deserialize<SignToSignPacketDto>(bytes);

        restored.RoomId.Should().Be(original.RoomId);
        restored.SenderId.Should().Be(original.SenderId);
        restored.TimestampMs.Should().Be(original.TimestampMs);
        restored.SourceLanguage.Should().Be(original.SourceLanguage);
        restored.TargetLanguage.Should().Be(original.TargetLanguage);
        restored.ConceptId.Should().Be(original.ConceptId);
        restored.Gloss.Should().Be(original.Gloss);
        restored.DirectionalVector.Should().Be(original.DirectionalVector);
        restored.FingerspellingWord.Should().Be("MARIA");
        restored.FaceBlendshapes.Should().Equal(blendshapes);
    }

    [Fact]
    public void TargetAvatarCommandDto_RoundTripMessagePack_UsesDefaultCrossFadeOf220Milliseconds()
    {
        float[] blendshapes = [0.45f, 0.70f];
        var original = new TargetAvatarCommandDto
        {
            CommandId = "cmd-77",
            TimestampMs = 123456L,
            TargetLanguage = "ASL-US",
            ConceptId = "NOUN_WATER",
            AnimationClipUrl = "/assets/clips/asl/water.glb",
            FingerspellingFallback = null,
            DirectionalVector = null,
            FaceBlendshapes = blendshapes,
            SubtitleText = "Water",
        };

        original.CrossFadeSeconds.Should().Be(0.22f);

        byte[] bytes = MessagePackSerializer.Serialize(original);
        TargetAvatarCommandDto restored = MessagePackSerializer.Deserialize<TargetAvatarCommandDto>(bytes);
        string wireJson = MessagePackSerializer.ConvertToJson(bytes);

        restored.CommandId.Should().Be(original.CommandId);
        restored.TimestampMs.Should().Be(original.TimestampMs);
        restored.TargetLanguage.Should().Be(original.TargetLanguage);
        restored.ConceptId.Should().Be(original.ConceptId);
        restored.AnimationClipUrl.Should().Be(original.AnimationClipUrl);
        restored.FingerspellingFallback.Should().BeNull();
        restored.DirectionalVector.Should().BeNull();
        restored.CrossFadeSeconds.Should().Be(0.22f);
        restored.FaceBlendshapes.Should().Equal(blendshapes);
        restored.SubtitleText.Should().Be("Water");
        wireJson.Should().Contain("\"crossFadeSeconds\"");
    }

    [Fact]
    public void HolisticEchoDto_RoundTripMessagePack_PreservesTelemetryAndLeftHandData()
    {
        float[] leftHand = Enumerable.Range(0, 63).Select(static i => i * 0.01f).ToArray();
        float[] blendshapes = [0.2f, 0.8f];

        var original = new HolisticEchoDto
        {
            SessionId = "sess-echo",
            ClientTimestampMs = 5000L,
            ServerTimestampMs = 5004L,
            FrameSequence = 12L,
            HasLeftHand = true,
            LeftHandWorldLandmarks = leftHand,
            FaceBlendshapes = blendshapes,
        };

        byte[] bytes = MessagePackSerializer.Serialize(original);
        HolisticEchoDto restored = MessagePackSerializer.Deserialize<HolisticEchoDto>(bytes);
        string wireJson = MessagePackSerializer.ConvertToJson(bytes);

        restored.SessionId.Should().Be(original.SessionId);
        restored.ClientTimestampMs.Should().Be(5000L);
        restored.ServerTimestampMs.Should().Be(5004L);
        restored.FrameSequence.Should().Be(12L);
        restored.HasLeftHand.Should().BeTrue();
        restored.LeftHandWorldLandmarks.Should().Equal(leftHand);
        restored.FaceBlendshapes.Should().Equal(blendshapes);
        wireJson.Should().Contain("\"clientTimestampMs\"");
        wireJson.Should().Contain("\"frameSequence\"");
    }
}
