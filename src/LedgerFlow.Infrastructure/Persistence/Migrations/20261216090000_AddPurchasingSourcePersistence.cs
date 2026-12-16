using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddPurchasingSourcePersistence : Migration
{
    private static readonly string[] CompanyIdAccountIdColumns = ["CompanyId", "AccountId"];
    private static readonly string[] CompanyIdCodeColumns = ["CompanyId", "Code"];
    private static readonly string[] CompanyIdCreditSupplierDocumentIdColumns = ["CompanyId", "CreditSupplierDocumentId"];
    private static readonly string[] CompanyIdCurrencyCodeColumns = ["CompanyId", "CurrencyCode"];
    private static readonly string[] CompanyIdDefaultCurrencyCodeColumns = ["CompanyId", "DefaultCurrencyCode"];
    private static readonly string[] CompanyIdFingerprintColumns = ["CompanyId", "Fingerprint"];
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdOriginalSupplierDocumentIdColumns = ["CompanyId", "OriginalSupplierDocumentId"];
    private static readonly string[] CompanyIdPartyIdColumns = ["CompanyId", "PartyId"];
    private static readonly string[] CompanyIdPaymentVoucherIdColumns = ["CompanyId", "PaymentVoucherId"];
    private static readonly string[] CompanyIdPurchaseOrderIdColumns = ["CompanyId", "PurchaseOrderId"];
    private static readonly string[] CompanyIdPurchaseOrderIdGoodsReceiptIdPurchaseOrderLineIdColumns = ["CompanyId", "PurchaseOrderId", "GoodsReceiptId", "PurchaseOrderLineId"];
    private static readonly string[] CompanyIdPurchaseOrderIdIdColumns = ["CompanyId", "PurchaseOrderId", "Id"];
    private static readonly string[] CompanyIdPurchaseOrderIdLineNoColumns = ["CompanyId", "PurchaseOrderId", "LineNo"];
    private static readonly string[] CompanyIdPurchaseOrderIdPurchaseOrderLineIdColumns = ["CompanyId", "PurchaseOrderId", "PurchaseOrderLineId"];
    private static readonly string[] CompanyIdPurchaseOrderLineIdColumns = ["CompanyId", "PurchaseOrderLineId"];
    private static readonly string[] CompanyIdPurchaseRequisitionIdColumns = ["CompanyId", "PurchaseRequisitionId"];
    private static readonly string[] CompanyIdPurchaseRequisitionIdLineNoColumns = ["CompanyId", "PurchaseRequisitionId", "LineNo"];
    private static readonly string[] CompanyIdSettlementAccountIdColumns = ["CompanyId", "SettlementAccountId"];
    private static readonly string[] CompanyIdStatusRequestDateColumns = ["CompanyId", "Status", "RequestDate"];
    private static readonly string[] CompanyIdSupplierDocumentIdLineNoColumns = ["CompanyId", "SupplierDocumentId", "LineNo"];
    private static readonly string[] CompanyIdSupplierDocumentIdStatusColumns = ["CompanyId", "SupplierDocumentId", "Status"];
    private static readonly string[] CompanyIdSupplierPartyIdDueDateColumns = ["CompanyId", "SupplierPartyId", "DueDate"];
    private static readonly string[] CompanyIdSupplierPartyIdNormalizedNumberColumns = ["CompanyId", "SupplierPartyId", "NormalizedNumber"];
    private static readonly string[] CompanyIdSupplierPartyIdStatusColumns = ["CompanyId", "SupplierPartyId", "Status"];
    private static readonly string[] CompanyIdTaxCodeIdColumns = ["CompanyId", "TaxCodeId"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SupplierPurchasingProfile", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PartyId = table.Column<long>(type: "bigint", nullable: false),
                Origin = table.Column<byte>(type: "tinyint", nullable: false),
                DefaultCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                PaymentTermsNetDays = table.Column<int>(type: "int", nullable: false),
                CreditLimit = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                DefaultMatchingMode = table.Column<byte>(type: "tinyint", nullable: false),
                OverReceiptPercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                UnderReceiptPercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                PriceVariancePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierPurchasingProfile", x => x.Id);
                table.UniqueConstraint("AK_SupplierPurchasingProfile_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_SupplierPurchasingProfile_Party_CompanyId_PartyId",
                    columns: x => new { x.CompanyId, x.PartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierPurchasingProfile_Currency_CompanyId_DefaultCurrencyCode",
                    columns: x => new { x.CompanyId, x.DefaultCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_SupplierPurchasingProfile_Origin", schema: "acct", table: "SupplierPurchasingProfile", sql: "[Origin] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierPurchasingProfile_MatchingMode", schema: "acct", table: "SupplierPurchasingProfile", sql: "[DefaultMatchingMode] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierPurchasingProfile_PaymentTerms", schema: "acct", table: "SupplierPurchasingProfile", sql: "[PaymentTermsNetDays] BETWEEN 0 AND 365");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierPurchasingProfile_CreditLimit", schema: "acct", table: "SupplierPurchasingProfile", sql: "[CreditLimit] IS NULL OR [CreditLimit] >= 0");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierPurchasingProfile_Tolerances", schema: "acct", table: "SupplierPurchasingProfile", sql: "[OverReceiptPercent] BETWEEN 0 AND 100 AND [UnderReceiptPercent] BETWEEN 0 AND 100 AND [PriceVariancePercent] BETWEEN 0 AND 100");
        migrationBuilder.CreateIndex("IX_SupplierPurchasingProfile_CompanyId_PartyId", "SupplierPurchasingProfile", CompanyIdPartyIdColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_SupplierPurchasingProfile_CompanyId_DefaultCurrencyCode", "SupplierPurchasingProfile", CompanyIdDefaultCurrencyCodeColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "PurchaseRequisition", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RequisitionNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                RequestDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                RequestedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseRequisition", x => x.Id);
                table.UniqueConstraint("AK_PurchaseRequisition_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_PurchaseRequisition_CompanyId_RequisitionNo", x => new { x.CompanyId, x.RequisitionNo });
                table.ForeignKey(
                    name: "FK_PurchaseRequisition_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseRequisition_Status", schema: "acct", table: "PurchaseRequisition", sql: "[Status] IN (1,2,3,4,5,6)");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseRequisition_RequisitionNo", schema: "acct", table: "PurchaseRequisition", sql: "LEN(LTRIM(RTRIM([RequisitionNo]))) > 0");
        migrationBuilder.CreateIndex("IX_PurchaseRequisition_CompanyId_Status_RequestDate", "PurchaseRequisition", CompanyIdStatusRequestDateColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "PurchaseRequisitionLine", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PurchaseRequisitionId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                EstimatedUnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseRequisitionLine", x => x.Id);
                table.UniqueConstraint("AK_PurchaseRequisitionLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_PurchaseRequisitionLine_PurchaseRequisition_CompanyId_PurchaseRequisitionId",
                    columns: x => new { x.CompanyId, x.PurchaseRequisitionId },
                    principalSchema: "acct",
                    principalTable: "PurchaseRequisition",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PurchaseRequisitionLine_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseRequisitionLine_LineNo", schema: "acct", table: "PurchaseRequisitionLine", sql: "[LineNo] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseRequisitionLine_Quantity", schema: "acct", table: "PurchaseRequisitionLine", sql: "[Quantity] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseRequisitionLine_EstimatedUnitPrice", schema: "acct", table: "PurchaseRequisitionLine", sql: "[EstimatedUnitPrice] IS NULL OR [EstimatedUnitPrice] >= 0");
        migrationBuilder.CreateIndex("IX_PurchaseRequisitionLine_CompanyId_PurchaseRequisitionId_LineNo", "PurchaseRequisitionLine", CompanyIdPurchaseRequisitionIdLineNoColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_PurchaseRequisitionLine_CompanyId_AccountId", "PurchaseRequisitionLine", CompanyIdAccountIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "PurchaseOrder", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                OrderNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                SupplierPartyId = table.Column<long>(type: "bigint", nullable: false),
                PurchaseRequisitionId = table.Column<long>(type: "bigint", nullable: true),
                OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                ExpectedDate = table.Column<DateOnly>(type: "date", nullable: true),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                MatchingMode = table.Column<byte>(type: "tinyint", nullable: false),
                OverReceiptPercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                UnderReceiptPercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                PriceVariancePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrder", x => x.Id);
                table.UniqueConstraint("AK_PurchaseOrder_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_PurchaseOrder_CompanyId_OrderNo", x => new { x.CompanyId, x.OrderNo });
                table.ForeignKey(
                    name: "FK_PurchaseOrder_Party_CompanyId_SupplierPartyId",
                    columns: x => new { x.CompanyId, x.SupplierPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PurchaseOrder_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_PurchaseOrder_PurchaseRequisition_CompanyId_PurchaseRequisitionId",
                    columns: x => new { x.CompanyId, x.PurchaseRequisitionId },
                    principalSchema: "acct",
                    principalTable: "PurchaseRequisition",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrder_Status", schema: "acct", table: "PurchaseOrder", sql: "[Status] IN (1,2,3,4,5,6,7,8)");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrder_MatchingMode", schema: "acct", table: "PurchaseOrder", sql: "[MatchingMode] IN (2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrder_Dates", schema: "acct", table: "PurchaseOrder", sql: "[ExpectedDate] IS NULL OR [ExpectedDate] >= [OrderDate]");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrder_OrderNo", schema: "acct", table: "PurchaseOrder", sql: "LEN(LTRIM(RTRIM([OrderNo]))) > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrder_Tolerances", schema: "acct", table: "PurchaseOrder", sql: "[OverReceiptPercent] BETWEEN 0 AND 100 AND [UnderReceiptPercent] BETWEEN 0 AND 100 AND [PriceVariancePercent] BETWEEN 0 AND 100");
        migrationBuilder.CreateIndex("IX_PurchaseOrder_CompanyId_SupplierPartyId_Status", "PurchaseOrder", CompanyIdSupplierPartyIdStatusColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_PurchaseOrder_CompanyId_CurrencyCode", "PurchaseOrder", CompanyIdCurrencyCodeColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_PurchaseOrder_CompanyId_PurchaseRequisitionId", "PurchaseOrder", CompanyIdPurchaseRequisitionIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "PurchaseOrderLine", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PurchaseOrderId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: true),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                ReceivedQuantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                InvoicedQuantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PurchaseOrderLine", x => x.Id);
                table.UniqueConstraint("AK_PurchaseOrderLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_PurchaseOrderLine_CompanyId_PurchaseOrderId_Id", x => new { x.CompanyId, x.PurchaseOrderId, x.Id });
                table.ForeignKey(
                    name: "FK_PurchaseOrderLine_PurchaseOrder_CompanyId_PurchaseOrderId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderId },
                    principalSchema: "acct",
                    principalTable: "PurchaseOrder",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PurchaseOrderLine_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PurchaseOrderLine_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrderLine_LineNo", schema: "acct", table: "PurchaseOrderLine", sql: "[LineNo] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrderLine_Quantity", schema: "acct", table: "PurchaseOrderLine", sql: "[Quantity] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrderLine_UnitPrice", schema: "acct", table: "PurchaseOrderLine", sql: "[UnitPrice] >= 0");
        migrationBuilder.AddCheckConstraint(name: "CK_PurchaseOrderLine_Progress", schema: "acct", table: "PurchaseOrderLine", sql: "[ReceivedQuantity] >= 0 AND [InvoicedQuantity] >= 0");
        migrationBuilder.CreateIndex("IX_PurchaseOrderLine_CompanyId_PurchaseOrderId_LineNo", "PurchaseOrderLine", CompanyIdPurchaseOrderIdLineNoColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_PurchaseOrderLine_CompanyId_AccountId", "PurchaseOrderLine", CompanyIdAccountIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_PurchaseOrderLine_CompanyId_TaxCodeId", "PurchaseOrderLine", CompanyIdTaxCodeIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "GoodsReceipt", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ReceiptNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                PurchaseOrderId = table.Column<long>(type: "bigint", nullable: false),
                ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                ReceivedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GoodsReceipt", x => x.Id);
                table.UniqueConstraint("AK_GoodsReceipt_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_GoodsReceipt_CompanyId_PurchaseOrderId_Id", x => new { x.CompanyId, x.PurchaseOrderId, x.Id });
                table.UniqueConstraint("AK_GoodsReceipt_CompanyId_ReceiptNo", x => new { x.CompanyId, x.ReceiptNo });
                table.ForeignKey(
                    name: "FK_GoodsReceipt_PurchaseOrder_CompanyId_PurchaseOrderId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderId },
                    principalSchema: "acct",
                    principalTable: "PurchaseOrder",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_GoodsReceipt_ReceiptNo", schema: "acct", table: "GoodsReceipt", sql: "LEN(LTRIM(RTRIM([ReceiptNo]))) > 0");

        migrationBuilder.CreateTable(
            name: "GoodsReceiptLine", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                GoodsReceiptId = table.Column<long>(type: "bigint", nullable: false),
                PurchaseOrderId = table.Column<long>(type: "bigint", nullable: false),
                PurchaseOrderLineId = table.Column<long>(type: "bigint", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GoodsReceiptLine", x => x.Id);
                table.UniqueConstraint("AK_GoodsReceiptLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_GoodsReceiptLine_GoodsReceipt_CompanyId_PurchaseOrderId_GoodsReceiptId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderId, x.GoodsReceiptId },
                    principalSchema: "acct",
                    principalTable: "GoodsReceipt",
                    principalColumns: CompanyIdPurchaseOrderIdIdColumns);
                table.ForeignKey(
                    name: "FK_GoodsReceiptLine_PurchaseOrderLine_CompanyId_PurchaseOrderId_PurchaseOrderLineId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderId, x.PurchaseOrderLineId },
                    principalSchema: "acct",
                    principalTable: "PurchaseOrderLine",
                    principalColumns: CompanyIdPurchaseOrderIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_GoodsReceiptLine_Quantity", schema: "acct", table: "GoodsReceiptLine", sql: "[Quantity] > 0");
        migrationBuilder.CreateIndex("IX_GoodsReceiptLine_CompanyId_PurchaseOrderId_GoodsReceiptId_PurchaseOrderLineId", "GoodsReceiptLine", CompanyIdPurchaseOrderIdGoodsReceiptIdPurchaseOrderLineIdColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_GoodsReceiptLine_CompanyId_PurchaseOrderId_PurchaseOrderLineId", "GoodsReceiptLine", CompanyIdPurchaseOrderIdPurchaseOrderLineIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "SupplierDocument", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SupplierPartyId = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Settlement = table.Column<byte>(type: "tinyint", nullable: false),
                SupplierInvoiceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                NormalizedNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                Fingerprint = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                OriginalSupplierDocumentId = table.Column<long>(type: "bigint", nullable: true),
                PurchaseOrderId = table.Column<long>(type: "bigint", nullable: true),
                SettlementAccountId = table.Column<long>(type: "bigint", nullable: false),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                PricingBasis = table.Column<byte>(type: "tinyint", nullable: false),
                GrossAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierDocument", x => x.Id);
                table.UniqueConstraint("AK_SupplierDocument_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_SupplierDocument_Party_CompanyId_SupplierPartyId",
                    columns: x => new { x.CompanyId, x.SupplierPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocument_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocument_PurchaseOrder_CompanyId_PurchaseOrderId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderId },
                    principalSchema: "acct",
                    principalTable: "PurchaseOrder",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocument_SupplierDocument_CompanyId_OriginalSupplierDocumentId",
                    columns: x => new { x.CompanyId, x.OriginalSupplierDocumentId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocument_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocument_Account_CompanyId_SettlementAccountId",
                    columns: x => new { x.CompanyId, x.SettlementAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Kind", schema: "acct", table: "SupplierDocument", sql: "[Kind] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Settlement", schema: "acct", table: "SupplierDocument", sql: "[Settlement] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Status", schema: "acct", table: "SupplierDocument", sql: "[Status] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_PricingBasis", schema: "acct", table: "SupplierDocument", sql: "[PricingBasis] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Dates", schema: "acct", table: "SupplierDocument", sql: "[DueDate] >= [InvoiceDate]");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_GrossAmount", schema: "acct", table: "SupplierDocument", sql: "[GrossAmount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Original", schema: "acct", table: "SupplierDocument", sql: "([Kind] = 1 AND [OriginalSupplierDocumentId] IS NULL) OR ([Kind] IN (2,3) AND [OriginalSupplierDocumentId] IS NOT NULL)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_CreditNoteSettlement", schema: "acct", table: "SupplierDocument", sql: "NOT ([Kind] = 3 AND [Settlement] = 2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Posting", schema: "acct", table: "SupplierDocument", sql: "([Status] = 1 AND [JournalEntryId] IS NULL) OR ([Status] IN (2,3) AND [JournalEntryId] IS NOT NULL)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_Fingerprint", schema: "acct", table: "SupplierDocument", sql: "LEN([Fingerprint]) = 64");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocument_NormalizedNumber", schema: "acct", table: "SupplierDocument", sql: "LEN([NormalizedNumber]) > 0");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_SupplierPartyId_NormalizedNumber", "SupplierDocument", CompanyIdSupplierPartyIdNormalizedNumberColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_Fingerprint", "SupplierDocument", CompanyIdFingerprintColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_SupplierPartyId_DueDate", "SupplierDocument", CompanyIdSupplierPartyIdDueDateColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_JournalEntryId", "SupplierDocument", CompanyIdJournalEntryIdColumns, schema: "acct", unique: true, filter: "[JournalEntryId] IS NOT NULL");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_OriginalSupplierDocumentId", "SupplierDocument", CompanyIdOriginalSupplierDocumentIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_PurchaseOrderId", "SupplierDocument", CompanyIdPurchaseOrderIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_CurrencyCode", "SupplierDocument", CompanyIdCurrencyCodeColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocument_CompanyId_SettlementAccountId", "SupplierDocument", CompanyIdSettlementAccountIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "SupplierDocumentLine", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SupplierDocumentId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                PurchaseOrderLineId = table.Column<long>(type: "bigint", nullable: true),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                UnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                Amount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierDocumentLine", x => x.Id);
                table.UniqueConstraint("AK_SupplierDocumentLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_SupplierDocumentLine_SupplierDocument_CompanyId_SupplierDocumentId",
                    columns: x => new { x.CompanyId, x.SupplierDocumentId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocumentLine_PurchaseOrderLine_CompanyId_PurchaseOrderLineId",
                    columns: x => new { x.CompanyId, x.PurchaseOrderLineId },
                    principalSchema: "acct",
                    principalTable: "PurchaseOrderLine",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocumentLine_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierDocumentLine_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocumentLine_LineNo", schema: "acct", table: "SupplierDocumentLine", sql: "[LineNo] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocumentLine_Amount", schema: "acct", table: "SupplierDocumentLine", sql: "[Amount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierDocumentLine_OrderMatch", schema: "acct", table: "SupplierDocumentLine", sql: "([PurchaseOrderLineId] IS NULL AND [Quantity] IS NULL AND [UnitPrice] IS NULL) OR ([PurchaseOrderLineId] IS NOT NULL AND [Quantity] IS NOT NULL AND [UnitPrice] IS NOT NULL AND [Quantity] > 0 AND [UnitPrice] >= 0)");
        migrationBuilder.CreateIndex("IX_SupplierDocumentLine_CompanyId_SupplierDocumentId_LineNo", "SupplierDocumentLine", CompanyIdSupplierDocumentIdLineNoColumns, schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_SupplierDocumentLine_CompanyId_PurchaseOrderLineId", "SupplierDocumentLine", CompanyIdPurchaseOrderLineIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocumentLine_CompanyId_AccountId", "SupplierDocumentLine", CompanyIdAccountIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierDocumentLine_CompanyId_TaxCodeId", "SupplierDocumentLine", CompanyIdTaxCodeIdColumns, schema: "acct");

        migrationBuilder.CreateTable(
            name: "SupplierSettlementAllocation", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SupplierPartyId = table.Column<long>(type: "bigint", nullable: false),
                SupplierDocumentId = table.Column<long>(type: "bigint", nullable: false),
                SourceKind = table.Column<byte>(type: "tinyint", nullable: false),
                PaymentVoucherId = table.Column<long>(type: "bigint", nullable: true),
                CreditSupplierDocumentId = table.Column<long>(type: "bigint", nullable: true),
                Amount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                AllocationDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ReleasedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReleasedOn = table.Column<DateOnly>(type: "date", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierSettlementAllocation", x => x.Id);
                table.UniqueConstraint("AK_SupplierSettlementAllocation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_SupplierSettlementAllocation_Party_CompanyId_SupplierPartyId",
                    columns: x => new { x.CompanyId, x.SupplierPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierSettlementAllocation_SupplierDocument_CompanyId_SupplierDocumentId",
                    columns: x => new { x.CompanyId, x.SupplierDocumentId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierSettlementAllocation_SupplierDocument_CompanyId_CreditSupplierDocumentId",
                    columns: x => new { x.CompanyId, x.CreditSupplierDocumentId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SupplierSettlementAllocation_Voucher_CompanyId_PaymentVoucherId",
                    columns: x => new { x.CompanyId, x.PaymentVoucherId },
                    principalSchema: "acct",
                    principalTable: "Voucher",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_SourceKind", schema: "acct", table: "SupplierSettlementAllocation", sql: "[SourceKind] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_Status", schema: "acct", table: "SupplierSettlementAllocation", sql: "[Status] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_Amount", schema: "acct", table: "SupplierSettlementAllocation", sql: "[Amount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_Source", schema: "acct", table: "SupplierSettlementAllocation", sql: "([SourceKind] = 1 AND [PaymentVoucherId] IS NOT NULL AND [CreditSupplierDocumentId] IS NULL) OR ([SourceKind] = 2 AND [CreditSupplierDocumentId] IS NOT NULL AND [PaymentVoucherId] IS NULL)");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_NotSelf", schema: "acct", table: "SupplierSettlementAllocation", sql: "[CreditSupplierDocumentId] IS NULL OR [CreditSupplierDocumentId] <> [SupplierDocumentId]");
        migrationBuilder.AddCheckConstraint(name: "CK_SupplierSettlementAllocation_Release", schema: "acct", table: "SupplierSettlementAllocation", sql: "([Status] = 1 AND [ReleasedByUserId] IS NULL AND [ReleasedOn] IS NULL) OR ([Status] = 2 AND [ReleasedByUserId] IS NOT NULL AND [ReleasedOn] IS NOT NULL AND [ReleasedOn] >= [AllocationDate])");
        migrationBuilder.CreateIndex("IX_SupplierSettlementAllocation_CompanyId_SupplierDocumentId_Status", "SupplierSettlementAllocation", CompanyIdSupplierDocumentIdStatusColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierSettlementAllocation_CompanyId_SupplierPartyId_Status", "SupplierSettlementAllocation", CompanyIdSupplierPartyIdStatusColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierSettlementAllocation_CompanyId_PaymentVoucherId", "SupplierSettlementAllocation", CompanyIdPaymentVoucherIdColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_SupplierSettlementAllocation_CompanyId_CreditSupplierDocumentId", "SupplierSettlementAllocation", CompanyIdCreditSupplierDocumentIdColumns, schema: "acct");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "SupplierSettlementAllocation", schema: "acct");
        migrationBuilder.DropTable(name: "SupplierDocumentLine", schema: "acct");
        migrationBuilder.DropTable(name: "SupplierDocument", schema: "acct");
        migrationBuilder.DropTable(name: "GoodsReceiptLine", schema: "acct");
        migrationBuilder.DropTable(name: "GoodsReceipt", schema: "acct");
        migrationBuilder.DropTable(name: "PurchaseOrderLine", schema: "acct");
        migrationBuilder.DropTable(name: "PurchaseOrder", schema: "acct");
        migrationBuilder.DropTable(name: "PurchaseRequisitionLine", schema: "acct");
        migrationBuilder.DropTable(name: "PurchaseRequisition", schema: "acct");
        migrationBuilder.DropTable(name: "SupplierPurchasingProfile", schema: "acct");
    }
}
