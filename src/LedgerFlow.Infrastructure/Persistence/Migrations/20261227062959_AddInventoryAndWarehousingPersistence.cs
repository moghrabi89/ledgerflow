using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddInventoryAndWarehousingPersistence : Migration
{
    private static readonly string[] InventoryItemSkuUniqueColumns = ["CompanyId", "Sku"];
    private static readonly string[] InventoryUomConversionUniqueColumns = ["CompanyId", "ItemId", "UomCode"];
    private static readonly string[] InventoryValuationPolicyUniqueColumns = ["CompanyId", "EffectiveFromDate"];
    private static readonly string[] PhysicalInventoryCountUniqueColumns = ["CompanyId", "CountNumber"];
    private static readonly string[] StockBalanceUniqueColumns = ["CompanyId", "WarehouseId", "ItemId"];
    private static readonly string[] StockCostLayerLookupColumns = ["CompanyId", "WarehouseId", "ItemId", "ReceivedAtUtc"];
    private static readonly string[] StockLedgerEntryDocumentUniqueColumns = ["CompanyId", "DocumentNumber"];
    private static readonly string[] StockLedgerEntryLookupColumns = ["CompanyId", "WarehouseId", "ItemId", "MovementDate"];
    private static readonly string[] WarehouseCodeUniqueColumns = ["CompanyId", "Code"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");

        migrationBuilder.CreateTable(
            name: "InventoryItem",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Sku = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                BaseUomCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                IsStockable = table.Column<bool>(type: "bit", nullable: false),
                TrackingMode = table.Column<int>(type: "int", nullable: false),
                InventoryAssetAccountId = table.Column<long>(type: "bigint", nullable: true),
                CogsAccountId = table.Column<long>(type: "bigint", nullable: true),
                AdjustmentVarianceAccountId = table.Column<long>(type: "bigint", nullable: true),
                GrniAccountId = table.Column<long>(type: "bigint", nullable: true),
                ReorderPoint = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                ReorderQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryItem", x => x.Id);
                table.ForeignKey(
                    name: "FK_InventoryItem_Account_AdjustmentVarianceAccountId",
                    column: x => x.AdjustmentVarianceAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryItem_Account_CogsAccountId",
                    column: x => x.CogsAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryItem_Account_GrniAccountId",
                    column: x => x.GrniAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryItem_Account_InventoryAssetAccountId",
                    column: x => x.InventoryAssetAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryItem_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "InventoryValuationPolicy",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                EffectiveFromDate = table.Column<DateOnly>(type: "date", nullable: false),
                ValuationMethod = table.Column<int>(type: "int", nullable: false),
                AllowNegativeStock = table.Column<bool>(type: "bit", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryValuationPolicy", x => x.Id);
                table.ForeignKey(
                    name: "FK_InventoryValuationPolicy_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Warehouse",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Warehouse", x => x.Id);
                table.ForeignKey(
                    name: "FK_Warehouse_Branch_BranchId",
                    column: x => x.BranchId,
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Warehouse_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Warehouse_CostCenter_CostCenterId",
                    column: x => x.CostCenterId,
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "InventoryUomConversion",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
                UomCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                ConversionFactor = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryUomConversion", x => x.Id);
                table.CheckConstraint("CK_InventoryUomConversion_PositiveFactor", "[ConversionFactor] > 0");
                table.ForeignKey(
                    name: "FK_InventoryUomConversion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryUomConversion_InventoryItem_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockBalance",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WarehouseId = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
                QuantityOnHand = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                TotalCostValue = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AverageUnitCost = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                LastMovementAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastIssueAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockBalance", x => x.Id);
                table.CheckConstraint("CK_StockBalance_ZeroQtyZeroValue", "([QuantityOnHand] <> 0) OR ([QuantityOnHand] = 0 AND [TotalCostValue] = 0)");
                table.ForeignKey(
                    name: "FK_StockBalance_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockBalance_InventoryItem_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockBalance_Warehouse_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "acct",
                    principalTable: "Warehouse",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockLedgerEntry",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                MovementType = table.Column<int>(type: "int", nullable: false),
                WarehouseId = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
                MovementDate = table.Column<DateOnly>(type: "date", nullable: false),
                QuantityBaseUom = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                EnteredQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                EnteredUomCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                UnitCostBase = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                TotalCostBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExchangeRate = table.Column<decimal>(type: "decimal(19,12)", precision: 19, scale: 12, nullable: false),
                LandedCostBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                BatchOrSerialNumber = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                GoodsReceiptLineId = table.Column<long>(type: "bigint", nullable: true),
                SupplierDocumentLineId = table.Column<long>(type: "bigint", nullable: true),
                CustomerDocumentLineId = table.Column<long>(type: "bigint", nullable: true),
                ReversalOfEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockLedgerEntry", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_CustomerDocumentLine_CustomerDocumentLineId",
                    column: x => x.CustomerDocumentLineId,
                    principalSchema: "acct",
                    principalTable: "CustomerDocumentLine",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_GoodsReceiptLine_GoodsReceiptLineId",
                    column: x => x.GoodsReceiptLineId,
                    principalSchema: "acct",
                    principalTable: "GoodsReceiptLine",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_InventoryItem_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_JournalEntry_JournalEntryId",
                    column: x => x.JournalEntryId,
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_StockLedgerEntry_ReversalOfEntryId",
                    column: x => x.ReversalOfEntryId,
                    principalSchema: "acct",
                    principalTable: "StockLedgerEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_SupplierDocumentLine_SupplierDocumentLineId",
                    column: x => x.SupplierDocumentLineId,
                    principalSchema: "acct",
                    principalTable: "SupplierDocumentLine",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockLedgerEntry_Warehouse_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "acct",
                    principalTable: "Warehouse",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PhysicalInventoryCount",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CountNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                WarehouseId = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
                CountDate = table.Column<DateOnly>(type: "date", nullable: false),
                SystemQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                CountedQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                VarianceQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                VarianceValueBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AdjustmentLedgerEntryId = table.Column<long>(type: "bigint", nullable: true),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PhysicalInventoryCount", x => x.Id);
                table.ForeignKey(
                    name: "FK_PhysicalInventoryCount_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PhysicalInventoryCount_InventoryItem_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PhysicalInventoryCount_JournalEntry_JournalEntryId",
                    column: x => x.JournalEntryId,
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PhysicalInventoryCount_StockLedgerEntry_AdjustmentLedgerEntryId",
                    column: x => x.AdjustmentLedgerEntryId,
                    principalSchema: "acct",
                    principalTable: "StockLedgerEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PhysicalInventoryCount_Warehouse_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "acct",
                    principalTable: "Warehouse",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockCostLayer",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                WarehouseId = table.Column<long>(type: "bigint", nullable: false),
                ItemId = table.Column<long>(type: "bigint", nullable: false),
                ReceiptLedgerEntryId = table.Column<long>(type: "bigint", nullable: true),
                BatchOrSerialNumber = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                ExpiryDate = table.Column<DateOnly>(type: "date", nullable: true),
                ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                OriginalQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                RemainingQuantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                UnitCostBase = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                RemainingValueBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockCostLayer", x => x.Id);
                table.CheckConstraint("CK_StockCostLayer_RemainingNonNegative", "[RemainingQuantity] >= 0 AND [RemainingValueBase] >= 0");
                table.ForeignKey(
                    name: "FK_StockCostLayer_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockCostLayer_InventoryItem_ItemId",
                    column: x => x.ItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockCostLayer_StockLedgerEntry_ReceiptLedgerEntryId",
                    column: x => x.ReceiptLedgerEntryId,
                    principalSchema: "acct",
                    principalTable: "StockLedgerEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_StockCostLayer_Warehouse_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "acct",
                    principalTable: "Warehouse",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14)");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryItem_AdjustmentVarianceAccountId",
            schema: "acct",
            table: "InventoryItem",
            column: "AdjustmentVarianceAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryItem_CogsAccountId",
            schema: "acct",
            table: "InventoryItem",
            column: "CogsAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryItem_CompanyId_Sku",
            schema: "acct",
            table: "InventoryItem",
            columns: InventoryItemSkuUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryItem_GrniAccountId",
            schema: "acct",
            table: "InventoryItem",
            column: "GrniAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryItem_InventoryAssetAccountId",
            schema: "acct",
            table: "InventoryItem",
            column: "InventoryAssetAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryUomConversion_CompanyId_ItemId_UomCode",
            schema: "acct",
            table: "InventoryUomConversion",
            columns: InventoryUomConversionUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryUomConversion_ItemId",
            schema: "acct",
            table: "InventoryUomConversion",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryValuationPolicy_CompanyId_EffectiveFromDate",
            schema: "acct",
            table: "InventoryValuationPolicy",
            columns: InventoryValuationPolicyUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PhysicalInventoryCount_AdjustmentLedgerEntryId",
            schema: "acct",
            table: "PhysicalInventoryCount",
            column: "AdjustmentLedgerEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_PhysicalInventoryCount_CompanyId_CountNumber",
            schema: "acct",
            table: "PhysicalInventoryCount",
            columns: PhysicalInventoryCountUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PhysicalInventoryCount_ItemId",
            schema: "acct",
            table: "PhysicalInventoryCount",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_PhysicalInventoryCount_JournalEntryId",
            schema: "acct",
            table: "PhysicalInventoryCount",
            column: "JournalEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_PhysicalInventoryCount_WarehouseId",
            schema: "acct",
            table: "PhysicalInventoryCount",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockBalance_CompanyId_WarehouseId_ItemId",
            schema: "acct",
            table: "StockBalance",
            columns: StockBalanceUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockBalance_ItemId",
            schema: "acct",
            table: "StockBalance",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_StockBalance_WarehouseId",
            schema: "acct",
            table: "StockBalance",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCostLayer_CompanyId_WarehouseId_ItemId_ReceivedAtUtc",
            schema: "acct",
            table: "StockCostLayer",
            columns: StockCostLayerLookupColumns);

        migrationBuilder.CreateIndex(
            name: "IX_StockCostLayer_ItemId",
            schema: "acct",
            table: "StockCostLayer",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCostLayer_ReceiptLedgerEntryId",
            schema: "acct",
            table: "StockCostLayer",
            column: "ReceiptLedgerEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_StockCostLayer_WarehouseId",
            schema: "acct",
            table: "StockCostLayer",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_CompanyId_DocumentNumber",
            schema: "acct",
            table: "StockLedgerEntry",
            columns: StockLedgerEntryDocumentUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_CompanyId_WarehouseId_ItemId_MovementDate",
            schema: "acct",
            table: "StockLedgerEntry",
            columns: StockLedgerEntryLookupColumns);

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_CustomerDocumentLineId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "CustomerDocumentLineId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_GoodsReceiptLineId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "GoodsReceiptLineId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_ItemId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "ItemId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_JournalEntryId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "JournalEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_ReversalOfEntryId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "ReversalOfEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_SupplierDocumentLineId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "SupplierDocumentLineId");

        migrationBuilder.CreateIndex(
            name: "IX_StockLedgerEntry_WarehouseId",
            schema: "acct",
            table: "StockLedgerEntry",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "IX_Warehouse_BranchId",
            schema: "acct",
            table: "Warehouse",
            column: "BranchId");

        migrationBuilder.CreateIndex(
            name: "IX_Warehouse_CompanyId_Code",
            schema: "acct",
            table: "Warehouse",
            columns: WarehouseCodeUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Warehouse_CostCenterId",
            schema: "acct",
            table: "Warehouse",
            column: "CostCenterId");

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_StockLedgerEntry_ImmutablePosted]
            ON [acct].[StockLedgerEntry]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] <> 1)
                    BEGIN
                        THROW 51015, 'acct.StockLedgerEntry posted or reversed records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] <> 1
                      AND (
                          d.[Status] <> 2
                          OR i.[Status] <> 3
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[DocumentNumber] <> d.[DocumentNumber]
                          OR i.[MovementType] <> d.[MovementType]
                          OR i.[WarehouseId] <> d.[WarehouseId]
                          OR i.[ItemId] <> d.[ItemId]
                          OR i.[MovementDate] <> d.[MovementDate]
                          OR i.[QuantityBaseUom] <> d.[QuantityBaseUom]
                          OR i.[EnteredQuantity] <> d.[EnteredQuantity]
                          OR i.[EnteredUomCode] <> d.[EnteredUomCode]
                          OR i.[UnitCostBase] <> d.[UnitCostBase]
                          OR i.[TotalCostBase] <> d.[TotalCostBase]
                          OR i.[CurrencyCode] <> d.[CurrencyCode]
                          OR i.[ExchangeRate] <> d.[ExchangeRate]
                          OR i.[LandedCostBase] <> d.[LandedCostBase]
                          OR (i.[BatchOrSerialNumber] <> d.[BatchOrSerialNumber] OR (i.[BatchOrSerialNumber] IS NULL AND d.[BatchOrSerialNumber] IS NOT NULL) OR (i.[BatchOrSerialNumber] IS NOT NULL AND d.[BatchOrSerialNumber] IS NULL))
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR (i.[GoodsReceiptLineId] <> d.[GoodsReceiptLineId] OR (i.[GoodsReceiptLineId] IS NULL AND d.[GoodsReceiptLineId] IS NOT NULL) OR (i.[GoodsReceiptLineId] IS NOT NULL AND d.[GoodsReceiptLineId] IS NULL))
                          OR (i.[SupplierDocumentLineId] <> d.[SupplierDocumentLineId] OR (i.[SupplierDocumentLineId] IS NULL AND d.[SupplierDocumentLineId] IS NOT NULL) OR (i.[SupplierDocumentLineId] IS NOT NULL AND d.[SupplierDocumentLineId] IS NULL))
                          OR (i.[CustomerDocumentLineId] <> d.[CustomerDocumentLineId] OR (i.[CustomerDocumentLineId] IS NULL AND d.[CustomerDocumentLineId] IS NOT NULL) OR (i.[CustomerDocumentLineId] IS NOT NULL AND d.[CustomerDocumentLineId] IS NULL))
                          OR (i.[ReversalOfEntryId] <> d.[ReversalOfEntryId] OR (i.[ReversalOfEntryId] IS NULL AND d.[ReversalOfEntryId] IS NOT NULL) OR (i.[ReversalOfEntryId] IS NOT NULL AND d.[ReversalOfEntryId] IS NULL))
                          OR i.[Description] <> d.[Description]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                      )
                )
                BEGIN
                    THROW 51015, 'acct.StockLedgerEntry posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PhysicalInventoryCount_ImmutablePosted]
            ON [acct].[PhysicalInventoryCount]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = 2)
                BEGIN
                    THROW 51016, 'acct.PhysicalInventoryCount posted records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_PhysicalInventoryCount_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_StockLedgerEntry_ImmutablePosted];
            """);
        migrationBuilder.DropTable(
            name: "InventoryUomConversion",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "InventoryValuationPolicy",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PhysicalInventoryCount",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "StockBalance",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "StockCostLayer",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "StockLedgerEntry",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "InventoryItem",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "Warehouse",
            schema: "acct");

        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");

        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10)");
    }
}
