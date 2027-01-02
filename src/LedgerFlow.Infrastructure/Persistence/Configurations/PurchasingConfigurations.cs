using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class SupplierPurchasingProfileRecordConfiguration : IEntityTypeConfiguration<SupplierPurchasingProfileRecord>
{
    public void Configure(EntityTypeBuilder<SupplierPurchasingProfileRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SupplierPurchasingProfile", "acct", table =>
        {
            table.HasCheckConstraint("CK_SupplierPurchasingProfile_Origin", "[Origin] IN (1,2)");
            table.HasCheckConstraint("CK_SupplierPurchasingProfile_MatchingMode", "[DefaultMatchingMode] IN (1,2,3)");
            table.HasCheckConstraint("CK_SupplierPurchasingProfile_PaymentTerms", "[PaymentTermsNetDays] BETWEEN 0 AND 365");
            table.HasCheckConstraint("CK_SupplierPurchasingProfile_CreditLimit", "[CreditLimit] IS NULL OR [CreditLimit] >= 0");
            table.HasCheckConstraint("CK_SupplierPurchasingProfile_Tolerances", "[OverReceiptPercent] BETWEEN 0 AND 100 AND [UnderReceiptPercent] BETWEEN 0 AND 100 AND [PriceVariancePercent] BETWEEN 0 AND 100");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PartyId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.DefaultCurrencyCode });
        builder.Property(x => x.DefaultCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreditLimit).HasPrecision(19, 6);
        builder.Property(x => x.OverReceiptPercent).HasPrecision(7, 4);
        builder.Property(x => x.UnderReceiptPercent).HasPrecision(7, 4);
        builder.Property(x => x.PriceVariancePercent).HasPrecision(7, 4);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.DefaultCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PurchaseRequisitionRecordConfiguration : IEntityTypeConfiguration<PurchaseRequisitionRecord>
{
    public void Configure(EntityTypeBuilder<PurchaseRequisitionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PurchaseRequisition", "acct", table =>
        {
            table.HasCheckConstraint("CK_PurchaseRequisition_Status", "[Status] IN (1,2,3,4,5,6)");
            table.HasCheckConstraint("CK_PurchaseRequisition_RequisitionNo", "LEN(LTRIM(RTRIM([RequisitionNo]))) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.RequisitionNo });
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.RequestDate });
        builder.Property(x => x.RequisitionNo).HasMaxLength(30).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PurchaseRequisitionLineRecordConfiguration : IEntityTypeConfiguration<PurchaseRequisitionLineRecord>
{
    public void Configure(EntityTypeBuilder<PurchaseRequisitionLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PurchaseRequisitionLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_PurchaseRequisitionLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_PurchaseRequisitionLine_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_PurchaseRequisitionLine_EstimatedUnitPrice", "[EstimatedUnitPrice] IS NULL OR [EstimatedUnitPrice] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseRequisitionId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.AccountId });
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.EstimatedUnitPrice).HasPrecision(19, 6);
        builder.HasOne<PurchaseRequisitionRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseRequisitionId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PurchaseOrderRecordConfiguration : IEntityTypeConfiguration<PurchaseOrderRecord>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PurchaseOrder", "acct", table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrder_Status", "[Status] IN (1,2,3,4,5,6,7,8)");
            table.HasCheckConstraint("CK_PurchaseOrder_MatchingMode", "[MatchingMode] IN (2,3)");
            table.HasCheckConstraint("CK_PurchaseOrder_Dates", "[ExpectedDate] IS NULL OR [ExpectedDate] >= [OrderDate]");
            table.HasCheckConstraint("CK_PurchaseOrder_OrderNo", "LEN(LTRIM(RTRIM([OrderNo]))) > 0");
            table.HasCheckConstraint("CK_PurchaseOrder_Tolerances", "[OverReceiptPercent] BETWEEN 0 AND 100 AND [UnderReceiptPercent] BETWEEN 0 AND 100 AND [PriceVariancePercent] BETWEEN 0 AND 100");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.OrderNo });
        builder.HasIndex(x => new { x.CompanyId, x.SupplierPartyId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseRequisitionId });
        builder.Property(x => x.OrderNo).HasMaxLength(30).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OverReceiptPercent).HasPrecision(7, 4);
        builder.Property(x => x.UnderReceiptPercent).HasPrecision(7, 4);
        builder.Property(x => x.PriceVariancePercent).HasPrecision(7, 4);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SupplierPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PurchaseRequisitionRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseRequisitionId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PurchaseOrderLineRecordConfiguration : IEntityTypeConfiguration<PurchaseOrderLineRecord>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PurchaseOrderLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrderLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_PurchaseOrderLine_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_PurchaseOrderLine_UnitPrice", "[UnitPrice] >= 0");
            table.HasCheckConstraint("CK_PurchaseOrderLine_Progress", "[ReceivedQuantity] >= 0 AND [InvoicedQuantity] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.PurchaseOrderId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseOrderId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.AccountId });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId });
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 6);
        builder.Property(x => x.ReceivedQuantity).HasPrecision(19, 4);
        builder.Property(x => x.InvoicedQuantity).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<PurchaseOrderRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class GoodsReceiptRecordConfiguration : IEntityTypeConfiguration<GoodsReceiptRecord>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("GoodsReceipt", "acct", table =>
        {
            table.HasCheckConstraint("CK_GoodsReceipt_ReceiptNo", "LEN(LTRIM(RTRIM([ReceiptNo]))) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.PurchaseOrderId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.ReceiptNo });
        builder.Property(x => x.ReceiptNo).HasMaxLength(30).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Notes).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<PurchaseOrderRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class GoodsReceiptLineRecordConfiguration : IEntityTypeConfiguration<GoodsReceiptLineRecord>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("GoodsReceiptLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_GoodsReceiptLine_Quantity", "[Quantity] > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseOrderId, x.GoodsReceiptId, x.PurchaseOrderLineId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId });
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.HasOne<GoodsReceiptRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId, x.GoodsReceiptId }).HasPrincipalKey(x => new { x.CompanyId, x.PurchaseOrderId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PurchaseOrderLineRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId }).HasPrincipalKey(x => new { x.CompanyId, x.PurchaseOrderId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SupplierDocumentRecordConfiguration : IEntityTypeConfiguration<SupplierDocumentRecord>
{
    public void Configure(EntityTypeBuilder<SupplierDocumentRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SupplierDocument", "acct", table =>
        {
            table.HasCheckConstraint("CK_SupplierDocument_Kind", "[Kind] IN (1,2,3)");
            table.HasCheckConstraint("CK_SupplierDocument_Settlement", "[Settlement] IN (1,2)");
            table.HasCheckConstraint("CK_SupplierDocument_Status", "[Status] IN (1,2,3)");
            table.HasCheckConstraint("CK_SupplierDocument_PricingBasis", "[PricingBasis] IN (1,2)");
            table.HasCheckConstraint("CK_SupplierDocument_Dates", "[DueDate] >= [InvoiceDate]");
            table.HasCheckConstraint("CK_SupplierDocument_GrossAmount", "[GrossAmount] > 0");
            table.HasCheckConstraint("CK_SupplierDocument_Original", "([Kind] = 1 AND [OriginalSupplierDocumentId] IS NULL) OR ([Kind] IN (2,3) AND [OriginalSupplierDocumentId] IS NOT NULL)");
            table.HasCheckConstraint("CK_SupplierDocument_CreditNoteSettlement", "NOT ([Kind] = 3 AND [Settlement] = 2)");
            table.HasCheckConstraint("CK_SupplierDocument_Posting", "([Status] = 1 AND [JournalEntryId] IS NULL) OR ([Status] IN (2,3) AND [JournalEntryId] IS NOT NULL)");
            table.HasCheckConstraint("CK_SupplierDocument_Fingerprint", "LEN([Fingerprint]) = 64");
            table.HasCheckConstraint("CK_SupplierDocument_NormalizedNumber", "LEN([NormalizedNumber]) > 0");
            table.HasTrigger("TR_SupplierDocument_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SupplierPartyId, x.NormalizedNumber })
            .IsUnique()
            .HasFilter("[Status] <> 3");
        builder.HasIndex(x => new { x.CompanyId, x.Fingerprint })
            .IsUnique()
            .HasFilter("[Status] <> 3");
        builder.HasIndex(x => new { x.CompanyId, x.SupplierPartyId, x.DueDate });
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryId }).IsUnique().HasFilter("[JournalEntryId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.OriginalSupplierDocumentId });
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseOrderId });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.SettlementAccountId });
        builder.Property(x => x.SupplierInvoiceNumber).HasMaxLength(100);
        builder.Property(x => x.NormalizedNumber).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Fingerprint).HasColumnType("char(64)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.GrossAmount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SupplierPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PurchaseOrderRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SupplierDocumentRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OriginalSupplierDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalEntryId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SettlementAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SupplierDocumentLineRecordConfiguration : IEntityTypeConfiguration<SupplierDocumentLineRecord>
{
    public void Configure(EntityTypeBuilder<SupplierDocumentLineRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SupplierDocumentLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_SupplierDocumentLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_SupplierDocumentLine_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_SupplierDocumentLine_OrderMatch", "([PurchaseOrderLineId] IS NULL AND [Quantity] IS NULL AND [UnitPrice] IS NULL) OR ([PurchaseOrderLineId] IS NOT NULL AND [Quantity] IS NOT NULL AND [UnitPrice] IS NOT NULL AND [Quantity] > 0 AND [UnitPrice] >= 0)");
            table.HasTrigger("TR_SupplierDocumentLine_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SupplierDocumentId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.PurchaseOrderLineId });
        builder.HasIndex(x => new { x.CompanyId, x.AccountId });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId });
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 6);
        builder.Property(x => x.Amount).HasPrecision(19, 6);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.HasOne<SupplierDocumentRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SupplierDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PurchaseOrderLineRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PurchaseOrderLineId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SupplierSettlementAllocationRecordConfiguration : IEntityTypeConfiguration<SupplierSettlementAllocationRecord>
{
    public void Configure(EntityTypeBuilder<SupplierSettlementAllocationRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SupplierSettlementAllocation", "acct", table =>
        {
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_SourceKind", "[SourceKind] IN (1,2)");
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_Status", "[Status] IN (1,2)");
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_Source", "([SourceKind] = 1 AND [PaymentVoucherId] IS NOT NULL AND [CreditSupplierDocumentId] IS NULL) OR ([SourceKind] = 2 AND [CreditSupplierDocumentId] IS NOT NULL AND [PaymentVoucherId] IS NULL)");
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_NotSelf", "[CreditSupplierDocumentId] IS NULL OR [CreditSupplierDocumentId] <> [SupplierDocumentId]");
            table.HasCheckConstraint("CK_SupplierSettlementAllocation_Release", "([Status] = 1 AND [ReleasedByUserId] IS NULL AND [ReleasedOn] IS NULL) OR ([Status] = 2 AND [ReleasedByUserId] IS NOT NULL AND [ReleasedOn] IS NOT NULL AND [ReleasedOn] >= [AllocationDate])");
            table.HasTrigger("TR_SupplierSettlementAllocation_ImmutableActive");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SupplierDocumentId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.SupplierPartyId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.PaymentVoucherId });
        builder.HasIndex(x => new { x.CompanyId, x.CreditSupplierDocumentId });
        builder.Property(x => x.Amount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SupplierPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SupplierDocumentRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SupplierDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SupplierDocumentRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CreditSupplierDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Voucher>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PaymentVoucherId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}
