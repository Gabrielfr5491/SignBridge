using SignBridge.Core.Pivot;

namespace SignBridge.Tests.Pivot;

public sealed class SemanticPivotRepositoryTests
{
    [Fact]
    public async Task SeedCatalog_ContainsAll40MvpConcepts_ZeroInventedFalseCognates_AndMarksPendingValidation()
    {
        var repository = new InMemorySemanticPivotRepository();

        IReadOnlyList<ConceptNode> concepts = await repository.GetAllConceptsAsync();
        IReadOnlyList<SignVariant> variants = await repository.GetAllVariantsAsync();
        IReadOnlyList<FingerspellingMap> fingerspelling = await repository.GetAllFingerspellingMapsAsync();
        IReadOnlyList<FalseCognateEntry> falseCognates = await repository.GetFalseCognatesAsync(
            SignLocale.Libras,
            SignLocale.Asl);

        concepts.Should().HaveCount(40);
        concepts.Where(static c => c.IsDirectionalVerb)
            .Select(static c => c.ConceptId)
            .Should().BeEquivalentTo("VERB_HELP", "VERB_GIVE", "VERB_ASK", "VERB_TELL");

        // 40 LIBRAS-BR + 40 ASL-US + 3 LIBRAS-BA + 3 LIBRAS-SP = 86 seed variants
        variants.Should().HaveCount(86);
        variants.Should().OnlyContain(static v => v.ValidationStatus == LinguisticValidationStatus.PendingValidation);
        variants.Where(static v => v.LanguageCode == SignLocale.Libras && v.RegionCode == SignLocale.RegionBrazil)
            .Should().HaveCount(40);
        variants.Where(static v => v.LanguageCode == SignLocale.Asl && v.RegionCode == SignLocale.RegionUnitedStates)
            .Should().HaveCount(40);
        variants.Where(static v => v.LanguageCode == SignLocale.Libras && v.RegionCode == SignLocale.RegionBahia)
            .Should().HaveCount(3);
        variants.Where(static v => v.LanguageCode == SignLocale.Libras && v.RegionCode == SignLocale.RegionSaoPaulo)
            .Should().HaveCount(3);

        // 26 LIBRAS->ASL + 26 ASL->LIBRAS
        fingerspelling.Should().HaveCount(52);
        fingerspelling.Should().OnlyContain(static f => f.ValidationStatus == LinguisticValidationStatus.PendingValidation);

        // No invented false cognates (Rule #4)
        falseCognates.Should().BeEmpty();
    }

    [Fact]
    public async Task ResolveVariant_RegionalFallbackAndExactMatch_WorkAsExpected()
    {
        var repository = new InMemorySemanticPivotRepository();
        SignLocale bahia = SignLocale.Parse("LIBRAS-BA");

        (SignVariant? homeBa, bool homeFallback) = await repository.ResolveVariantAsync("NOUN_HOME", bahia);
        homeBa.Should().NotBeNull();
        homeBa!.RegionCode.Should().Be(SignLocale.RegionBahia);
        homeFallback.Should().BeFalse();

        (SignVariant? waterBa, bool waterFallback) = await repository.ResolveVariantAsync("NOUN_WATER", bahia);
        waterBa.Should().NotBeNull();
        waterBa!.RegionCode.Should().Be(SignLocale.RegionBrazil);
        waterBa.Gloss.Should().Be("AGUA");
        waterFallback.Should().BeTrue();
    }

