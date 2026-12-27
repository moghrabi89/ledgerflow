using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LedgerFlow.Infrastructure.Persistence.Configurations;

public sealed class InventoryItemRecordConfiguration : IEntityTypeConfiguration<InventoryItemRecord>
{
    public void Configure(EntityTypeBuilder<InventoryItemRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InventoryItem", "acct");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.Sku }).IsUnique();

        builder.Property(x => x.Sku)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(200);
        builder.Property(x => x.NameAr).HasMaxLength(200);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.BaseUomCode)
            .IsRequired()
            .HasMaxLength(16)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ReorderPoint).HasPrecision(18, 4);
        builder.Property(x => x.ReorderQuantity).HasPrecision(18, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.InventoryAssetAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.CogsAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.AdjustmentVarianceAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(x => x.GrniAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InventoryUomConversionRecordConfiguration : IEntityTypeConfiguration<InventoryUomConversionRecord>
{
    public void Configure(EntityTypeBuilder<InventoryUomConversionRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InventoryUomConversion", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_InventoryUomConversion_PositiveFactor",
                "[ConversionFactor] > 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.ItemId, x.UomCode }).IsUnique();

        builder.Property(x => x.UomCode)
            .IsRequired()
            .HasMaxLength(16)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ConversionFactor).HasPrecision(18, 6);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class WarehouseRecordConfiguration : IEntityTypeConfiguration<WarehouseRecord>
{
    public void Configure(EntityTypeBuilder<WarehouseRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Warehouse", "acct");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();

        builder.Property(x => x.Code)
            .IsRequired()
            .HasMaxLength(32)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Name)
            .IsRequired()
            .HasMaxLength(150);
        builder.Property(x => x.NameAr).HasMaxLength(150);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CostCenter>()
            .WithMany()
            .HasForeignKey(x => x.CostCenterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class InventoryValuationPolicyRecordConfiguration : IEntityTypeConfiguration<InventoryValuationPolicyRecord>
{
    public void Configure(EntityTypeBuilder<InventoryValuationPolicyRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InventoryValuationPolicy", "acct");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.EffectiveFromDate }).IsUnique();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockBalanceRecordConfiguration : IEntityTypeConfiguration<StockBalanceRecord>
{
    public void Configure(EntityTypeBuilder<StockBalanceRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("StockBalance", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_StockBalance_ZeroQtyZeroValue",
                "([QuantityOnHand] <> 0) OR ([QuantityOnHand] = 0 AND [TotalCostValue] = 0)");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId }).IsUnique();

        builder.Property(x => x.QuantityOnHand).HasPrecision(18, 4);
        builder.Property(x => x.TotalCostValue).HasPrecision(19, 4);
        builder.Property(x => x.AverageUnitCost).HasPrecision(19, 6);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseRecord>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockCostLayerRecordConfiguration : IEntityTypeConfiguration<StockCostLayerRecord>
{
    public void Configure(EntityTypeBuilder<StockCostLayerRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("StockCostLayer", "acct", table =>
        {
            table.HasCheckConstraint(
                "CK_StockCostLayer_RemainingNonNegative",
                "[RemainingQuantity] >= 0 AND [RemainingValueBase] >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId, x.ReceivedAtUtc });

        builder.Property(x => x.BatchOrSerialNumber)
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.OriginalQuantity).HasPrecision(18, 4);
        builder.Property(x => x.RemainingQuantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitCostBase).HasPrecision(19, 6);
        builder.Property(x => x.RemainingValueBase).HasPrecision(19, 4);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseRecord>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLedgerEntryRecord>()
            .WithMany()
            .HasForeignKey(x => x.ReceiptLedgerEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockLedgerEntryRecordConfiguration : IEntityTypeConfiguration<StockLedgerEntryRecord>
{
    public void Configure(EntityTypeBuilder<StockLedgerEntryRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("StockLedgerEntry", "acct", table =>
        {
            table.HasTrigger("TR_StockLedgerEntry_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.DocumentNumber }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId, x.MovementDate });

        builder.Property(x => x.DocumentNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.QuantityBaseUom).HasPrecision(18, 4);
        builder.Property(x => x.EnteredQuantity).HasPrecision(18, 4);
        builder.Property(x => x.EnteredUomCode)
            .IsRequired()
            .HasMaxLength(16)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.UnitCostBase).HasPrecision(19, 6);
        builder.Property(x => x.TotalCostBase).HasPrecision(19, 4);
        builder.Property(x => x.CurrencyCode)
            .IsRequired()
            .HasMaxLength(3)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.ExchangeRate).HasPrecision(19, 12);
        builder.Property(x => x.LandedCostBase).HasPrecision(19, 4);
        builder.Property(x => x.BatchOrSerialNumber)
            .HasMaxLength(128)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.Description)
            .IsRequired()
            .HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseRecord>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => x.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<GoodsReceiptLineRecord>()
            .WithMany()
            .HasForeignKey(x => x.GoodsReceiptLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierDocumentLineRecord>()
            .WithMany()
            .HasForeignKey(x => x.SupplierDocumentLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerDocumentLine>()
            .WithMany()
            .HasForeignKey(x => x.CustomerDocumentLineId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLedgerEntryRecord>()
            .WithMany()
            .HasForeignKey(x => x.ReversalOfEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PhysicalInventoryCountRecordConfiguration : IEntityTypeConfiguration<PhysicalInventoryCountRecord>
{
    public void Configure(EntityTypeBuilder<PhysicalInventoryCountRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("PhysicalInventoryCount", "acct", table =>
        {
            table.HasTrigger("TR_PhysicalInventoryCount_ImmutablePosted");
        });

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.CompanyId, x.CountNumber }).IsUnique();

        builder.Property(x => x.CountNumber)
            .IsRequired()
            .HasMaxLength(64)
            .UseCollation(DatabaseTextSemantics.BusinessCodeCollation);
        builder.Property(x => x.SystemQuantity).HasPrecision(18, 4);
        builder.Property(x => x.CountedQuantity).HasPrecision(18, 4);
        builder.Property(x => x.VarianceQuantity).HasPrecision(18, 4);
        builder.Property(x => x.VarianceValueBase).HasPrecision(19, 4);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WarehouseRecord>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryItemRecord>()
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLedgerEntryRecord>()
            .WithMany()
            .HasForeignKey(x => x.AdjustmentLedgerEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => x.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
