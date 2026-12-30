using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class AnalyticsKpiTargetConfiguration : IEntityTypeConfiguration<AnalyticsKpiTarget>
{
    public void Configure(EntityTypeBuilder<AnalyticsKpiTarget> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AnalyticsKpiTarget", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_AnalyticsKpiTarget_Direction",
                "[Direction] IN (1,2)");
            table.HasCheckConstraint(
                "CK_AnalyticsKpiTarget_Status",
                "[Status] IN (1,2)");
            table.HasTrigger("TR_AnalyticsKpiTarget_ImmutableArchived");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.KpiCode })
            .HasDatabaseName("UX_AnalyticsKpiTarget_Company_FY_Kpi_Active")
            .IsUnique()
            .HasFilter("[Status] = 1");

        builder.Property(x => x.KpiCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TargetValue).HasPrecision(19, 3);
        builder.Property(x => x.WarningThreshold).HasPrecision(19, 3);
        builder.Property(x => x.CriticalThreshold).HasPrecision(19, 3);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AnalyticsSavedReportConfiguration : IEntityTypeConfiguration<AnalyticsSavedReport>
{
    public void Configure(EntityTypeBuilder<AnalyticsSavedReport> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AnalyticsSavedReport", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_AnalyticsSavedReport_Kind",
                "[Kind] IN (1,2,3,4)");
            table.HasCheckConstraint(
                "CK_AnalyticsSavedReport_Status",
                "[Status] IN (1,2)");
            table.HasTrigger("TR_AnalyticsSavedReport_ImmutableLocked");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ReportCode })
            .HasDatabaseName("UX_AnalyticsSavedReport_Company_ReportCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Kind, x.Status });

        builder.Property(x => x.ReportCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.DefinitionJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.UpdatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AnalyticsManagementPackConfiguration : IEntityTypeConfiguration<AnalyticsManagementPack>
{
    public void Configure(EntityTypeBuilder<AnalyticsManagementPack> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AnalyticsManagementPack", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_AnalyticsManagementPack_Counts",
                "[KpiCount] >= 0 AND [WarningCount] >= 0 AND [CriticalCount] >= 0");
            table.HasTrigger("TR_AnalyticsManagementPack_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PackCode })
            .HasDatabaseName("UX_AnalyticsManagementPack_Company_PackCode")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_AnalyticsManagementPack_Company_CommandId")
            .IsUnique();

        builder.Property(x => x.PackCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TitleEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.TitleAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.ManifestJson)
            .IsRequired()
            .HasColumnType("nvarchar(max)");
        builder.Property(x => x.ManifestSha256)
            .IsRequired()
            .HasColumnType("varbinary(32)")
            .HasMaxLength(32);
        builder.Property(x => x.Notes).HasMaxLength(1000);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FiscalYear>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FiscalYearId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.GeneratedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
