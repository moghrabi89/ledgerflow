using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class CustomerSalesProfileRecordConfiguration : IEntityTypeConfiguration<CustomerSalesProfileRecord>
{
    public void Configure(EntityTypeBuilder<CustomerSalesProfileRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("CustomerSalesProfile", "acct", table =>
        {
            table.HasCheckConstraint("CK_CustomerSalesProfile_Origin", "[Origin] IN (1,2)");
            table.HasCheckConstraint("CK_CustomerSalesProfile_CreditPolicy", "[CreditPolicy] IN (1,2)");
            table.HasCheckConstraint("CK_CustomerSalesProfile_PaymentTerms", "[PaymentTermsNetDays] BETWEEN 0 AND 365");
            table.HasCheckConstraint("CK_CustomerSalesProfile_CreditLimit", "[CreditLimit] IS NULL OR [CreditLimit] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.PartyId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.DefaultCurrencyCode });
        builder.Property(x => x.DefaultCurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CreditLimit).HasPrecision(19, 6);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.DefaultCurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SalesQuotationConfiguration : IEntityTypeConfiguration<SalesQuotation>
{
    public void Configure(EntityTypeBuilder<SalesQuotation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SalesQuotation", "acct", table =>
        {
            table.HasCheckConstraint("CK_SalesQuotation_Status", "[Status] IN (1,2,3,4,5,6,7,8)");
            table.HasCheckConstraint("CK_SalesQuotation_Dates", "[ValidUntilDate] >= [QuotationDate]");
            table.HasCheckConstraint("CK_SalesQuotation_QuotationNo", "[QuotationNo] IS NOT NULL AND LEN(LTRIM(RTRIM([QuotationNo]))) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.QuotationNo });
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.QuotationDate });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.Property(x => x.QuotationNo).HasMaxLength(30).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CustomerPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SalesQuotationLineConfiguration : IEntityTypeConfiguration<SalesQuotationLine>
{
    public void Configure(EntityTypeBuilder<SalesQuotationLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SalesQuotationLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_SalesQuotationLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_SalesQuotationLine_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_SalesQuotationLine_UnitPrice", "[UnitPrice] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SalesQuotationId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.RevenueAccountId });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId });
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 6);
        builder.HasOne<SalesQuotation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SalesQuotationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RevenueAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    public void Configure(EntityTypeBuilder<SalesOrder> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SalesOrder", "acct", table =>
        {
            table.HasCheckConstraint("CK_SalesOrder_Status", "[Status] IN (1,2,3,4,5,6,7,8)");
            table.HasCheckConstraint("CK_SalesOrder_Dates", "[RequestedDeliveryDate] IS NULL OR [RequestedDeliveryDate] >= [OrderDate]");
            table.HasCheckConstraint("CK_SalesOrder_OrderNo", "[OrderNo] IS NOT NULL AND LEN(LTRIM(RTRIM([OrderNo]))) > 0");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.OrderNo });
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.SalesQuotationId });
        builder.Property(x => x.OrderNo).HasMaxLength(30).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CustomerPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SalesQuotation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SalesQuotationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    public void Configure(EntityTypeBuilder<SalesOrderLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("SalesOrderLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_SalesOrderLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_SalesOrderLine_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_SalesOrderLine_UnitPrice", "[UnitPrice] >= 0");
            table.HasCheckConstraint("CK_SalesOrderLine_Progress", "[InvoicedQuantity] >= 0 AND [InvoicedQuantity] <= [Quantity]");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasAlternateKey(x => new { x.CompanyId, x.SalesOrderId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.SalesOrderId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.RevenueAccountId });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId });
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 6);
        builder.Property(x => x.InvoicedQuantity).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<SalesOrder>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SalesOrderId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RevenueAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class CustomerDocumentConfiguration : IEntityTypeConfiguration<CustomerDocument>
{
    public void Configure(EntityTypeBuilder<CustomerDocument> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("CustomerDocument", "acct", table =>
        {
            table.HasCheckConstraint("CK_CustomerDocument_Kind", "[Kind] IN (1,2,3,4,5)");
            table.HasCheckConstraint("CK_CustomerDocument_Settlement", "[Settlement] IN (1,2)");
            table.HasCheckConstraint("CK_CustomerDocument_Status", "[Status] IN (1,2,3)");
            table.HasCheckConstraint("CK_CustomerDocument_PricingBasis", "[PricingBasis] IN (1,2)");
            table.HasCheckConstraint("CK_CustomerDocument_Dates", "[DueDate] >= [DocumentDate]");
            table.HasCheckConstraint("CK_CustomerDocument_GrossAmount", "[GrossAmount] > 0");
            table.HasCheckConstraint("CK_CustomerDocument_Original", "([Kind] = 1 AND [OriginalCustomerDocumentId] IS NULL) OR ([Kind] IN (2,3,4,5) AND [OriginalCustomerDocumentId] IS NOT NULL)");
            table.HasCheckConstraint("CK_CustomerDocument_CreditNoteSettlement", "NOT ([Kind] IN (3,4) AND [Settlement] = 2)");
            table.HasCheckConstraint(
                "CK_CustomerDocument_Posting",
                "([Status] = 1 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL) OR " +
                "([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL) OR " +
                "([Status] = 3 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId])");
            table.HasCheckConstraint("CK_CustomerDocument_Fingerprint", "[Fingerprint] IS NOT NULL AND LEN([Fingerprint]) = 64");
            table.HasCheckConstraint("CK_CustomerDocument_NormalizedNumber", "[NormalizedNumber] IS NOT NULL AND LEN([NormalizedNumber]) > 0");
            table.HasTrigger("TR_CustomerDocument_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.NormalizedNumber })
            .IsUnique()
            .HasFilter("[Status] <> 3");
        builder.HasIndex(x => new { x.CompanyId, x.Fingerprint })
            .IsUnique()
            .HasFilter("[Status] <> 3");
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.DueDate });
        builder.HasIndex(x => new { x.CompanyId, x.JournalEntryId }).IsUnique().HasFilter("[JournalEntryId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.ReversalJournalEntryId }).IsUnique().HasFilter("[ReversalJournalEntryId] IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.OriginalCustomerDocumentId });
        builder.HasIndex(x => new { x.CompanyId, x.SalesOrderId });
        builder.HasIndex(x => new { x.CompanyId, x.CurrencyCode });
        builder.HasIndex(x => new { x.CompanyId, x.SettlementAccountId });
        builder.Property(x => x.DocumentNumber).HasMaxLength(100);
        builder.Property(x => x.NormalizedNumber).HasMaxLength(100).UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Fingerprint).HasColumnType("char(64)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.CurrencyCode).HasColumnType("char(3)").UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.GrossAmount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CustomerPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CurrencyMaster>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CurrencyCode }).HasPrincipalKey(x => new { x.CompanyId, x.Code }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SalesOrder>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SalesOrderId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CustomerDocument>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OriginalCustomerDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalEntryId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<JournalEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReversalJournalEntryId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SettlementAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class CustomerDocumentLineConfiguration : IEntityTypeConfiguration<CustomerDocumentLine>
{
    public void Configure(EntityTypeBuilder<CustomerDocumentLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("CustomerDocumentLine", "acct", table =>
        {
            table.HasCheckConstraint("CK_CustomerDocumentLine_LineNo", "[LineNo] > 0");
            table.HasCheckConstraint("CK_CustomerDocumentLine_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_CustomerDocumentLine_OrderMatch", "([SalesOrderLineId] IS NULL AND [Quantity] IS NULL AND [UnitPrice] IS NULL) OR ([SalesOrderLineId] IS NOT NULL AND [Quantity] IS NOT NULL AND [UnitPrice] IS NOT NULL AND [Quantity] > 0 AND [UnitPrice] >= 0)");
            table.HasTrigger("TR_CustomerDocumentLine_ImmutablePosted");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.CustomerDocumentId, x.LineNo }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.SalesOrderLineId });
        builder.HasIndex(x => new { x.CompanyId, x.RevenueAccountId });
        builder.HasIndex(x => new { x.CompanyId, x.TaxCodeId });
        builder.Property(x => x.Quantity).HasPrecision(19, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(19, 6);
        builder.Property(x => x.Amount).HasPrecision(19, 6);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.HasOne<CustomerDocument>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CustomerDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SalesOrderLineId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RevenueAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TaxCodeRecord>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TaxCodeId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class CustomerSettlementAllocationConfiguration : IEntityTypeConfiguration<CustomerSettlementAllocation>
{
    public void Configure(EntityTypeBuilder<CustomerSettlementAllocation> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("CustomerSettlementAllocation", "acct", table =>
        {
            table.HasCheckConstraint("CK_CustomerSettlementAllocation_SourceKind", "[SourceKind] IN (1,2,3,4)");
            table.HasCheckConstraint("CK_CustomerSettlementAllocation_Status", "[Status] IN (1,2)");
            table.HasCheckConstraint("CK_CustomerSettlementAllocation_Amount", "[Amount] > 0");
            table.HasCheckConstraint(
                "CK_CustomerSettlementAllocation_Source",
                "([SourceKind] IN (1,4) AND [ReceiptVoucherId] IS NOT NULL AND [SourceCustomerDocumentId] IS NULL) OR " +
                "([SourceKind] IN (2,3) AND [SourceCustomerDocumentId] IS NOT NULL AND [ReceiptVoucherId] IS NULL)");
            table.HasCheckConstraint("CK_CustomerSettlementAllocation_NotSelf", "[SourceCustomerDocumentId] IS NULL OR [SourceCustomerDocumentId] <> [TargetCustomerDocumentId]");
            table.HasCheckConstraint(
                "CK_CustomerSettlementAllocation_Release",
                "([Status] = 1 AND [ReleasedAtUtc] IS NULL AND [ReleasedByUserId] IS NULL) OR " +
                "([Status] = 2 AND [ReleasedAtUtc] IS NOT NULL AND [ReleasedByUserId] IS NOT NULL)");
            table.HasTrigger("TR_CustomerSettlementAllocation_ImmutableActive");
        });
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.CompanyId, x.Id });
        builder.HasIndex(x => new { x.CompanyId, x.TargetCustomerDocumentId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.CustomerPartyId, x.Status });
        builder.HasIndex(x => new { x.CompanyId, x.ReceiptVoucherId });
        builder.HasIndex(x => new { x.CompanyId, x.SourceCustomerDocumentId });
        builder.Property(x => x.Amount).HasPrecision(19, 6);
        builder.Property(x => x.CreatedAtUtc).HasColumnType("datetime2(7)").HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ReleasedAtUtc).HasColumnType("datetime2(7)");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<Party>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CustomerPartyId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CustomerDocument>().WithMany().HasForeignKey(x => new { x.CompanyId, x.TargetCustomerDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CustomerDocument>().WithMany().HasForeignKey(x => new { x.CompanyId, x.SourceCustomerDocumentId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Voucher>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReceiptVoucherId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.NoAction);
    }
}
