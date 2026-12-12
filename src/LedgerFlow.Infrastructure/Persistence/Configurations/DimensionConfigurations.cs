using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class CostCenterConfiguration : IEntityTypeConfiguration<CostCenter>
{
    public void Configure(EntityTypeBuilder<CostCenter> builder) =>
        DimensionMasterConfiguration.Configure(builder, "CostCenter");
}

public sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder) =>
        DimensionMasterConfiguration.Configure(builder, "Department");
}

public sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder) =>
        DimensionMasterConfiguration.Configure(builder, "Branch");
}

public sealed class ProjectDimensionConfiguration : IEntityTypeConfiguration<ProjectDimension>
{
    public void Configure(EntityTypeBuilder<ProjectDimension> builder) =>
        DimensionMasterConfiguration.Configure(builder, "Project");
}

public sealed class ProfitCenterConfiguration : IEntityTypeConfiguration<ProfitCenter>
{
    public void Configure(EntityTypeBuilder<ProfitCenter> builder) =>
        DimensionMasterConfiguration.Configure(builder, "ProfitCenter");
}

internal static class DimensionMasterConfiguration
{
    public static void Configure<TEntity>(EntityTypeBuilder<TEntity> builder, string tableName)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(tableName, "acct", table =>
            table.HasCheckConstraint(
                $"CK_{tableName}_EffectiveDates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]"));
        builder.HasKey("Id");
        builder.HasAlternateKey("CompanyId", "Id");
        builder.HasIndex("CompanyId", "Code").IsUnique();

        builder.Property<string>("Code")
            .HasMaxLength(50)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property<string>("NameEn").HasMaxLength(200);
        builder.Property<string?>("NameAr").HasMaxLength(200);
        builder.Property<bool>("IsActive").HasDefaultValue(true);
        builder.Property<DateTime>("CreatedAtUtc")
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property<DateTime?>("UpdatedAtUtc").HasColumnType("datetime2(7)");
        builder.Property<byte[]>("RowVersion").IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey("CompanyId")
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DimensionPolicyConfiguration : IEntityTypeConfiguration<DimensionPolicy>
{
    public void Configure(EntityTypeBuilder<DimensionPolicy> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("DimensionPolicy", "acct", table =>
        {
            table.HasCheckConstraint("CK_DimensionPolicy_TargetType", "[TargetType] IN (1,2)");
            table.HasCheckConstraint("CK_DimensionPolicy_DimensionType", "[DimensionType] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_DimensionPolicy_Requirement", "[Requirement] IN (1,2)");
            table.HasCheckConstraint("CK_DimensionPolicy_DocumentType", "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 6");
            table.HasCheckConstraint(
                "CK_DimensionPolicy_Target",
                "([TargetType] = 1 AND [AccountId] IS NOT NULL AND [DocumentType] IS NULL) OR ([TargetType] = 2 AND [AccountId] IS NULL AND [DocumentType] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_DimensionPolicy_EffectiveDates",
                "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.AccountId, x.DimensionType, x.EffectiveFrom })
            .IsUnique()
            .HasFilter("[TargetType] = 1 AND [AccountId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.DocumentType, x.DimensionType, x.EffectiveFrom })
            .IsUnique()
            .HasFilter("[TargetType] = 2 AND [DocumentType] IS NOT NULL");

        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc)
            .HasColumnType("datetime2(7)")
            .HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
