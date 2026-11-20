using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Tests.Pivot;

public sealed class CrossSignTranslationServiceTests : IDisposable
{
    private readonly CachedSemanticPivotRepository _repository = new(new InMemorySemanticPivotRepository());
    private readonly CrossSignTranslationService _translator;

    public CrossSignTranslationServiceTests()
    {
        _translator = new CrossSignTranslationService(_repository);
    }

    public void Dispose()
    {
        _repository.Dispose();
    }

    [Fact]
    public async Task RoundTrip_All40MvpConcepts_ConceptToLibrasToAslToLibras_ReturnsSameConcept()
    {
        IReadOnlyList<ConceptNode> allConcepts = await _repository.GetAllConceptsAsync();
        allConcepts.Should().HaveCount(40);

        foreach (ConceptNode concept in allConcepts)
        {
            CrossSignTranslationResult toAsl = await _translator.TranslateAsync(new CrossSignTranslationRequest
            {
                RoomId = "room-roundtrip",
                SenderId = "signer-br",
                TimestampMs = 1000L,
                SourceLocale = SignLocale.LibrasBr,
                TargetLocale = SignLocale.AslUs,
                ConceptId = concept.ConceptId,
            });

            toAsl.IsFingerspelled.Should().BeFalse();
            toAsl.ConceptId.Should().Be(concept.ConceptId);
            toAsl.Packet.ConceptId.Should().Be(concept.ConceptId);

            // Round-trip from ASL gloss (without passing ConceptId) back to LIBRAS-BR
            CrossSignTranslationResult backToLibras = await _translator.TranslateAsync(new CrossSignTranslationRequest
            {
                RoomId = "room-roundtrip",
                SenderId = "signer-us",
                TimestampMs = 1033L,
                SourceLocale = SignLocale.AslUs,
                TargetLocale = SignLocale.LibrasBr,
                SourceGloss = toAsl.Packet.Gloss,
            });

            backToLibras.IsFingerspelled.Should().BeFalse();
            backToLibras.ConceptId.Should().Be(concept.ConceptId);
            backToLibras.Packet.ConceptId.Should().Be(concept.ConceptId);

            (SignVariant? originalLibras, _) = await _repository.ResolveVariantAsync(
                concept.ConceptId,
                SignLocale.DefaultLibras);
            backToLibras.Packet.Gloss.Should().Be(originalLibras!.Gloss);
        }
    }

