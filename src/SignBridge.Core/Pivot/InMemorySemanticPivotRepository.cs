namespace SignBridge.Core.Pivot;

/// <summary>
/// Thread-safe in-memory semantic pivot repository seeded with <see cref="MvpSemanticSeedCatalog"/>.
/// </summary>
public sealed class InMemorySemanticPivotRepository : ISemanticPivotRepository
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, ConceptNode> _concepts;
    private readonly List<SignVariant> _variants;
    private readonly List<FingerspellingMap> _fingerspellingMaps;
    private readonly List<FalseCognateEntry> _falseCognates;
    private long _nextVariantId;
    private long _nextCognateId;

    public InMemorySemanticPivotRepository()
    {
        _concepts = MvpSemanticSeedCatalog.Concepts.ToDictionary(
            static c => c.ConceptId,
            StringComparer.OrdinalIgnoreCase);

        _variants = [.. MvpSemanticSeedCatalog.SignVariants];
        _fingerspellingMaps = [.. MvpSemanticSeedCatalog.FingerspellingMaps];
        _falseCognates = [.. MvpSemanticSeedCatalog.FalseCognates];

        _nextVariantId = _variants.Count > 0 ? _variants.Max(static v => v.Id) + 1 : 1;
        _nextCognateId = _falseCognates.Count > 0 ? _falseCognates.Max(static f => f.Id) + 1 : 1;
    }

    public Task<ConceptNode?> GetConceptAsync(string conceptId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            _concepts.TryGetValue(conceptId, out ConceptNode? concept);
            return Task.FromResult(concept);
        }
    }

    public Task<IReadOnlyList<ConceptNode>> GetAllConceptsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            IReadOnlyList<ConceptNode> result = _concepts.Values
                .OrderBy(static c => c.ConceptId, StringComparer.Ordinal)
                .ToArray();
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<SignVariant>> GetAllVariantsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            IReadOnlyList<SignVariant> result = _variants.ToArray();
            return Task.FromResult(result);
        }
    }

    public Task<(SignVariant? Variant, bool UsedRegionalFallback)> ResolveVariantAsync(
        string conceptId,
        SignLocale locale,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            SignVariant? exact = _variants.FirstOrDefault(v =>
                string.Equals(v.ConceptId, conceptId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.LanguageCode, locale.LanguageCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.RegionCode, locale.RegionCode, StringComparison.OrdinalIgnoreCase));

            if (exact is not null)
            {
                return Task.FromResult<(SignVariant?, bool)>((exact, false));
            }

            string defaultRegion = SignLocale.DefaultRegionFor(locale.LanguageCode);
            if (!string.Equals(locale.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase))
            {
                SignVariant? fallback = _variants.FirstOrDefault(v =>
                    string.Equals(v.ConceptId, conceptId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.LanguageCode, locale.LanguageCode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase));

                if (fallback is not null)
                {
                    return Task.FromResult<(SignVariant?, bool)>((fallback, true));
                }
            }

            return Task.FromResult<(SignVariant?, bool)>((null, false));
        }
    }

    public Task<(SignVariant? Variant, bool UsedRegionalFallback)> FindVariantByGlossAsync(
        SignLocale locale,
        string gloss,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gloss);
        cancellationToken.ThrowIfCancellationRequested();

        string trimmedGloss = gloss.Trim();

        using (_sync.EnterScope())
        {
            SignVariant? exact = _variants.FirstOrDefault(v =>
                string.Equals(v.LanguageCode, locale.LanguageCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.RegionCode, locale.RegionCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.Gloss, trimmedGloss, StringComparison.OrdinalIgnoreCase));

            if (exact is not null)
            {
                return Task.FromResult<(SignVariant?, bool)>((exact, false));
            }

            string defaultRegion = SignLocale.DefaultRegionFor(locale.LanguageCode);
            if (!string.Equals(locale.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase))
            {
                SignVariant? fallback = _variants.FirstOrDefault(v =>
                    string.Equals(v.LanguageCode, locale.LanguageCode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.Gloss, trimmedGloss, StringComparison.OrdinalIgnoreCase));

                if (fallback is not null)
                {
                    return Task.FromResult<(SignVariant?, bool)>((fallback, true));
                }
            }

            return Task.FromResult<(SignVariant?, bool)>((null, false));
        }
    }

    public Task<IReadOnlyList<FingerspellingMap>> GetAllFingerspellingMapsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            IReadOnlyList<FingerspellingMap> result = _fingerspellingMaps.ToArray();
            return Task.FromResult(result);
        }
    }

    public Task<FingerspellingMap?> GetFingerspellingMapAsync(
        string sourceLanguage,
        string targetLanguage,
        char letter,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedLetter = char.ToUpperInvariant(letter).ToString();

        using (_sync.EnterScope())
        {
            FingerspellingMap? match = _fingerspellingMaps.FirstOrDefault(f =>
                string.Equals(f.SourceLanguage, sourceLanguage, StringComparison.OrdinalIgnoreCase)
                && string.Equals(f.TargetLanguage, targetLanguage, StringComparison.OrdinalIgnoreCase)
                && string.Equals(f.Letter, normalizedLetter, StringComparison.OrdinalIgnoreCase));

            return Task.FromResult(match);
        }
    }

    public Task<IReadOnlyList<FalseCognateEntry>> GetFalseCognatesAsync(
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            IReadOnlyList<FalseCognateEntry> result = _falseCognates
                .Where(c =>
                    string.Equals(c.SourceLanguage, sourceLanguage, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(c.TargetLanguage, targetLanguage, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            return Task.FromResult(result);
        }
    }

    public Task UpsertVariantAsync(SignVariant variant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variant);
        LinguisticValidationStatus.EnsureValid(variant.ValidationStatus, nameof(variant));
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            if (!_concepts.ContainsKey(variant.ConceptId))
            {
                throw new KeyNotFoundException($"ConceptId '{variant.ConceptId}' does not exist in pivot catalog.");
            }

            int existingIndex = _variants.FindIndex(v =>
                string.Equals(v.ConceptId, variant.ConceptId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.LanguageCode, variant.LanguageCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(v.RegionCode, variant.RegionCode, StringComparison.OrdinalIgnoreCase));

            if (existingIndex >= 0)
            {
                SignVariant current = _variants[existingIndex];
                _variants[existingIndex] = variant with { Id = current.Id };
            }
            else
            {
                _variants.Add(variant with { Id = variant.Id > 0 ? variant.Id : _nextVariantId++ });
            }
        }

        return Task.CompletedTask;
    }

    public Task AddFalseCognateAsync(FalseCognateEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            _falseCognates.Add(entry with { Id = entry.Id > 0 ? entry.Id : _nextCognateId++ });
        }

        return Task.CompletedTask;
    }

    public Task<PendingValidationReport> GetPendingValidationReportAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using (_sync.EnterScope())
        {
            PendingValidationReport report = PendingValidationReport.Create(
                _concepts.Values.ToArray(),
                _variants.ToArray(),
                _fingerspellingMaps.ToArray(),
                _falseCognates.ToArray());
            return Task.FromResult(report);
        }
    }
}
