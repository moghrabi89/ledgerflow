using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class FinancialStatementPackageRecordConfiguration : IEntityTypeConfiguration<FinancialStatementPackageRecord>
{
    public void Configure(EntityTypeBuilder<FinancialStatementPackageRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FinancialStatementPackage", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_VersionNumber",
                "[VersionNumber] >= 1");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_DateRange",
                "[ToDate] >= [FromDate]");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_ComparativeDateRange",
                "([ComparativeToDate] IS NULL OR [ComparativeFromDate] IS NULL OR [ComparativeToDate] >= [ComparativeFromDate])");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_Status",
                "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_EntityProfile",
                "[EntityProfile] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackage_DimensionKind",
                "[DimensionKind] BETWEEN 0 AND 5");
            table.HasTrigger("TR_FinancialStatementPackage_ImmutablePublished");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PackageCode, x.VersionNumber })
            .HasDatabaseName("UX_FinancialStatementPackage_Company_Code_Version")
            .IsUnique();

        builder.Property(x => x.PackageCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.MappingCompletenessSha256)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TotalAssets).HasPrecision(19, 4);
        builder.Property(x => x.TotalLiabilities).HasPrecision(19, 4);
        builder.Property(x => x.TotalEquity).HasPrecision(19, 4);
        builder.Property(x => x.NetIncome).HasPrecision(19, 4);
        builder.Property(x => x.ClosingCash).HasPrecision(19, 4);
        builder.Property(x => x.ContentSha256)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PayloadJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");
        builder.Property(x => x.LegalClaimDisclaimer)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ComparativeFiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ReportMappingVersionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReportMappingVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FinancialStatementPackageLineRecordConfiguration : IEntityTypeConfiguration<FinancialStatementPackageLineRecord>
{
    public void Configure(EntityTypeBuilder<FinancialStatementPackageLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FinancialStatementPackageLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FinancialStatementPackageLine_StatementKind",
                "[StatementKind] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_FinancialStatementPackageLine_DisplayOrder",
                "[DisplayOrder] >= 1");
            table.HasTrigger("TR_FinancialStatementPackageLine_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.FinancialStatementPackageId, x.StatementKind, x.LineCode })
            .HasDatabaseName("UX_FinancialStatementPackageLine_Company_Package_Stmt_Line")
            .IsUnique();

        builder.Property(x => x.SectionCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.LineCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.LinkedPolicyCode)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrentAmount).HasPrecision(19, 4);
        builder.Property(x => x.ComparativeAmount).HasPrecision(19, 4);
        builder.Property(x => x.VarianceAmount).HasPrecision(19, 4);
        builder.Property(x => x.VariancePercent).HasPrecision(19, 4);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialStatementPackageRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FinancialStatementPackageId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
