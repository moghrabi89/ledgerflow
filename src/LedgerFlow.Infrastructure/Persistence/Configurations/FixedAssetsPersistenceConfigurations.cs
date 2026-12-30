using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class FixedAssetCategoryRecordConfiguration : IEntityTypeConfiguration<FixedAssetCategoryRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetCategoryRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetCategory", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetCategory_DefaultUsefulLife",
                "[DefaultUsefulLifeMonths] > 0");
            table.HasCheckConstraint(
                "CK_FixedAssetCategory_DefaultMethod",
                "[DefaultDepreciationMethod] IN (1, 2)");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.DefaultDecliningBalanceRatePercent).HasPrecision(9, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AssetCostAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccumulatedDepreciationAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepreciationExpenseAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DisposalGainAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DisposalLossAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ImpairmentLossAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccumulatedImpairmentAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevaluationSurplusAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevaluationGainLossAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetRecordConfiguration : IEntityTypeConfiguration<FixedAssetRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAsset", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAsset_Dates",
                "[InServiceDate] >= [AcquisitionDate]");
            table.HasCheckConstraint(
                "CK_FixedAsset_SalvageBounds",
                "[SalvageValueBase] >= 0 AND [SalvageValueBase] <= [AcquisitionCostBase]");
            table.HasCheckConstraint(
                "CK_FixedAsset_NbvFloor",
                "[Status] IN (3, 4) OR [NetBookValueBase] >= [SalvageValueBase]");
            table.HasCheckConstraint(
                "CK_FixedAsset_UsefulLife",
                "[UsefulLifeMonths] > 0");
            table.HasCheckConstraint(
                "CK_FixedAsset_Status",
                "[Status] IN (0, 1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_FixedAsset_DepreciationMethod",
                "[DepreciationMethod] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_FixedAsset_AdvancedIfrsBalances",
                "[CumulativeRevaluationSurplus] >= 0 AND [PriorRevaluationLossInPnl] >= 0 AND [CumulativeImpairment] >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.AssetCode }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CategoryId, x.Status });

        builder.Property(x => x.AssetCode)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.SerialNumber)
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Location).HasMaxLength(200);
        builder.Property(x => x.Custodian).HasMaxLength(200);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ExchangeRate).HasPrecision(19, 12);
        builder.Property(x => x.AcquisitionCostTransaction).HasPrecision(19, 4);
        builder.Property(x => x.AcquisitionCostBase).HasPrecision(19, 4);
        builder.Property(x => x.SalvageValueBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueBase).HasPrecision(19, 4);
        builder.Property(x => x.CumulativeRevaluationSurplus).HasPrecision(18, 4).HasDefaultValue(0m);
        builder.Property(x => x.PriorRevaluationLossInPnl).HasPrecision(18, 4).HasDefaultValue(0m);
        builder.Property(x => x.CumulativeImpairment).HasPrecision(18, 4).HasDefaultValue(0m);
        builder.Property(x => x.DecliningBalanceRatePercent).HasPrecision(9, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetCategoryRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CategoryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ParentAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierDocumentLineRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SupplierDocumentLineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AcquisitionJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.LastDepreciationPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetDepreciationRunRecordConfiguration : IEntityTypeConfiguration<FixedAssetDepreciationRunRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetDepreciationRunRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetDepreciationRun", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetDepreciationRun_Status",
                "[Status] IN (0, 1, 2)");
            table.HasCheckConstraint(
                "CK_FixedAssetDepreciationRun_Totals",
                "[AssetCount] >= 0 AND [TotalDepreciationBase] >= 0");
            table.HasTrigger("TR_FixedAssetDepreciationRun_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RunNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.AccountingPeriodId })
            .IsUnique()
            .HasFilter("[Status] = 1");

        builder.Property(x => x.RunNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TotalDepreciationBase).HasPrecision(19, 4);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountingPeriod>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.AccountingPeriodId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetDepreciationLineRecordConfiguration : IEntityTypeConfiguration<FixedAssetDepreciationLineRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetDepreciationLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetDepreciationLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetDepreciationLine_Amounts",
                "[DepreciationAmountBase] > 0 AND [AccumulatedDepreciationAfterBase] >= [AccumulatedDepreciationBeforeBase]");
            table.HasTrigger("TR_FixedAssetDepreciationLine_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.DepreciationRunId, x.FixedAssetId }).IsUnique();

        builder.Property(x => x.DepreciationAmountBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationBeforeBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationAfterBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueBeforeBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueAfterBase).HasPrecision(19, 4);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetDepreciationRunRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DepreciationRunId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetTransferRecordConfiguration : IEntityTypeConfiguration<FixedAssetTransferRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetTransferRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetTransfer", "acct", table =>
        {
            table.HasTrigger("TR_FixedAssetTransfer_AppendOnly");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.FixedAssetId, x.TransferDate });

        builder.Property(x => x.FromLocation).HasMaxLength(200);
        builder.Property(x => x.ToLocation).HasMaxLength(200);
        builder.Property(x => x.FromCustodian).HasMaxLength(200);
        builder.Property(x => x.ToCustodian).HasMaxLength(200);
        builder.Property(x => x.Reason).HasMaxLength(500);

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FromBranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ToBranchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FromDepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ToDepartmentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FromCostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ToCostCenterId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FromProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProjectDimension>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ToProjectId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetDisposalRecordConfiguration : IEntityTypeConfiguration<FixedAssetDisposalRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetDisposalRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetDisposal", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetDisposal_Kind",
                "[DisposalKind] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_FixedAssetDisposal_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_FixedAssetDisposal_Amounts",
                "[AcquisitionCostBase] > 0 AND [AccumulatedDepreciationBase] >= 0 AND [ProceedsBase] >= 0");
            table.HasTrigger("TR_FixedAssetDisposal_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.DisposalNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FixedAssetId, x.DisposalDate });

        builder.Property(x => x.DisposalNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.AcquisitionCostBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueBase).HasPrecision(19, 4);
        builder.Property(x => x.ProceedsBase).HasPrecision(19, 4);
        builder.Property(x => x.GainOrLossBase).HasPrecision(19, 4);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ProceedsAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FixedAssetImpairmentRecordConfiguration : IEntityTypeConfiguration<FixedAssetImpairmentRecord>
{
    public void Configure(EntityTypeBuilder<FixedAssetImpairmentRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetImpairment", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetImpairment_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_FixedAssetImpairment_Amount",
                "[ImpairmentAmountBase] > 0");
            table.HasTrigger("TR_FixedAssetImpairment_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ImpairmentNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FixedAssetId, x.ImpairmentDate });

        builder.Property(x => x.ImpairmentNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ImpairmentAmountBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationBeforeBase).HasPrecision(19, 4);
        builder.Property(x => x.AccumulatedDepreciationAfterBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueBeforeBase).HasPrecision(19, 4);
        builder.Property(x => x.NetBookValueAfterBase).HasPrecision(19, 4);
        builder.Property(x => x.ReversalReason).HasMaxLength(500);
        builder.Property(x => x.Reason).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
