using Microsoft.EntityFrameworkCore;
using SignBridge.Core.Pivot;

namespace SignBridge.Api.Persistence;

/// <summary>
/// PostgreSQL-backed implementation of <see cref="ISemanticPivotRepository"/> using read-untracked EF Core queries.
/// Should be wrapped in <see cref="CachedSemanticPivotRepository"/> for 30 FPS hot-path lookups (ADR 0003).
/// </summary>
public sealed class PostgresSemanticPivotRepository(
    IDbContextFactory<SignBridgeDbContext> contextFactory) : ISemanticPivotRepository
{
    private readonly IDbContextFactory<SignBridgeDbContext> _contextFactory =
        contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));

    public async Task<ConceptNode?> GetConceptAsync(string conceptId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        string normalizedId = conceptId.Trim().ToUpperInvariant();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.ConceptNodes
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ConceptId == normalizedId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConceptNode>> GetAllConceptsAsync(CancellationToken cancellationToken = default)
    {
        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.ConceptNodes
            .AsNoTracking()
            .OrderBy(static c => c.ConceptId)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SignVariant>> GetAllVariantsAsync(CancellationToken cancellationToken = default)
    {
        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.SignVariants
            .AsNoTracking()
            .OrderBy(static v => v.Id)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<(SignVariant? Variant, bool UsedRegionalFallback)> ResolveVariantAsync(
        string conceptId,
        SignLocale locale,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);

        string normalizedConceptId = conceptId.Trim().ToUpperInvariant();
        string normalizedLanguage = locale.LanguageCode.ToUpperInvariant();
        string normalizedRegion = locale.RegionCode.ToUpperInvariant();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        SignVariant? exact = await db.SignVariants
            .AsNoTracking()
            .FirstOrDefaultAsync(
                v => v.ConceptId == normalizedConceptId
                     && v.LanguageCode == normalizedLanguage
                     && v.RegionCode == normalizedRegion,
                cancellationToken)
            .ConfigureAwait(false);

        if (exact is not null)
        {
            return (exact, false);
        }

        string defaultRegion = SignLocale.DefaultRegionFor(normalizedLanguage);
        if (!string.Equals(normalizedRegion, defaultRegion, StringComparison.Ordinal))
        {
            SignVariant? fallback = await db.SignVariants
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    v => v.ConceptId == normalizedConceptId
                         && v.LanguageCode == normalizedLanguage
                         && v.RegionCode == defaultRegion,
                    cancellationToken)
                .ConfigureAwait(false);

            if (fallback is not null)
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

        string normalizedGloss = gloss.Trim().ToUpperInvariant();
        string normalizedLanguage = locale.LanguageCode.ToUpperInvariant();
        string normalizedRegion = locale.RegionCode.ToUpperInvariant();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        SignVariant? exact = await db.SignVariants
            .AsNoTracking()
            .FirstOrDefaultAsync(
                v => v.LanguageCode == normalizedLanguage
                     && v.RegionCode == normalizedRegion
                     && EF.Functions.ILike(v.Gloss, normalizedGloss),
                cancellationToken)
            .ConfigureAwait(false);

        if (exact is not null)
        {
            return (exact, false);
        }

        string defaultRegion = SignLocale.DefaultRegionFor(normalizedLanguage);
        if (!string.Equals(normalizedRegion, defaultRegion, StringComparison.Ordinal))
        {
            SignVariant? fallback = await db.SignVariants
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    v => v.LanguageCode == normalizedLanguage
                         && v.RegionCode == defaultRegion
                         && EF.Functions.ILike(v.Gloss, normalizedGloss),
                    cancellationToken)
                .ConfigureAwait(false);

            if (fallback is not null)
            {
                return (fallback, true);
            }
        }

        return (null, false);
    }

    public async Task<IReadOnlyList<FingerspellingMap>> GetAllFingerspellingMapsAsync(CancellationToken cancellationToken = default)
    {
        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.FingerspellingMaps
            .AsNoTracking()
            .OrderBy(static f => f.Id)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<FingerspellingMap?> GetFingerspellingMapAsync(
        string sourceLanguage,
        string targetLanguage,
        char letter,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);

        string normalizedSource = sourceLanguage.ToUpperInvariant();
        string normalizedTarget = targetLanguage.ToUpperInvariant();
        string normalizedLetter = char.ToUpperInvariant(letter).ToString();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.FingerspellingMaps
            .AsNoTracking()
            .FirstOrDefaultAsync(
                f => f.SourceLanguage == normalizedSource
                     && f.TargetLanguage == normalizedTarget
                     && f.Letter == normalizedLetter,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<FalseCognateEntry>> GetFalseCognatesAsync(
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);

        string normalizedSource = sourceLanguage.ToUpperInvariant();
        string normalizedTarget = targetLanguage.ToUpperInvariant();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await db.FalseCognates
            .AsNoTracking()
            .Where(f => f.SourceLanguage == normalizedSource && f.TargetLanguage == normalizedTarget)
            .OrderBy(static f => f.Symbol)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task UpsertVariantAsync(SignVariant variant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variant);
        LinguisticValidationStatus.EnsureValid(variant.ValidationStatus, nameof(variant));

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        SignVariant? existing = await db.SignVariants
            .FirstOrDefaultAsync(
                v => v.ConceptId == variant.ConceptId
                     && v.LanguageCode == variant.LanguageCode
                     && v.RegionCode == variant.RegionCode,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            db.SignVariants.Add(variant with { Id = 0 });
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(variant with { Id = existing.Id });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddFalseCognateAsync(FalseCognateEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Validate();

        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        db.FalseCognates.Add(entry with { Id = 0 });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PendingValidationReport> GetPendingValidationReportAsync(CancellationToken cancellationToken = default)
    {
        await using SignBridgeDbContext db = await _contextFactory.CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        ConceptNode[] concepts = await db.ConceptNodes.AsNoTracking().ToArrayAsync(cancellationToken).ConfigureAwait(false);
        SignVariant[] variants = await db.SignVariants.AsNoTracking().ToArrayAsync(cancellationToken).ConfigureAwait(false);
        FingerspellingMap[] maps = await db.FingerspellingMaps.AsNoTracking().ToArrayAsync(cancellationToken).ConfigureAwait(false);
        FalseCognateEntry[] cognates = await db.FalseCognates.AsNoTracking().ToArrayAsync(cancellationToken).ConfigureAwait(false);

        return PendingValidationReport.Create(concepts, variants, maps, cognates);
    }
}
