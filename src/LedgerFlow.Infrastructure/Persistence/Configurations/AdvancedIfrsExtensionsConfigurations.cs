using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class InventoryNrvAdjustmentConfiguration : IEntityTypeConfiguration<InventoryNrvAdjustment>
{
    public void Configure(EntityTypeBuilder<InventoryNrvAdjustment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InventoryNrvAdjustment", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_InventoryNrvAdjustment_Kind",
                "[Kind] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_InventoryNrvAdjustment_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_InventoryNrvAdjustment_Amounts",
                "[QuantityOnHand] > 0 AND [HistoricalUnitCost] >= 0 AND [NetRealizableValuePerUnit] >= 0 AND [AdjustmentAmount] > 0 AND [CumulativeWriteDownAfter] >= 0");
            table.HasCheckConstraint(
                "CK_InventoryNrvAdjustment_Lifecycle",
                "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_InventoryNrvAdjustment_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.AdjustmentNo })
            .HasDatabaseName("UX_InventoryNrvAdjustment_Company_AdjustmentNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_InventoryNrvAdjustment_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.InventoryItemId, x.WarehouseId, x.AdjustmentDate });

        builder.Property(x => x.AdjustmentNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.QuantityOnHand).HasPrecision(18, 4);
        builder.Property(x => x.HistoricalUnitCost).HasPrecision(18, 6);
        builder.Property(x => x.NetRealizableValuePerUnit).HasPrecision(18, 6);
        builder.Property(x => x.AdjustmentAmount).HasPrecision(18, 4);
        builder.Property(x => x.CumulativeWriteDownAfter).HasPrecision(18, 4);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.InventoryItemId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<WarehouseRecord>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ContraInventoryAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExpenseOrRecoveryAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class FixedAssetRevaluationConfiguration : IEntityTypeConfiguration<FixedAssetRevaluation>
{
    public void Configure(EntityTypeBuilder<FixedAssetRevaluation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("FixedAssetRevaluation", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_FixedAssetRevaluation_Status",
                "[Status] IN (1, 2)");
            table.HasCheckConstraint(
                "CK_FixedAssetRevaluation_Amounts",
                "[PreviousCarryingAmount] >= 0 AND [FairValue] >= 0 AND [NewRevaluationSurplus] >= 0");
            table.HasCheckConstraint(
                "CK_FixedAssetRevaluation_Lifecycle",
                "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_FixedAssetRevaluation_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.RevaluationNo })
            .HasDatabaseName("UX_FixedAssetRevaluation_Company_RevaluationNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_FixedAssetRevaluation_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.FixedAssetId, x.RevaluationDate });

        builder.Property(x => x.RevaluationNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.PreviousCarryingAmount).HasPrecision(18, 4);
        builder.Property(x => x.FairValue).HasPrecision(18, 4);
        builder.Property(x => x.OciDelta).HasPrecision(18, 4);
        builder.Property(x => x.PnlDelta).HasPrecision(18, 4);
        builder.Property(x => x.NewRevaluationSurplus).HasPrecision(18, 4);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<FixedAssetRecord>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.FixedAssetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevaluationSurplusAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevaluationPnlAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DeferredRevenueContractConfiguration : IEntityTypeConfiguration<DeferredRevenueContract>
{
    public void Configure(EntityTypeBuilder<DeferredRevenueContract> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("DeferredRevenueContract", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_DeferredRevenueContract_Method",
                "[RecognitionMethod] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_DeferredRevenueContract_Status",
                "[Status] IN (1, 2, 3)");
            table.HasCheckConstraint(
                "CK_DeferredRevenueContract_Dates",
                "[EndDate] >= [StartDate]");
            table.HasCheckConstraint(
                "CK_DeferredRevenueContract_Amounts",
                "[TotalAmount] > 0 AND [RecognizedAmount] >= 0 AND [RecognizedAmount] <= [TotalAmount]");
            table.HasCheckConstraint(
                "CK_DeferredRevenueContract_Lifecycle",
                "([Status] IN (1, 2) AND [CancelledByUserId] IS NULL AND [CancelledAtUtc] IS NULL) OR " +
                "([Status] = 3 AND [CancelledByUserId] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_DeferredRevenueContract_ImmutableFinalized");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.ContractNo })
            .HasDatabaseName("UX_DeferredRevenueContract_Company_ContractNo")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CommandId })
            .HasDatabaseName("UX_DeferredRevenueContract_Company_CommandId")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.Status });

        builder.Property(x => x.ContractNo)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.TotalAmount).HasPrecision(18, 4);
        builder.Property(x => x.RecognizedAmount).HasPrecision(18, 4);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Party>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerPartyId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CustomerDocument>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerDocumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DeferredRevenueAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RevenueAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CreatedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CancelledByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DeferredRevenueScheduleLineConfiguration : IEntityTypeConfiguration<DeferredRevenueScheduleLine>
{
    public void Configure(EntityTypeBuilder<DeferredRevenueScheduleLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("DeferredRevenueScheduleLine", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_DeferredRevenueScheduleLine_Sequence",
                "[SequenceNo] > 0");
            table.HasCheckConstraint(
                "CK_DeferredRevenueScheduleLine_Dates",
                "[PeriodEndDate] >= [PeriodStartDate]");
            table.HasCheckConstraint(
                "CK_DeferredRevenueScheduleLine_Amount",
                "[Amount] > 0");
            table.HasCheckConstraint(
                "CK_DeferredRevenueScheduleLine_Status",
                "[Status] IN (1, 2, 3, 4)");
            table.HasCheckConstraint(
                "CK_DeferredRevenueScheduleLine_Lifecycle",
                "([Status] IN (1, 4) AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [RecognizedByUserId] IS NULL AND [RecognizedAtUtc] IS NULL) OR " +
                "([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [RecognizedByUserId] IS NOT NULL AND [RecognizedAtUtc] IS NOT NULL) OR " +
                "([Status] = 3 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [RecognizedByUserId] IS NOT NULL AND [RecognizedAtUtc] IS NOT NULL)");
            table.HasTrigger("TR_DeferredRevenueScheduleLine_ImmutableRecognized");
        });

        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.DeferredRevenueContractId, x.SequenceNo })
            .HasDatabaseName("UX_DeferredRevenueScheduleLine_Company_Contract_Seq")
            .IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.RecognitionDate });

        builder.Property(x => x.Amount).HasPrecision(18, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<DeferredRevenueContract>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DeferredRevenueContractId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.JournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RecognizedByUserId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
