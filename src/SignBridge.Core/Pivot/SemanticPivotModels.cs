using System.Globalization;
using System.Text;

namespace SignBridge.Core.Pivot;

/// <summary>
/// Universal semantic pivot concept linking equivalent signs across languages and regional dialects.
/// </summary>
public sealed record ConceptNode
{
    public required string ConceptId { get; init; }

    public required string SemanticLabelPtBr { get; init; }

    public required string SemanticLabelEnUs { get; init; }

    public required string Category { get; init; }

    public bool IsDirectionalVerb { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// Language-specific and region-specific lexical realization of a <see cref="ConceptNode"/>.
/// </summary>
public sealed record SignVariant
{
    public long Id { get; init; }

    public required string ConceptId { get; init; }

    public required string LanguageCode { get; init; }

    public required string RegionCode { get; init; }

    public required string Gloss { get; init; }

    public string? AnimationClipUrl { get; init; }

    public required string SourceReference { get; init; }

    public string ValidationStatus { get; init; } = LinguisticValidationStatus.PendingValidation;

    public DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>
/// Manual alphabet mapping between a source sign language letter and a target sign language avatar pose/clip.
/// </summary>
public sealed record FingerspellingMap
{
    public long Id { get; init; }

    public required string SourceLanguage { get; init; }

    public required string TargetLanguage { get; init; }

    public required string Letter { get; init; }

    public required string TargetPoseKey { get; init; }

    public string? AnimationClipUrl { get; init; }

    public required string SourceReference { get; init; }

    public string ValidationStatus { get; init; } = LinguisticValidationStatus.PendingValidation;

    public DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>
/// Linguistically documented false cognate warning between sign languages; rejects entries without citation (Rule #4).
/// </summary>
public sealed record FalseCognateEntry
{
    public long Id { get; init; }

    public required string SourceLanguage { get; init; }

    public required string TargetLanguage { get; init; }

    public required string Symbol { get; init; }

    public required string Category { get; init; }

    public required string WarningNote { get; init; }

    public required string SourceReference { get; init; }

    public string ValidationStatus { get; init; } = LinguisticValidationStatus.PendingValidation;

    public bool VerifiedByDeafReviewer { get; init; }

    public DateTimeOffset UpdatedAtUtc { get; init; }

    /// <summary>
    /// Enforces that no false cognate entry can be persisted without an explicit linguistic source citation.
    /// </summary>
    public FalseCognateEntry Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(Symbol);
        ArgumentException.ThrowIfNullOrWhiteSpace(Category);
        ArgumentException.ThrowIfNullOrWhiteSpace(WarningNote);
        ArgumentException.ThrowIfNullOrWhiteSpace(SourceReference);
        LinguisticValidationStatus.EnsureValid(ValidationStatus, nameof(ValidationStatus));
        return this;
    }
}

/// <summary>
/// Individual linguistic record still awaiting human deaf review or dictionary citation.
/// </summary>
public sealed record PendingValidationItem(
    string EntityType,
    string Key,
    string Locale,
    string GlossOrSymbol,
    string SourceReference,
    string ValidationStatus);

/// <summary>
/// Aggregated audit summary of items marked <see cref="LinguisticValidationStatus.PendingValidation"/>.
/// </summary>
public sealed record PendingValidationReport(
    int TotalConcepts,
    int TotalSignVariants,
    int PendingSignVariants,
    int TotalFingerspellingEntries,
    int PendingFingerspellingEntries,
    int TotalFalseCognates,
    int PendingFalseCognates,
    IReadOnlyList<PendingValidationItem> Items)
{
    /// <summary>
    /// Builds a sorted <see cref="PendingValidationReport"/> from repository entity snapshots.
    /// </summary>
    public static PendingValidationReport Create(
        IReadOnlyList<ConceptNode> concepts,
        IReadOnlyList<SignVariant> variants,
        IReadOnlyList<FingerspellingMap> fingerspellingMaps,
        IReadOnlyList<FalseCognateEntry> falseCognates)
    {
        ArgumentNullException.ThrowIfNull(concepts);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(fingerspellingMaps);
        ArgumentNullException.ThrowIfNull(falseCognates);

        List<PendingValidationItem> pendingItems = [];

        int pendingVariants = 0;
        foreach (SignVariant variant in variants)
        {
            if (string.Equals(variant.ValidationStatus, LinguisticValidationStatus.PendingValidation, StringComparison.Ordinal))
            {
                pendingVariants++;
                pendingItems.Add(new PendingValidationItem(
                    EntityType: "SignVariant",
                    Key: variant.ConceptId,
                    Locale: $"{variant.LanguageCode}-{variant.RegionCode}",
                    GlossOrSymbol: variant.Gloss,
                    SourceReference: variant.SourceReference,
                    ValidationStatus: variant.ValidationStatus));
            }
        }

        int pendingLetters = 0;
        foreach (FingerspellingMap map in fingerspellingMaps)
        {
            if (string.Equals(map.ValidationStatus, LinguisticValidationStatus.PendingValidation, StringComparison.Ordinal))
            {
                pendingLetters++;
                pendingItems.Add(new PendingValidationItem(
                    EntityType: "FingerspellingMap",
                    Key: map.TargetPoseKey,
                    Locale: $"{map.SourceLanguage}->{map.TargetLanguage}",
                    GlossOrSymbol: map.Letter,
                    SourceReference: map.SourceReference,
                    ValidationStatus: map.ValidationStatus));
            }
        }

        int pendingCognates = 0;
        foreach (FalseCognateEntry cognate in falseCognates)
        {
            if (string.Equals(cognate.ValidationStatus, LinguisticValidationStatus.PendingValidation, StringComparison.Ordinal))
            {
                pendingCognates++;
                pendingItems.Add(new PendingValidationItem(
                    EntityType: "FalseCognateEntry",
                    Key: cognate.Category,
                    Locale: $"{cognate.SourceLanguage}->{cognate.TargetLanguage}",
                    GlossOrSymbol: cognate.Symbol,
                    SourceReference: cognate.SourceReference,
                    ValidationStatus: cognate.ValidationStatus));
            }
        }

        PendingValidationItem[] ordered = pendingItems
            .OrderBy(static i => i.EntityType, StringComparer.Ordinal)
            .ThenBy(static i => i.Locale, StringComparer.Ordinal)
            .ThenBy(static i => i.Key, StringComparer.Ordinal)
            .ThenBy(static i => i.GlossOrSymbol, StringComparer.Ordinal)
            .ToArray();

        return new PendingValidationReport(
            TotalConcepts: concepts.Count,
            TotalSignVariants: variants.Count,
            PendingSignVariants: pendingVariants,
            TotalFingerspellingEntries: fingerspellingMaps.Count,
            PendingFingerspellingEntries: pendingLetters,
            TotalFalseCognates: falseCognates.Count,
            PendingFalseCognates: pendingCognates,
            Items: ordered);
    }

    /// <summary>
    /// Renders a deterministic Markdown report suitable for deaf reviewer validation sessions.
    /// </summary>
    public string ToMarkdown()
    {
        StringBuilder sb = new();
        sb.AppendLine("# Relatório de Itens `PENDENTE_VALIDACAO` — Pivô Semântico");
        sb.AppendLine();
        sb.AppendLine("Conforme o Princípio #4 e ADR 0008, nenhuma glosa regional, alfabeto manual ou tabela de falsos cognatos entra como validada sem fonte linguística citável e revisão de pessoa surda.");
        sb.AppendLine();
        sb.AppendLine("## Resumo Quantitativo");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Conceitos universais (`ConceptNode`):** `{TotalConcepts}`");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Variantes lexicais (`SignVariant`):** `{PendingSignVariants}/{TotalSignVariants}` com status `PENDENTE_VALIDACAO`");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Mapeamentos de datilologia (`FingerspellingMap`):** `{PendingFingerspellingEntries}/{TotalFingerspellingEntries}` com status `PENDENTE_VALIDACAO`");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Falsos cognatos (`FalseCognateEntry`):** `{TotalFalseCognates}` registros (`{PendingFalseCognates}` pendentes; tabela intencionalmente vazia até validação bibliográfica e revisão surda)");
        sb.AppendLine();
        sb.AppendLine("## Detalhamento para Revisão Humana");
        sb.AppendLine();
        sb.AppendLine("| Entidade | Chave / Conceito | Língua / Região | Glosa / Letra | Fonte / Situação | Status |");
        sb.AppendLine("|---|---|---|---|---|---|");

        foreach (PendingValidationItem item in Items)
        {
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"| `{item.EntityType}` | `{item.Key}` | `{item.Locale}` | `{item.GlossOrSymbol}` | {item.SourceReference} | `{item.ValidationStatus}` |");
        }

        return sb.ToString();
    }
}
