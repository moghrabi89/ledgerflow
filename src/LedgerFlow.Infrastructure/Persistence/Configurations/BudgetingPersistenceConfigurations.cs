using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class BudgetVersionRecordConfiguration : IEntityTypeConfiguration<BudgetVersionRecord>
{
    public void Configure(EntityTypeBuilder<BudgetVersionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BudgetVersion", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_BudgetVersion_Kind",
                "[Kind] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_BudgetVersion_Status",
                "[Status] BETWEEN 1 AND 4");
            table.HasCheckConstraint(
                "CK_BudgetVersion_VersionNumber",
                "[VersionNumber] >= 1");
            table.HasCheckConstraint(
                "CK_BudgetVersion_Thresholds",
                "[WarningThresholdPercent] > 0 AND [ExceededThresholdPercent] >= [WarningThresholdPercent]");
            table.HasCheckConstraint(
                "CK_BudgetVersion_TotalPlannedAmount",
                "[TotalPlannedAmount] >= 0");
            table.HasTrigger("TR_BudgetVersion_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.BudgetCode, x.VersionNumber })
            .HasDatabaseName("UX_BudgetVersion_Company_Code_Version")
            .IsUnique();

        builder.Property(x => x.BudgetCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.NameEn)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.WarningThresholdPercent)
            .HasPrecision(5, 2)
            .HasDefaultValue(85.00m);
        builder.Property(x => x.ExceededThresholdPercent)
            .HasPrecision(5, 2)
            .HasDefaultValue(100.00m);
        builder.Property(x => x.TotalPlannedAmount).HasPrecision(19, 4);
        builder.Property(x => x.ContentSha256)
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Notes).HasMaxLength(1000);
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
    }
}

public sealed class BudgetLineRecordConfiguration : IEntityTypeConfiguration<BudgetLineRecord>
{
    public void Configure(EntityTypeBuilder<BudgetLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BudgetLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_BudgetLine_PlannedAmount",
                "[PlannedAmount] >= 0");
            table.HasTrigger("TR_BudgetLine_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.BudgetVersionId, x.AccountId, x.AccountingPeriodId, x.DimensionKey })
            .HasDatabaseName("UX_BudgetLine_Company_Version_Account_Period_DimKey")
            .IsUnique();

        builder.Property(x => x.DimensionKey)
            .IsRequired()
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PlannedAmount).HasPrecision(19, 4);
        builder.Property(x => x.Notes).HasMaxLength(500);

        builder.HasOne<BudgetVersionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BudgetVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProfitCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProfitCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class BudgetRevisionRecordConfiguration : IEntityTypeConfiguration<BudgetRevisionRecord>
{
    public void Configure(EntityTypeBuilder<BudgetRevisionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BudgetRevision", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_BudgetRevision_Kind",
                "[Kind] BETWEEN 1 AND 3");
            table.HasCheckConstraint(
                "CK_BudgetRevision_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_BudgetRevision_RevisionNo",
                "[RevisionNo] >= 1");
            table.HasCheckConstraint(
                "CK_BudgetRevision_TransferZeroNet",
                "([Kind] <> 1 OR [NetDeltaAmount] = 0)");
            table.HasTrigger("TR_BudgetRevision_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.BudgetVersionId, x.RevisionNo })
            .HasDatabaseName("UX_BudgetRevision_Company_Version_RevNo")
            .IsUnique();

        builder.Property(x => x.NetDeltaAmount).HasPrecision(19, 4);
        builder.Property(x => x.Reason)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<BudgetVersionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BudgetVersionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class BudgetRevisionLineRecordConfiguration : IEntityTypeConfiguration<BudgetRevisionLineRecord>
{
    public void Configure(EntityTypeBuilder<BudgetRevisionLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BudgetRevisionLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_BudgetRevisionLine_Amounts",
                "[DeltaAmount] <> 0 AND [NewAmount] >= 0 AND [PreviousAmount] >= 0");
            table.HasTrigger("TR_BudgetRevisionLine_ImmutableApproved");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.BudgetRevisionId, x.AccountId, x.AccountingPeriodId, x.DimensionKey })
            .HasDatabaseName("UX_BudgetRevisionLine_Company_Revision_Account_Period_DimKey")
            .IsUnique();

        builder.Property(x => x.DimensionKey)
            .IsRequired()
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PreviousAmount).HasPrecision(19, 4);
        builder.Property(x => x.DeltaAmount).HasPrecision(19, 4);
        builder.Property(x => x.NewAmount).HasPrecision(19, 4);

        builder.HasOne<BudgetRevisionRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BudgetRevisionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ProfitCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProfitCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