    [Theory]
    [InlineData("VERB_HELP", DirectionalVerbCodes.FirstToSecond)]
    [InlineData("VERB_HELP", DirectionalVerbCodes.SecondToFirst)]
    [InlineData("VERB_GIVE", DirectionalVerbCodes.LeftToRight)]
    [InlineData("VERB_ASK", DirectionalVerbCodes.SecondToFirst)]
    [InlineData("VERB_TELL", DirectionalVerbCodes.FirstToSecond)]
    public async Task Translate_DirectionalVerbs_PreservesSpatialVectorAcrossPivot(
        string conceptId,
        string directionalVector)
    {
        CrossSignTranslationResult result = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-dir",
            SenderId = "user-a",
            TimestampMs = 2000L,
            SourceLocale = SignLocale.LibrasBr,
            TargetLocale = SignLocale.AslUs,
            ConceptId = conceptId,
            DirectionalVector = directionalVector,
        });

        result.Packet.DirectionalVector.Should().Be(directionalVector);
        result.AvatarCommand.DirectionalVector.Should().Be(directionalVector);
    }

    [Fact]
    public async Task Translate_LiveFacialBlendshapes_PassesThrough52CoefficientsUntouched()
    {
        float[] originalBlendshapes = Enumerable.Range(0, 52)
            .Select(static i => MathF.Round((i + 1) / 53.0f, 6))
            .ToArray();

        CrossSignTranslationResult result = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-face",
            SenderId = "user-br",
            TimestampMs = 3000L,
            SourceLocale = SignLocale.LibrasBr,
            TargetLocale = SignLocale.AslUs,
            ConceptId = "SYMPTOM_PAIN",
            FaceBlendshapes = originalBlendshapes,
        });

        result.Packet.FaceBlendshapes.Should().HaveCount(52);
        result.Packet.FaceBlendshapes.Should().Equal(originalBlendshapes);
        result.AvatarCommand.FaceBlendshapes.Should().Equal(originalBlendshapes);

        // Mutating caller array afterwards must not mutate already-produced immutable DTOs
        originalBlendshapes[0] = 0.9999f;
        result.Packet.FaceBlendshapes[0].Should().NotBe(0.9999f);
    }

    [Fact]
    public async Task Translate_ProperNounAndOutOfVocabularyTerm_RouteToNormalizedFingerspelling()
    {
        float[] blendshapes = [0.25f, 0.75f];

        CrossSignTranslationResult properNoun = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-fs",
            SenderId = "user-br",
            TimestampMs = 4000L,
            SourceLocale = SignLocale.LibrasBr,
            TargetLocale = SignLocale.AslUs,
            IsProperNoun = true,
            ProperNounText = "João",
            FaceBlendshapes = blendshapes,
        });

        properNoun.IsFingerspelled.Should().BeTrue();
        properNoun.ConceptId.Should().Be(CrossSignTranslationService.FingerspellingConceptId);
        properNoun.Packet.FingerspellingWord.Should().Be("JOAO");
        properNoun.AvatarCommand.FingerspellingFallback.Should().Be("JOAO");
        properNoun.AvatarCommand.AnimationClipUrl.Should().BeNull();
        properNoun.AvatarCommand.CrossFadeSeconds.Should().Be(0.22f);
        properNoun.AvatarCommand.FaceBlendshapes.Should().Equal(blendshapes);
        properNoun.FingerspellingSteps.Select(static s => s.Letter).Should().Equal('J', 'O', 'A', 'O');
        properNoun.FingerspellingSteps.Should().OnlyContain(static s => s.TargetPoseKey.StartsWith("asl_letter_", StringComparison.Ordinal));

        CrossSignTranslationResult oovWord = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-fs",
            SenderId = "user-us",
            TimestampMs = 4033L,
            SourceLocale = SignLocale.AslUs,
            TargetLocale = SignLocale.LibrasBr,
            SourceGloss = "CURITIBA",
        });

        oovWord.IsFingerspelled.Should().BeTrue();
        oovWord.Packet.FingerspellingWord.Should().Be("CURITIBA");
        oovWord.FingerspellingSteps.Should().HaveCount(8);
        oovWord.FingerspellingSteps[0].TargetPoseKey.Should().Be("libras_letter_c");
    }

    [Fact]
    public async Task Translate_RegionalDialect_UsesRegionalVariantOrFallsBackToDefaultRegion()
    {
        CrossSignTranslationResult baDirect = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-reg",
            SenderId = "user-us",
            TimestampMs = 6000L,
            SourceLocale = SignLocale.AslUs,
            TargetLocale = SignLocale.LibrasBa,
            SourceGloss = "HOME",
        });

        baDirect.ConceptId.Should().Be("NOUN_HOME");
        baDirect.Packet.TargetLanguage.Should().Be(SignLocale.LibrasBa);
        baDirect.UsedRegionalFallback.Should().BeFalse();

        CrossSignTranslationResult baFallback = await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-reg",
            SenderId = "user-us",
            TimestampMs = 6033L,
            SourceLocale = SignLocale.AslUs,
            TargetLocale = SignLocale.LibrasBa,
            SourceGloss = "WATER",
        });

        baFallback.ConceptId.Should().Be("NOUN_WATER");
        baFallback.Packet.TargetLanguage.Should().Be(SignLocale.LibrasBa);
        baFallback.Packet.Gloss.Should().Be("AGUA");
        baFallback.UsedRegionalFallback.Should().BeTrue();
    }

    [Fact]
    public async Task Translate_MissingInputOrMissingLetters_ThrowsArgumentException()
    {
        Func<Task> emptyRequest = async () => await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-err",
            SenderId = "user-a",
            TimestampMs = 5000L,
            SourceLocale = SignLocale.LibrasBr,
            TargetLocale = SignLocale.AslUs,
        });

        Func<Task> digitsOnlyProperNoun = async () => await _translator.TranslateAsync(new CrossSignTranslationRequest
        {
            RoomId = "room-err",
            SenderId = "user-a",
            TimestampMs = 5001L,
            SourceLocale = SignLocale.LibrasBr,
            TargetLocale = SignLocale.AslUs,
            IsProperNoun = true,
            ProperNounText = "12345",
        });

        await emptyRequest.Should().ThrowAsync<ArgumentException>();
        await digitsOnlyProperNoun.Should().ThrowAsync<ArgumentException>();
    }
}