    [Fact]
    public async Task CachedRepository_HitsUnderlyingRepositoryOnce_AndInvalidatesOnUpsert()
    {
        var inner = new CountingSemanticPivotRepository(new InMemorySemanticPivotRepository());
        using var cached = new CachedSemanticPivotRepository(inner);

        SignLocale librBa = SignLocale.Parse("LIBRAS-BA");
        SignLocale aslUs = SignLocale.Parse("ASL-US");

        for (int i = 0; i < 20; i++)
        {
            (SignVariant? v, bool _) = await cached.ResolveVariantAsync("VERB_HELP", aslUs);
            v.Should().NotBeNull();
            _ = await cached.FindVariantByGlossAsync(librBa, "AGUA");
            _ = await cached.GetFingerspellingMapAsync(SignLocale.Libras, SignLocale.Asl, 'A');
        }

        inner.LoadAllCalls.Should().Be(1);

        SignVariant validatedVariant = new()
        {
            Id = 0,
            ConceptId = "VERB_HELP",
            LanguageCode = SignLocale.Libras,
            RegionCode = SignLocale.RegionBahia,
            Gloss = "AJUDAR",
            AnimationClipUrl = "/assets/clips/libras-ba/ajudar.glb",
            SourceReference = "SignBank UFSC + Revisor Surdo (BA)",
            ValidationStatus = LinguisticValidationStatus.Validated,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };

        await cached.UpsertVariantAsync(validatedVariant);
        (SignVariant? refreshed, bool usedFallback) = await cached.ResolveVariantAsync("VERB_HELP", librBa);

        refreshed.Should().NotBeNull();
        refreshed!.ValidationStatus.Should().Be(LinguisticValidationStatus.Validated);
        refreshed.AnimationClipUrl.Should().Be("/assets/clips/libras-ba/ajudar.glb");
        usedFallback.Should().BeFalse();
        inner.LoadAllCalls.Should().Be(2);

        // Exercise cached pass-throughs, regional fallback inside cached snapshot and manual invalidation
        (SignVariant? waterViaBa, bool waterBaFallback) = await cached.ResolveVariantAsync("NOUN_WATER", librBa);
        waterViaBa.Should().NotBeNull();
        waterViaBa!.RegionCode.Should().Be(SignLocale.RegionBrazil);
        waterBaFallback.Should().BeTrue();

        (await cached.GetConceptAsync("NOUN_WATER")).Should().NotBeNull();
        (await cached.GetAllVariantsAsync()).Should().HaveCount(87);
        (await cached.GetAllFingerspellingMapsAsync()).Should().HaveCount(52);
        (await cached.GetPendingValidationReportAsync()).TotalSignVariants.Should().Be(87);

        cached.InvalidateCache();
        _ = await cached.GetConceptAsync("NOUN_WATER");
        inner.LoadAllCalls.Should().Be(3);
    }

