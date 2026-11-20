using Microsoft.EntityFrameworkCore;
using SignBridge.Core.Pivot;

namespace SignBridge.Api.Persistence;

/// <summary>
/// PostgreSQL EF Core database context holding semantic pivot concepts, regional variants,
/// manual alphabet maps and cited false cognates (ADR 0003).
/// </summary>
public sealed class SignBridgeDbContext(DbContextOptions<SignBridgeDbContext> options) : DbContext(options)
{
    public DbSet<ConceptNode> ConceptNodes => Set<ConceptNode>();

    public DbSet<SignVariant> SignVariants => Set<SignVariant>();

    public DbSet<FingerspellingMap> FingerspellingMaps => Set<FingerspellingMap>();

    public DbSet<FalseCognateEntry> FalseCognates => Set<FalseCognateEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<ConceptNode>(static entity =>
        {
            entity.ToTable("concept_nodes");
            entity.HasKey(static e => e.ConceptId);

            entity.Property(static e => e.ConceptId)
                .HasColumnName("concept_id")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.SemanticLabelPtBr)
                .HasColumnName("semantic_label_pt_br")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.SemanticLabelEnUs)
                .HasColumnName("semantic_label_en_us")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.Category)
                .HasColumnName("category")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.IsDirectionalVerb)
                .HasColumnName("is_directional_verb")
                .HasColumnType("boolean")
                .IsRequired();

            entity.Property(static e => e.CreatedAtUtc)
                .HasColumnName("created_at_utc")
                .HasColumnType("timestamptz")
                .IsRequired();

            entity.HasData(MvpSemanticSeedCatalog.Concepts);
        });

        modelBuilder.Entity<SignVariant>(static entity =>
        {
            entity.ToTable("sign_variants", static table =>
                table.HasCheckConstraint(
                    "ck_sign_variants_validation_status",
                    $"validation_status IN ('{LinguisticValidationStatus.PendingValidation}', '{LinguisticValidationStatus.Validated}')"));

            entity.HasKey(static e => e.Id);

            entity.Property(static e => e.Id)
                .HasColumnName("id")
                .HasColumnType("bigint")
                .UseIdentityAlwaysColumn();

            entity.Property(static e => e.ConceptId)
                .HasColumnName("concept_id")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.LanguageCode)
                .HasColumnName("language_code")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.RegionCode)
                .HasColumnName("region_code")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.Gloss)
                .HasColumnName("gloss")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.AnimationClipUrl)
                .HasColumnName("animation_clip_url")
                .HasColumnType("text");

            entity.Property(static e => e.SourceReference)
                .HasColumnName("source_reference")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.ValidationStatus)
                .HasColumnName("validation_status")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.UpdatedAtUtc)
                .HasColumnName("updated_at_utc")
                .HasColumnType("timestamptz")
                .IsRequired();

            entity.HasOne<ConceptNode>()
                .WithMany()
                .HasForeignKey(static e => e.ConceptId)
                .OnDelete(DeleteBehavior.Cascade);

            // Explicit B-tree index on FK column (not automatic in PostgreSQL)
            entity.HasIndex(static e => e.ConceptId)
                .HasDatabaseName("ix_sign_variants_concept_id");

            entity.HasIndex(static e => new { e.ConceptId, e.LanguageCode, e.RegionCode })
                .IsUnique()
                .HasDatabaseName("ux_sign_variants_concept_locale");

            entity.HasIndex(static e => new { e.LanguageCode, e.RegionCode, e.Gloss })
                .HasDatabaseName("ix_sign_variants_locale_gloss");

            entity.HasData(MvpSemanticSeedCatalog.SignVariants);
        });

        modelBuilder.Entity<FingerspellingMap>(static entity =>
        {
            entity.ToTable("fingerspelling_maps", static table =>
                table.HasCheckConstraint(
                    "ck_fingerspelling_maps_validation_status",
                    $"validation_status IN ('{LinguisticValidationStatus.PendingValidation}', '{LinguisticValidationStatus.Validated}')"));

            entity.HasKey(static e => e.Id);

            entity.Property(static e => e.Id)
                .HasColumnName("id")
                .HasColumnType("bigint")
                .UseIdentityAlwaysColumn();

            entity.Property(static e => e.SourceLanguage)
                .HasColumnName("source_language")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.TargetLanguage)
                .HasColumnName("target_language")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.Letter)
                .HasColumnName("letter")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.TargetPoseKey)
                .HasColumnName("target_pose_key")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.AnimationClipUrl)
                .HasColumnName("animation_clip_url")
                .HasColumnType("text");

            entity.Property(static e => e.SourceReference)
                .HasColumnName("source_reference")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.ValidationStatus)
                .HasColumnName("validation_status")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.UpdatedAtUtc)
                .HasColumnName("updated_at_utc")
                .HasColumnType("timestamptz")
                .IsRequired();

            entity.HasIndex(static e => new { e.SourceLanguage, e.TargetLanguage, e.Letter })
                .IsUnique()
                .HasDatabaseName("ux_fingerspelling_maps_direction_letter");

            entity.HasData(MvpSemanticSeedCatalog.FingerspellingMaps);
        });

        modelBuilder.Entity<FalseCognateEntry>(static entity =>
        {
            entity.ToTable("false_cognates", static table =>
                table.HasCheckConstraint(
                    "ck_false_cognates_validation_status",
                    $"validation_status IN ('{LinguisticValidationStatus.PendingValidation}', '{LinguisticValidationStatus.Validated}')"));

            entity.HasKey(static e => e.Id);

            entity.Property(static e => e.Id)
                .HasColumnName("id")
                .HasColumnType("bigint")
                .UseIdentityAlwaysColumn();

            entity.Property(static e => e.SourceLanguage)
                .HasColumnName("source_language")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.TargetLanguage)
                .HasColumnName("target_language")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.Symbol)
                .HasColumnName("symbol")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.Category)
                .HasColumnName("category")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.WarningNote)
                .HasColumnName("warning_note")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.SourceReference)
                .HasColumnName("source_reference")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.ValidationStatus)
                .HasColumnName("validation_status")
                .HasColumnType("text")
                .IsRequired();

            entity.Property(static e => e.VerifiedByDeafReviewer)
                .HasColumnName("verified_by_deaf_reviewer")
                .HasColumnType("boolean")
                .IsRequired();

            entity.Property(static e => e.UpdatedAtUtc)
                .HasColumnName("updated_at_utc")
                .HasColumnType("timestamptz")
                .IsRequired();

            entity.HasIndex(static e => new { e.SourceLanguage, e.TargetLanguage, e.Symbol })
                .IsUnique()
                .HasDatabaseName("ux_false_cognates_direction_symbol");
        });
    }
}
