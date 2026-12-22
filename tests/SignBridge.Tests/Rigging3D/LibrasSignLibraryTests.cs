using System.Numerics;
using System.Text.Json.Nodes;
using SharpGLTF.Schema2;
using SignBridge.Api.Clips;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Export;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Tests.Rigging3D;

public sealed class LibrasSignLibraryTests
{
    private static readonly LibrasSignLibrary Library = LibrasSignLibrary.Default;

    [Fact]
    public void Default_ShouldHaveEveryConceptLetterDigitAndDirectionalForm()
    {
        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            Library.Contains(Library.SignForConcept(concept.ConceptId)!).Should().BeTrue(because: concept.ConceptId);
        }

        "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".ToCharArray().Should().OnlyContain(c => Library.Contains(c.ToString()));
        Library.SignNames.Should().HaveCountGreaterThan(4000);
        Library.SignForConcept("VERB_HELP", DirectionalVerbCodes.FirstToSecond).Should().Be("1S_AJUDAR_2S");
        Library.SignForConcept("VERB_HELP", DirectionalVerbCodes.SecondToFirst).Should().Be("2S_AJUDAR_1S");
        Library.SignForConcept("VERB_HELP", DirectionalVerbCodes.LeftToRight).Should().Be("AJUDAR");
        Library.SignForConcept("NOUN_WATER", DirectionalVerbCodes.FirstToSecond).Should().Be("ÁGUA");
    }

    [Theory]
    [InlineData("ÁGUA")]
    [InlineData("AJUDAR")]
    [InlineData("A")]
    [InlineData("BOM_DIA")]
    public void BuildClip_ShouldCarryUnitRotationsSignWindowAndFace(string sign)
    {
        GeneratedGlbClip clip = Library.BuildClip(sign)!;

        clip.Validation.IsValid.Should().BeTrue();
        using MemoryStream stream = new(clip.GlbBytes.ToArray());
        Animation animation = ModelRoot.ReadGLB(stream).LogicalAnimations.Single();
        animation.Channels.Select(static c => c.TargetNode.Name).Should().Contain(
            [HumanoidBoneNames.RightArm, HumanoidBoneNames.RightHand, "RightHandIndex1", HumanoidBoneNames.LeftArm]);
        foreach (AnimationChannel channel in animation.Channels)
        {
            channel.GetRotationSampler().GetLinearKeys().Should().OnlyContain(k => MathF.Abs(k.Value.Length() - 1f) < 1e-3f);
        }

        JsonNode extras = animation.Extras!;
        float start = extras["signStart"]!.GetValue<float>();
        float end = extras["signEnd"]!.GetValue<float>();
        start.Should().BeGreaterThan(0f);
        end.Should().BeGreaterThan(start).And.BeLessThan(clip.DurationSeconds);
        foreach ((string _, JsonNode? weights) in extras["face"]!.AsObject())
        {
            weights!.AsArray().Should().HaveCount(clip.FrameCount);
            weights.AsArray().Select(static w => w!.GetValue<float>()).Should().OnlyContain(static w => w >= 0f && w <= 1f);
        }
    }

    [Fact]
    public void BuildClip_Water_ShouldBringTheRightHandToTheFace()
    {
        // The invented "água" stopped in front of the chest. The real one is an L hand at the chin.
        GeneratedGlbClip clip = Library.BuildClip("ÁGUA")!;
        using MemoryStream stream = new(clip.GlbBytes.ToArray());
        ModelRoot model = ModelRoot.ReadGLB(stream);
        Animation animation = model.LogicalAnimations.Single();
        JsonNode extras = animation.Extras!;
        float middle = (extras["signStart"]!.GetValue<float>() + extras["signEnd"]!.GetValue<float>()) / 2f;

        Quaternion At(string bone) => animation.Channels
            .Single(c => c.TargetNode.Name == bone).GetRotationSampler().CreateCurveSampler().GetPoint(middle);
        Quaternion arm = BoneKinematicsCalculator.RightShoulderWorldBind * At(HumanoidBoneNames.RightArm);
        Vector3 shoulder = new(-0.126f, 1.454f, -0.022f);
        Vector3 wrist = shoulder
            + Vector3.Transform(Vector3.UnitY * 0.26884f, arm)
            + Vector3.Transform(Vector3.UnitY * 0.25738f, arm * At(HumanoidBoneNames.RightForeArm));

        wrist.Y.Should().BeGreaterThan(1.38f);
        wrist.X.Should().BeGreaterThan(-0.12f);
        wrist.Z.Should().BeGreaterThan(0.05f);
    }

    [Fact]
    public void BuildClip_UnknownSign_ShouldReturnNull() => Library.BuildClip("NÃO_EXISTE_ISSO").Should().BeNull();

    [Fact]
    public void ValidatedClipStore_ShouldServeRealSignsForLibrasAndPlaceholdersForAsl()
    {
        using var store = new ValidatedClipStore();

        store.ConceptClipCount.Should().Be(40);
        store.LetterClipCount.Should().Be(26);

        ValidatedClipStore.ClipEntry water = store.FindConceptClip("noun_water.glb")!;
        water.Clip.ClipName.Should().Be("ÁGUA");
        store.FindConceptClip("NOUN_WATER", "LIBRAS-BA")!.ETag.Should().Be(water.ETag);
        store.FindSignClip("ÁGUA.glb")!.ETag.Should().Be(water.ETag);
        store.FindConceptClip("NOUN_WATER", "ASL-US")!.ETag.Should().NotBe(water.ETag);

        store.FindConceptClip("VERB_HELP", "LIBRAS-BR", DirectionalVerbCodes.FirstToSecond)!.Clip.ClipName.Should().Be("1S_AJUDAR_2S");
        store.FindLetterClip("g.glb")!.Clip.ClipName.Should().Be("G");

        store.FindConceptClip("UNKNOWN_CONCEPT.glb").Should().BeNull();
        store.FindLetterClip("12.glb").Should().BeNull();
        store.FindSignClip("../signs").Should().BeNull();
    }
}
