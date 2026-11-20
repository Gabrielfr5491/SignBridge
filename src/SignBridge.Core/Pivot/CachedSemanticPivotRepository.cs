using System.Collections.Frozen;

namespace SignBridge.Core.Pivot;

/// <summary>
/// Immutable in-memory hot-path cache decorator over <see cref="ISemanticPivotRepository"/> (ADR 0003).
/// Ensures O(1) dictionary reads at 30 FPS without hitting PostgreSQL on every frame.
/// </summary>
public sealed class CachedSemanticPivotRepository : ISemanticPivotRepository, IDisposable
{
    private readonly ISemanticPivotRepository _inner;
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private PivotSnapshot? _snapshot;

    public CachedSemanticPivotRepository(ISemanticPivotRepository inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    public async Task<ConceptNode?> GetConceptAsync(string conceptId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.ConceptsById.GetValueOrDefault(conceptId);
    }

    public async Task<IReadOnlyList<ConceptNode>> GetAllConceptsAsync(CancellationToken cancellationToken = default)
    {
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Concepts;
    }

    public async Task<IReadOnlyList<SignVariant>> GetAllVariantsAsync(CancellationToken cancellationToken = default)
    {
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Variants;
    }

    public async Task<(SignVariant? Variant, bool UsedRegionalFallback)> ResolveVariantAsync(
        string conceptId,
        SignLocale locale,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);

        VariantLookupKey exactKey = new(
            conceptId.ToUpperInvariant(),
            locale.LanguageCode.ToUpperInvariant(),
            locale.RegionCode.ToUpperInvariant());

        if (snapshot.VariantsByConceptLocale.TryGetValue(exactKey, out SignVariant? exact))
        {
            return (exact, false);
        }

        string defaultRegion = SignLocale.DefaultRegionFor(locale.LanguageCode);
        if (!string.Equals(locale.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase))
        {
            VariantLookupKey fallbackKey = new(
                conceptId.ToUpperInvariant(),
                locale.LanguageCode.ToUpperInvariant(),
                defaultRegion);

            if (snapshot.VariantsByConceptLocale.TryGetValue(fallbackKey, out SignVariant? fallback))
            {
                return (fallback, true);
            }
        }

        return (null, false);
    }