    [Fact]
    public async Task Repository_ValidCitedFalseCognateAndConceptLookups_ArePersistedAndReported()
    {
        var inner = new InMemorySemanticPivotRepository();
        using var cached = new CachedSemanticPivotRepository(inner);

        ConceptNode? help = await inner.GetConceptAsync("VERB_HELP");
        help.Should().NotBeNull();
        help!.IsDirectionalVerb.Should().BeTrue();

        // Insert a cited false cognate entry and confirm persistence + report inclusion
        var cited = new FalseCognateEntry
        {
            Id = 0,
            SourceLanguage = SignLocale.Libras,
            TargetLanguage = SignLocale.Asl,
            Symbol = "CONHECER/DON'T_KNOW_DEMO",
            Category = "LEXICAL_CHECK",
            WarningNote = "Registro de exemplo com fonte citada para teste de persistência.",
            SourceReference = "SignBank UFSC + Revisão Surda (Teste)",
            ValidationStatus = LinguisticValidationStatus.PendingValidation,
            VerifiedByDeafReviewer = false,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };

        await cached.AddFalseCognateAsync(cited);
        IReadOnlyList<FalseCognateEntry> stored = await cached.GetFalseCognatesAsync(SignLocale.Libras, SignLocale.Asl);
        stored.Should().ContainSingle(static f => f.Symbol == "CONHECER/DON'T_KNOW_DEMO");

        PendingValidationReport report = await inner.GetPendingValidationReportAsync();
        report.TotalFalseCognates.Should().Be(1);
        report.PendingFalseCognates.Should().Be(1);
        report.ToMarkdown().Should().Contain("CONHECER/DON'T_KNOW_DEMO");

        // Update existing variant path in InMemory repository & reject invalid status
        SignVariant existing = (await inner.ResolveVariantAsync("NOUN_WATER", SignLocale.DefaultLibras)).Variant!;
        await inner.UpsertVariantAsync(existing with
        {
            ValidationStatus = LinguisticValidationStatus.Validated,
            SourceReference = "SignBank UFSC",
        });
        SignVariant updated = (await inner.ResolveVariantAsync("NOUN_WATER", SignLocale.DefaultLibras)).Variant!;
        updated.ValidationStatus.Should().Be(LinguisticValidationStatus.Validated);

        Action invalidStatus = () => LinguisticValidationStatus.EnsureValid("INVALID", "status");
        invalidStatus.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task AddFalseCognate_WithoutSourceReference_ThrowsArgumentException()
    {
        var repository = new InMemorySemanticPivotRepository();

        var unverified = new FalseCognateEntry
        {
            Id = 0,
            SourceLanguage = SignLocale.Libras,
            TargetLanguage = SignLocale.Asl,
            Symbol = "T",
            Category = "FINGERSPELLING",
            WarningNote = "Supposedly different orientation",
            SourceReference = " ",
            ValidationStatus = LinguisticValidationStatus.PendingValidation,
            VerifiedByDeafReviewer = false,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };

        Func<Task> act = async () => await repository.AddFalseCognateAsync(unverified);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task PendingValidationReport_SummarizesCountsAndRendersDeterministicMarkdown()
    {
        var repository = new InMemorySemanticPivotRepository();

        PendingValidationReport report = await repository.GetPendingValidationReportAsync();
        string markdown = report.ToMarkdown();

        report.TotalConcepts.Should().Be(40);
        report.TotalSignVariants.Should().Be(86);
        report.PendingSignVariants.Should().Be(86);
        report.TotalFingerspellingEntries.Should().Be(52);
        report.PendingFingerspellingEntries.Should().Be(52);
        report.TotalFalseCognates.Should().Be(0);
        report.Items.Should().HaveCount(86 + 52);

        markdown.Should().Contain("PENDENTE_VALIDACAO");
        markdown.Should().Contain("NOUN_WATER");
        markdown.Should().Contain("VERB_HELP");
    }

    [Theory]
    [InlineData("LIBRAS-BR", "LIBRAS", "BR")]
    [InlineData("libras-ba", "LIBRAS", "BA")]
    [InlineData("libras", "LIBRAS", "BR")]
    [InlineData("asl", "ASL", "US")]
    [InlineData("ASL-US", "ASL", "US")]
    public void SignLocale_Parse_NormalizesSupportedLocales(string input, string expectedLang, string expectedRegion)
    {
        SignLocale locale = SignLocale.Parse(input);
        locale.LanguageCode.Should().Be(expectedLang);
        locale.RegionCode.Should().Be(expectedRegion);
        locale.Code.Should().Be($"{expectedLang}-{expectedRegion}");
    }

    [Fact]
    public void SignLocale_ParseInvalid_ThrowsArgumentException()
    {
        Action empty = () => SignLocale.Parse(" ");
        Action unknownLang = () => SignLocale.Parse("LSF-FR");
        Action malformed = () => SignLocale.Parse("LIBRAS-BR-EXTRA");

        empty.Should().Throw<ArgumentException>();
        unknownLang.Should().Throw<ArgumentException>();
        malformed.Should().Throw<ArgumentException>();
    }

    private sealed class CountingSemanticPivotRepository(ISemanticPivotRepository inner) : ISemanticPivotRepository
    {
        public int LoadAllCalls { get; private set; }

        public Task<ConceptNode?> GetConceptAsync(string conceptId, CancellationToken cancellationToken = default)
        {
            return inner.GetConceptAsync(conceptId, cancellationToken);
        }

        public async Task<IReadOnlyList<ConceptNode>> GetAllConceptsAsync(CancellationToken cancellationToken = default)
        {
            LoadAllCalls++;
            return await inner.GetAllConceptsAsync(cancellationToken);
        }

        public Task<IReadOnlyList<SignVariant>> GetAllVariantsAsync(CancellationToken cancellationToken = default)
        {
            return inner.GetAllVariantsAsync(cancellationToken);
        }

        public Task<(SignVariant? Variant, bool UsedRegionalFallback)> ResolveVariantAsync(
            string conceptId,
            SignLocale locale,
            CancellationToken cancellationToken = default)
        {
            return inner.ResolveVariantAsync(conceptId, locale, cancellationToken);
        }

        public Task<(SignVariant? Variant, bool UsedRegionalFallback)> FindVariantByGlossAsync(
            SignLocale locale,
            string gloss,
            CancellationToken cancellationToken = default)
        {
            return inner.FindVariantByGlossAsync(locale, gloss, cancellationToken);
        }

        public Task<IReadOnlyList<FingerspellingMap>> GetAllFingerspellingMapsAsync(CancellationToken cancellationToken = default)
        {
            return inner.GetAllFingerspellingMapsAsync(cancellationToken);
        }

        public Task<FingerspellingMap?> GetFingerspellingMapAsync(
            string sourceLanguage,
            string targetLanguage,
            char letter,
            CancellationToken cancellationToken = default)
        {
            return inner.GetFingerspellingMapAsync(sourceLanguage, targetLanguage, letter, cancellationToken);
        }

        public Task<IReadOnlyList<FalseCognateEntry>> GetFalseCognatesAsync(
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken = default)
        {
            return inner.GetFalseCognatesAsync(sourceLanguage, targetLanguage, cancellationToken);
        }

        public Task UpsertVariantAsync(SignVariant variant, CancellationToken cancellationToken = default)
        {
            return inner.UpsertVariantAsync(variant, cancellationToken);
        }

        public Task AddFalseCognateAsync(FalseCognateEntry entry, CancellationToken cancellationToken = default)
        {
            return inner.AddFalseCognateAsync(entry, cancellationToken);
        }

        public Task<PendingValidationReport> GetPendingValidationReportAsync(CancellationToken cancellationToken = default)
        {
            return inner.GetPendingValidationReportAsync(cancellationToken);
        }
    }
}
