namespace SignBridge.Core.Pivot;

/// <summary>
/// Persistence abstraction for semantic pivot lookups, regional variants, fingerspelling maps and false cognates.
/// </summary>
public interface ISemanticPivotRepository
{
    Task<ConceptNode?> GetConceptAsync(string conceptId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConceptNode>> GetAllConceptsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SignVariant>> GetAllVariantsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a sign variant for <paramref name="conceptId"/> and <paramref name="locale"/>,
    /// falling back to the language's default region (e.g., <c>LIBRAS-BA</c> → <c>LIBRAS-BR</c>) when needed.
    /// </summary>
    Task<(SignVariant? Variant, bool UsedRegionalFallback)> ResolveVariantAsync(
        string conceptId,
        SignLocale locale,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a lexical variant matching <paramref name="gloss"/> within <paramref name="locale"/>,
    /// falling back to the default region when not registered in the requested regional dialect.
    /// </summary>
    Task<(SignVariant? Variant, bool UsedRegionalFallback)> FindVariantByGlossAsync(
        SignLocale locale,
        string gloss,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FingerspellingMap>> GetAllFingerspellingMapsAsync(CancellationToken cancellationToken = default);

    Task<FingerspellingMap?> GetFingerspellingMapAsync(
        string sourceLanguage,
        string targetLanguage,
        char letter,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FalseCognateEntry>> GetFalseCognatesAsync(
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default);

    Task UpsertVariantAsync(SignVariant variant, CancellationToken cancellationToken = default);

    Task AddFalseCognateAsync(FalseCognateEntry entry, CancellationToken cancellationToken = default);

    Task<PendingValidationReport> GetPendingValidationReportAsync(CancellationToken cancellationToken = default);
}