    public async Task<(SignVariant? Variant, bool UsedRegionalFallback)> FindVariantByGlossAsync(
        SignLocale locale,
        string gloss,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gloss);
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);

        string normalizedGloss = gloss.Trim().ToUpperInvariant();
        GlossLookupKey exactKey = new(
            locale.LanguageCode.ToUpperInvariant(),
            locale.RegionCode.ToUpperInvariant(),
            normalizedGloss);

        if (snapshot.VariantsByGlossLocale.TryGetValue(exactKey, out SignVariant? exact))
        {
            return (exact, false);
        }

        string defaultRegion = SignLocale.DefaultRegionFor(locale.LanguageCode);
        if (!string.Equals(locale.RegionCode, defaultRegion, StringComparison.OrdinalIgnoreCase))
        {
            GlossLookupKey fallbackKey = new(
                locale.LanguageCode.ToUpperInvariant(),
                defaultRegion,
                normalizedGloss);

            if (snapshot.VariantsByGlossLocale.TryGetValue(fallbackKey, out SignVariant? fallback))
            {
                return (fallback, true);
            }
        }

        return (null, false);
    }

    public async Task<IReadOnlyList<FingerspellingMap>> GetAllFingerspellingMapsAsync(CancellationToken cancellationToken = default)
    {
        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.FingerspellingMaps;
    }

    public async Task<FingerspellingMap?> GetFingerspellingMapAsync(
        string sourceLanguage,
        string targetLanguage,
        char letter,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);

        PivotSnapshot snapshot = await EnsureSnapshotAsync(cancellationToken).ConfigureAwait(false);
        FingerspellingLookupKey key = new(
            sourceLanguage.ToUpperInvariant(),
            targetLanguage.ToUpperInvariant(),
            char.ToUpperInvariant(letter).ToString());

        return snapshot.FingerspellingByKey.GetValueOrDefault(key);
    }

    public Task<IReadOnlyList<FalseCognateEntry>> GetFalseCognatesAsync(
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        return _inner.GetFalseCognatesAsync(sourceLanguage, targetLanguage, cancellationToken);
    }

    public async Task UpsertVariantAsync(SignVariant variant, CancellationToken cancellationToken = default)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _inner.UpsertVariantAsync(variant, cancellationToken).ConfigureAwait(false);
            _snapshot = null;
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    public async Task AddFalseCognateAsync(FalseCognateEntry entry, CancellationToken cancellationToken = default)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _inner.AddFalseCognateAsync(entry, cancellationToken).ConfigureAwait(false);
            _snapshot = null;
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    public Task<PendingValidationReport> GetPendingValidationReportAsync(CancellationToken cancellationToken = default)
    {
        return _inner.GetPendingValidationReportAsync(cancellationToken);
    }

    /// <summary>
    /// Drops the current in-memory snapshot so the next query reloads fresh state from the backing repository.
    /// </summary>
    public void InvalidateCache()
    {
        _snapshot = null;
    }

    public void Dispose()
    {
        _reloadGate.Dispose();
    }

    private async Task<PivotSnapshot> EnsureSnapshotAsync(CancellationToken cancellationToken)
    {
        PivotSnapshot? current = Volatile.Read(ref _snapshot);
        if (current is not null)
        {
            return current;
        }

        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            current = _snapshot;
            if (current is not null)
            {
                return current;
            }

            IReadOnlyList<ConceptNode> concepts = await _inner.GetAllConceptsAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<SignVariant> variants = await _inner.GetAllVariantsAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<FingerspellingMap> maps = await _inner.GetAllFingerspellingMapsAsync(cancellationToken).ConfigureAwait(false);

            PivotSnapshot built = PivotSnapshot.Build(concepts, variants, maps);
            Volatile.Write(ref _snapshot, built);
            return built;
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private readonly record struct VariantLookupKey(string ConceptId, string LanguageCode, string RegionCode);

    private readonly record struct GlossLookupKey(string LanguageCode, string RegionCode, string Gloss);

    private readonly record struct FingerspellingLookupKey(string SourceLanguage, string TargetLanguage, string Letter);

    private sealed record PivotSnapshot(
        IReadOnlyList<ConceptNode> Concepts,
        IReadOnlyList<SignVariant> Variants,
        IReadOnlyList<FingerspellingMap> FingerspellingMaps,
        FrozenDictionary<string, ConceptNode> ConceptsById,
        FrozenDictionary<VariantLookupKey, SignVariant> VariantsByConceptLocale,
        FrozenDictionary<GlossLookupKey, SignVariant> VariantsByGlossLocale,
        FrozenDictionary<FingerspellingLookupKey, FingerspellingMap> FingerspellingByKey)
    {
        public static PivotSnapshot Build(
            IReadOnlyList<ConceptNode> concepts,
            IReadOnlyList<SignVariant> variants,
            IReadOnlyList<FingerspellingMap> maps)
        {
            Dictionary<string, ConceptNode> conceptMap = new(StringComparer.OrdinalIgnoreCase);
            foreach (ConceptNode c in concepts)
            {
                conceptMap[c.ConceptId] = c;
            }

            Dictionary<VariantLookupKey, SignVariant> variantByConcept = [];
            Dictionary<GlossLookupKey, SignVariant> variantByGloss = [];

            foreach (SignVariant v in variants)
            {
                string upperLang = v.LanguageCode.ToUpperInvariant();
                string upperRegion = v.RegionCode.ToUpperInvariant();

                variantByConcept[new VariantLookupKey(v.ConceptId.ToUpperInvariant(), upperLang, upperRegion)] = v;
                variantByGloss[new GlossLookupKey(upperLang, upperRegion, v.Gloss.Trim().ToUpperInvariant())] = v;
            }

            Dictionary<FingerspellingLookupKey, FingerspellingMap> fsByKey = [];
            foreach (FingerspellingMap f in maps)
            {
                fsByKey[new FingerspellingLookupKey(
                    f.SourceLanguage.ToUpperInvariant(),
                    f.TargetLanguage.ToUpperInvariant(),
                    f.Letter.ToUpperInvariant())] = f;
            }

            return new PivotSnapshot(
                Concepts: concepts,
                Variants: variants,
                FingerspellingMaps: maps,
                ConceptsById: conceptMap.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
                VariantsByConceptLocale: variantByConcept.ToFrozenDictionary(),
                VariantsByGlossLocale: variantByGloss.ToFrozenDictionary(),
                FingerspellingByKey: fsByKey.ToFrozenDictionary());
        }
    }
}
