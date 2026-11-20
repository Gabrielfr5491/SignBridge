using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using SignBridge.Api.Persistence;
using SignBridge.Core.Pivot;

namespace SignBridge.Tests.Persistence;

public sealed class SignBridgeDbContextModelTests
{
    private static readonly string[] ExpectedVariantFkColumns = ["concept_id"];
    private static readonly string[] ExpectedVariantUniqueColumns = ["concept_id", "language_code", "region_code"];
    private static readonly string[] ExpectedFingerspellingUniqueColumns = ["source_language", "target_language", "letter"];
    private static readonly string[] ExpectedCognateUniqueColumns = ["source_language", "target_language", "symbol"];

    [Fact]
    public void DbContextModel_FollowsPostgresBestPracticesAndContainsExpectedSeedData()
    {
        DbContextOptions<SignBridgeDbContext> options = new DbContextOptionsBuilder<SignBridgeDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=signbridge_model_inspection")
            .Options;

        using var dbContext = new SignBridgeDbContext(options);
        IModel model = dbContext.GetService<IDesignTimeModel>().Model;

        IEntityType conceptEntity = model.FindEntityType(typeof(ConceptNode))!;
        IEntityType variantEntity = model.FindEntityType(typeof(SignVariant))!;
        IEntityType fingerspellingEntity = model.FindEntityType(typeof(FingerspellingMap))!;
        IEntityType cognateEntity = model.FindEntityType(typeof(FalseCognateEntry))!;

        conceptEntity.GetTableName().Should().Be("concept_nodes");
        variantEntity.GetTableName().Should().Be("sign_variants");
        fingerspellingEntity.GetTableName().Should().Be("fingerspelling_maps");
        cognateEntity.GetTableName().Should().Be("false_cognates");

        // Identity Always bigint primary keys on surrogate PK tables
        variantEntity.FindProperty(nameof(SignVariant.Id))!
            .GetValueGenerationStrategy()
            .Should().Be(NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);
        fingerspellingEntity.FindProperty(nameof(FingerspellingMap.Id))!
            .GetValueGenerationStrategy()
            .Should().Be(NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);
        cognateEntity.FindProperty(nameof(FalseCognateEntry.Id))!
            .GetValueGenerationStrategy()
            .Should().Be(NpgsqlValueGenerationStrategy.IdentityAlwaysColumn);

        // Explicit FK index on sign_variants(concept_id) per postgres best practices
        variantEntity.GetIndexes().Should().Contain(static idx =>
            idx.Properties.Select(static p => p.GetColumnName()).SequenceEqual(ExpectedVariantFkColumns));

        // Composite unique indexes
        variantEntity.GetIndexes().Should().Contain(static idx =>
            idx.IsUnique
            && idx.Properties.Select(static p => p.GetColumnName())
                .SequenceEqual(ExpectedVariantUniqueColumns));

        fingerspellingEntity.GetIndexes().Should().Contain(static idx =>
            idx.IsUnique
            && idx.Properties.Select(static p => p.GetColumnName())
                .SequenceEqual(ExpectedFingerspellingUniqueColumns));

        cognateEntity.GetIndexes().Should().Contain(static idx =>
            idx.IsUnique
            && idx.Properties.Select(static p => p.GetColumnName())
                .SequenceEqual(ExpectedCognateUniqueColumns));

        // Check constraints for validation_status
        variantEntity.GetCheckConstraints().Should().Contain(static c =>
            c.Sql.Contains("validation_status", StringComparison.Ordinal)
            && c.Sql.Contains(LinguisticValidationStatus.PendingValidation, StringComparison.Ordinal));
        fingerspellingEntity.GetCheckConstraints().Should().Contain(static c =>
            c.Sql.Contains("validation_status", StringComparison.Ordinal));
        cognateEntity.GetCheckConstraints().Should().Contain(static c =>
            c.Sql.Contains("validation_status", StringComparison.Ordinal));

        // Exact seed counts (40 concepts, 86 variants, 52 fingerspelling entries, 0 false cognates)
        conceptEntity.GetSeedData().Should().HaveCount(40);
        variantEntity.GetSeedData().Should().HaveCount(86);
        fingerspellingEntity.GetSeedData().Should().HaveCount(52);
        cognateEntity.GetSeedData().Should().BeEmpty();
    }

    [Fact]
    public void DesignTimeFactory_CreatesPostgresConfiguredDbContext()
    {
        var factory = new DesignTimeSignBridgeDbContextFactory();
        using SignBridgeDbContext dbContext = factory.CreateDbContext([]);

        dbContext.Database.ProviderName.Should().Be("Npgsql.EntityFrameworkCore.PostgreSQL");
    }
}
