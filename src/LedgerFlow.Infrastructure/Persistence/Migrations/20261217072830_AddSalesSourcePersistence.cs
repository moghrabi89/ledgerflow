using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddSalesSourcePersistence : Migration
{
    private static readonly string[] CompanyIdCodeColumns = ["CompanyId", "Code"];
    private static readonly string[] CompanyIdCurrencyCodeColumns = ["CompanyId", "CurrencyCode"];
    private static readonly string[] CompanyIdCustomerDocumentIdLineNoColumns = ["CompanyId", "CustomerDocumentId", "LineNo"];
    private static readonly string[] CompanyIdCustomerPartyIdDueDateColumns = ["CompanyId", "CustomerPartyId", "DueDate"];
    private static readonly string[] CompanyIdCustomerPartyIdNormalizedNumberColumns = ["CompanyId", "CustomerPartyId", "NormalizedNumber"];
    private static readonly string[] CompanyIdCustomerPartyIdStatusColumns = ["CompanyId", "CustomerPartyId", "Status"];
    private static readonly string[] CompanyIdDefaultCurrencyCodeColumns = ["CompanyId", "DefaultCurrencyCode"];
    private static readonly string[] CompanyIdFingerprintColumns = ["CompanyId", "Fingerprint"];
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdOriginalCustomerDocumentIdColumns = ["CompanyId", "OriginalCustomerDocumentId"];
    private static readonly string[] CompanyIdPartyIdColumns = ["CompanyId", "PartyId"];
    private static readonly string[] CompanyIdReceiptVoucherIdColumns = ["CompanyId", "ReceiptVoucherId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdRevenueAccountIdColumns = ["CompanyId", "RevenueAccountId"];
    private static readonly string[] CompanyIdSalesOrderIdColumns = ["CompanyId", "SalesOrderId"];
    private static readonly string[] CompanyIdSalesOrderIdLineNoColumns = ["CompanyId", "SalesOrderId", "LineNo"];
    private static readonly string[] CompanyIdSalesOrderLineIdColumns = ["CompanyId", "SalesOrderLineId"];
    private static readonly string[] CompanyIdSalesQuotationIdColumns = ["CompanyId", "SalesQuotationId"];
    private static readonly string[] CompanyIdSalesQuotationIdLineNoColumns = ["CompanyId", "SalesQuotationId", "LineNo"];
    private static readonly string[] CompanyIdSettlementAccountIdColumns = ["CompanyId", "SettlementAccountId"];
    private static readonly string[] CompanyIdSourceCustomerDocumentIdColumns = ["CompanyId", "SourceCustomerDocumentId"];
    private static readonly string[] CompanyIdStatusQuotationDateColumns = ["CompanyId", "Status", "QuotationDate"];
    private static readonly string[] CompanyIdTargetCustomerDocumentIdStatusColumns = ["CompanyId", "TargetCustomerDocumentId", "Status"];
    private static readonly string[] CompanyIdTaxCodeIdColumns = ["CompanyId", "TaxCodeId"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CustomerSalesProfile",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PartyId = table.Column<long>(type: "bigint", nullable: false),
                Origin = table.Column<byte>(type: "tinyint", nullable: false),
                DefaultCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                PaymentTermsNetDays = table.Column<int>(type: "int", nullable: false),
                CreditLimit = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                CreditPolicy = table.Column<byte>(type: "tinyint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CustomerSalesProfile", x => x.Id);
                table.UniqueConstraint("AK_CustomerSalesProfile_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CustomerSalesProfile_CreditLimit", "[CreditLimit] IS NULL OR [CreditLimit] >= 0");
                table.CheckConstraint("CK_CustomerSalesProfile_CreditPolicy", "[CreditPolicy] IN (1,2)");
                table.CheckConstraint("CK_CustomerSalesProfile_Origin", "[Origin] IN (1,2)");
                table.CheckConstraint("CK_CustomerSalesProfile_PaymentTerms", "[PaymentTermsNetDays] BETWEEN 0 AND 365");
                table.ForeignKey(
                    name: "FK_CustomerSalesProfile_Currency_CompanyId_DefaultCurrencyCode",
                    columns: x => new { x.CompanyId, x.DefaultCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_CustomerSalesProfile_Party_CompanyId_PartyId",
                    columns: x => new { x.CompanyId, x.PartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "SalesQuotation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                QuotationNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                CustomerPartyId = table.Column<long>(type: "bigint", nullable: false),
                QuotationDate = table.Column<DateOnly>(type: "date", nullable: false),
                ValidUntilDate = table.Column<DateOnly>(type: "date", nullable: false),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SalesQuotation", x => x.Id);
                table.UniqueConstraint("AK_SalesQuotation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_SalesQuotation_CompanyId_QuotationNo", x => new { x.CompanyId, x.QuotationNo });
                table.CheckConstraint("CK_SalesQuotation_Dates", "[ValidUntilDate] >= [QuotationDate]");
                table.CheckConstraint("CK_SalesQuotation_QuotationNo", "[QuotationNo] IS NOT NULL AND LEN(LTRIM(RTRIM([QuotationNo]))) > 0");
                table.CheckConstraint("CK_SalesQuotation_Status", "[Status] IN (1,2,3,4,5,6,7,8)");
                table.ForeignKey(
                    name: "FK_SalesQuotation_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_SalesQuotation_Party_CompanyId_CustomerPartyId",
                    columns: x => new { x.CompanyId, x.CustomerPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "SalesOrder",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                OrderNo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, collation: "Latin1_General_100_BIN2"),
                CustomerPartyId = table.Column<long>(type: "bigint", nullable: false),
                SalesQuotationId = table.Column<long>(type: "bigint", nullable: true),
                OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                RequestedDeliveryDate = table.Column<DateOnly>(type: "date", nullable: true),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SalesOrder", x => x.Id);
                table.UniqueConstraint("AK_SalesOrder_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_SalesOrder_CompanyId_OrderNo", x => new { x.CompanyId, x.OrderNo });
                table.CheckConstraint("CK_SalesOrder_Dates", "[RequestedDeliveryDate] IS NULL OR [RequestedDeliveryDate] >= [OrderDate]");
                table.CheckConstraint("CK_SalesOrder_OrderNo", "[OrderNo] IS NOT NULL AND LEN(LTRIM(RTRIM([OrderNo]))) > 0");
                table.CheckConstraint("CK_SalesOrder_Status", "[Status] IN (1,2,3,4,5,6,7,8)");
                table.ForeignKey(
                    name: "FK_SalesOrder_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_SalesOrder_Party_CompanyId_CustomerPartyId",
                    columns: x => new { x.CompanyId, x.CustomerPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SalesOrder_SalesQuotation_CompanyId_SalesQuotationId",
                    columns: x => new { x.CompanyId, x.SalesQuotationId },
                    principalSchema: "acct",
                    principalTable: "SalesQuotation",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "SalesQuotationLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SalesQuotationId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                RevenueAccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: true),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SalesQuotationLine", x => x.Id);
                table.UniqueConstraint("AK_SalesQuotationLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_SalesQuotationLine_LineNo", "[LineNo] > 0");
                table.CheckConstraint("CK_SalesQuotationLine_Quantity", "[Quantity] > 0");
                table.CheckConstraint("CK_SalesQuotationLine_UnitPrice", "[UnitPrice] >= 0");
                table.ForeignKey(
                    name: "FK_SalesQuotationLine_Account_CompanyId_RevenueAccountId",
                    columns: x => new { x.CompanyId, x.RevenueAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SalesQuotationLine_SalesQuotation_CompanyId_SalesQuotationId",
                    columns: x => new { x.CompanyId, x.SalesQuotationId },
                    principalSchema: "acct",
                    principalTable: "SalesQuotation",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SalesQuotationLine_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "CustomerDocument",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CustomerPartyId = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Settlement = table.Column<byte>(type: "tinyint", nullable: false),
                DocumentNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                NormalizedNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                Fingerprint = table.Column<string>(type: "char(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                OriginalCustomerDocumentId = table.Column<long>(type: "bigint", nullable: true),
                SalesOrderId = table.Column<long>(type: "bigint", nullable: true),
                SettlementAccountId = table.Column<long>(type: "bigint", nullable: false),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                PricingBasis = table.Column<byte>(type: "tinyint", nullable: false),
                GrossAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CustomerDocument", x => x.Id);
                table.UniqueConstraint("AK_CustomerDocument_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CustomerDocument_CreditNoteSettlement", "NOT ([Kind] IN (3,4) AND [Settlement] = 2)");
                table.CheckConstraint("CK_CustomerDocument_Dates", "[DueDate] >= [DocumentDate]");
                table.CheckConstraint("CK_CustomerDocument_Fingerprint", "[Fingerprint] IS NOT NULL AND LEN([Fingerprint]) = 64");
                table.CheckConstraint("CK_CustomerDocument_GrossAmount", "[GrossAmount] > 0");
                table.CheckConstraint("CK_CustomerDocument_Kind", "[Kind] IN (1,2,3,4,5)");
                table.CheckConstraint("CK_CustomerDocument_NormalizedNumber", "[NormalizedNumber] IS NOT NULL AND LEN([NormalizedNumber]) > 0");
                table.CheckConstraint("CK_CustomerDocument_Original", "([Kind] = 1 AND [OriginalCustomerDocumentId] IS NULL) OR ([Kind] IN (2,3,4,5) AND [OriginalCustomerDocumentId] IS NOT NULL)");
                table.CheckConstraint("CK_CustomerDocument_Posting", "([Status] = 1 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL) OR ([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL) OR ([Status] = 3 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId])");
                table.CheckConstraint("CK_CustomerDocument_PricingBasis", "[PricingBasis] IN (1,2)");
                table.CheckConstraint("CK_CustomerDocument_Settlement", "[Settlement] IN (1,2)");
                table.CheckConstraint("CK_CustomerDocument_Status", "[Status] IN (1,2,3)");
                table.ForeignKey(
                    name: "FK_CustomerDocument_Account_CompanyId_SettlementAccountId",
                    columns: x => new { x.CompanyId, x.SettlementAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CompanyIdCodeColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_CustomerDocument_CompanyId_OriginalCustomerDocumentId",
                    columns: x => new { x.CompanyId, x.OriginalCustomerDocumentId },
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_Party_CompanyId_CustomerPartyId",
                    columns: x => new { x.CompanyId, x.CustomerPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocument_SalesOrder_CompanyId_SalesOrderId",
                    columns: x => new { x.CompanyId, x.SalesOrderId },
                    principalSchema: "acct",
                    principalTable: "SalesOrder",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "SalesOrderLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SalesOrderId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                RevenueAccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: true),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                InvoicedQuantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SalesOrderLine", x => x.Id);
                table.UniqueConstraint("AK_SalesOrderLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_SalesOrderLine_CompanyId_SalesOrderId_Id", x => new { x.CompanyId, x.SalesOrderId, x.Id });
                table.CheckConstraint("CK_SalesOrderLine_LineNo", "[LineNo] > 0");
                table.CheckConstraint("CK_SalesOrderLine_Progress", "[InvoicedQuantity] >= 0 AND [InvoicedQuantity] <= [Quantity]");
                table.CheckConstraint("CK_SalesOrderLine_Quantity", "[Quantity] > 0");
                table.CheckConstraint("CK_SalesOrderLine_UnitPrice", "[UnitPrice] >= 0");
                table.ForeignKey(
                    name: "FK_SalesOrderLine_Account_CompanyId_RevenueAccountId",
                    columns: x => new { x.CompanyId, x.RevenueAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SalesOrderLine_SalesOrder_CompanyId_SalesOrderId",
                    columns: x => new { x.CompanyId, x.SalesOrderId },
                    principalSchema: "acct",
                    principalTable: "SalesOrder",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_SalesOrderLine_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "CustomerSettlementAllocation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CustomerPartyId = table.Column<long>(type: "bigint", nullable: false),
                TargetCustomerDocumentId = table.Column<long>(type: "bigint", nullable: false),
                SourceKind = table.Column<byte>(type: "tinyint", nullable: false),
                ReceiptVoucherId = table.Column<long>(type: "bigint", nullable: true),
                SourceCustomerDocumentId = table.Column<long>(type: "bigint", nullable: true),
                Amount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                AllocationDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ReleasedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReleasedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CustomerSettlementAllocation", x => x.Id);
                table.UniqueConstraint("AK_CustomerSettlementAllocation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CustomerSettlementAllocation_Amount", "[Amount] > 0");
                table.CheckConstraint("CK_CustomerSettlementAllocation_NotSelf", "[SourceCustomerDocumentId] IS NULL OR [SourceCustomerDocumentId] <> [TargetCustomerDocumentId]");
                table.CheckConstraint("CK_CustomerSettlementAllocation_Release", "([Status] = 1 AND [ReleasedAtUtc] IS NULL AND [ReleasedByUserId] IS NULL) OR ([Status] = 2 AND [ReleasedAtUtc] IS NOT NULL AND [ReleasedByUserId] IS NOT NULL)");
                table.CheckConstraint("CK_CustomerSettlementAllocation_Source", "([SourceKind] IN (1,4) AND [ReceiptVoucherId] IS NOT NULL AND [SourceCustomerDocumentId] IS NULL) OR ([SourceKind] IN (2,3) AND [SourceCustomerDocumentId] IS NOT NULL AND [ReceiptVoucherId] IS NULL)");
                table.CheckConstraint("CK_CustomerSettlementAllocation_SourceKind", "[SourceKind] IN (1,2,3,4)");
                table.CheckConstraint("CK_CustomerSettlementAllocation_Status", "[Status] IN (1,2)");
                table.ForeignKey(
                    name: "FK_CustomerSettlementAllocation_CustomerDocument_CompanyId_SourceCustomerDocumentId",
                    columns: x => new { x.CompanyId, x.SourceCustomerDocumentId },
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerSettlementAllocation_CustomerDocument_CompanyId_TargetCustomerDocumentId",
                    columns: x => new { x.CompanyId, x.TargetCustomerDocumentId },
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerSettlementAllocation_Party_CompanyId_CustomerPartyId",
                    columns: x => new { x.CompanyId, x.CustomerPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerSettlementAllocation_Voucher_CompanyId_ReceiptVoucherId",
                    columns: x => new { x.CompanyId, x.ReceiptVoucherId },
                    principalSchema: "acct",
                    principalTable: "Voucher",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "CustomerDocumentLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CustomerDocumentId = table.Column<long>(type: "bigint", nullable: false),
                LineNo = table.Column<int>(type: "int", nullable: false),
                SalesOrderLineId = table.Column<long>(type: "bigint", nullable: true),
                RevenueAccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: false),
                Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                UnitPrice = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: true),
                Amount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CustomerDocumentLine", x => x.Id);
                table.UniqueConstraint("AK_CustomerDocumentLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CustomerDocumentLine_Amount", "[Amount] > 0");
                table.CheckConstraint("CK_CustomerDocumentLine_LineNo", "[LineNo] > 0");
                table.CheckConstraint("CK_CustomerDocumentLine_OrderMatch", "([SalesOrderLineId] IS NULL AND [Quantity] IS NULL AND [UnitPrice] IS NULL) OR ([SalesOrderLineId] IS NOT NULL AND [Quantity] IS NOT NULL AND [UnitPrice] IS NOT NULL AND [Quantity] > 0 AND [UnitPrice] >= 0)");
                table.ForeignKey(
                    name: "FK_CustomerDocumentLine_Account_CompanyId_RevenueAccountId",
                    columns: x => new { x.CompanyId, x.RevenueAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocumentLine_CustomerDocument_CompanyId_CustomerDocumentId",
                    columns: x => new { x.CompanyId, x.CustomerDocumentId },
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocumentLine_SalesOrderLine_CompanyId_SalesOrderLineId",
                    columns: x => new { x.CompanyId, x.SalesOrderLineId },
                    principalSchema: "acct",
                    principalTable: "SalesOrderLine",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CustomerDocumentLine_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_CurrencyCode",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdCurrencyCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_DueDate",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdCustomerPartyIdDueDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_NormalizedNumber",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdCustomerPartyIdNormalizedNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdFingerprintColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_JournalEntryId",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdJournalEntryIdColumns,
            unique: true,
            filter: "[JournalEntryId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_OriginalCustomerDocumentId",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdOriginalCustomerDocumentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdReversalJournalEntryIdColumns,
            unique: true,
            filter: "[ReversalJournalEntryId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_SalesOrderId",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdSalesOrderIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_SettlementAccountId",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyIdSettlementAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocumentLine_CompanyId_CustomerDocumentId_LineNo",
            schema: "acct",
            table: "CustomerDocumentLine",
            columns: CompanyIdCustomerDocumentIdLineNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocumentLine_CompanyId_RevenueAccountId",
            schema: "acct",
            table: "CustomerDocumentLine",
            columns: CompanyIdRevenueAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocumentLine_CompanyId_SalesOrderLineId",
            schema: "acct",
            table: "CustomerDocumentLine",
            columns: CompanyIdSalesOrderLineIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocumentLine_CompanyId_TaxCodeId",
            schema: "acct",
            table: "CustomerDocumentLine",
            columns: CompanyIdTaxCodeIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSalesProfile_CompanyId_DefaultCurrencyCode",
            schema: "acct",
            table: "CustomerSalesProfile",
            columns: CompanyIdDefaultCurrencyCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSalesProfile_CompanyId_PartyId",
            schema: "acct",
            table: "CustomerSalesProfile",
            columns: CompanyIdPartyIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSettlementAllocation_CompanyId_CustomerPartyId_Status",
            schema: "acct",
            table: "CustomerSettlementAllocation",
            columns: CompanyIdCustomerPartyIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSettlementAllocation_CompanyId_ReceiptVoucherId",
            schema: "acct",
            table: "CustomerSettlementAllocation",
            columns: CompanyIdReceiptVoucherIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSettlementAllocation_CompanyId_SourceCustomerDocumentId",
            schema: "acct",
            table: "CustomerSettlementAllocation",
            columns: CompanyIdSourceCustomerDocumentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerSettlementAllocation_CompanyId_TargetCustomerDocumentId_Status",
            schema: "acct",
            table: "CustomerSettlementAllocation",
            columns: CompanyIdTargetCustomerDocumentIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrder_CompanyId_CurrencyCode",
            schema: "acct",
            table: "SalesOrder",
            columns: CompanyIdCurrencyCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrder_CompanyId_CustomerPartyId_Status",
            schema: "acct",
            table: "SalesOrder",
            columns: CompanyIdCustomerPartyIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrder_CompanyId_SalesQuotationId",
            schema: "acct",
            table: "SalesOrder",
            columns: CompanyIdSalesQuotationIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrderLine_CompanyId_RevenueAccountId",
            schema: "acct",
            table: "SalesOrderLine",
            columns: CompanyIdRevenueAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrderLine_CompanyId_SalesOrderId_LineNo",
            schema: "acct",
            table: "SalesOrderLine",
            columns: CompanyIdSalesOrderIdLineNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SalesOrderLine_CompanyId_TaxCodeId",
            schema: "acct",
            table: "SalesOrderLine",
            columns: CompanyIdTaxCodeIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotation_CompanyId_CurrencyCode",
            schema: "acct",
            table: "SalesQuotation",
            columns: CompanyIdCurrencyCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotation_CompanyId_CustomerPartyId_Status",
            schema: "acct",
            table: "SalesQuotation",
            columns: CompanyIdCustomerPartyIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotation_CompanyId_Status_QuotationDate",
            schema: "acct",
            table: "SalesQuotation",
            columns: CompanyIdStatusQuotationDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotationLine_CompanyId_RevenueAccountId",
            schema: "acct",
            table: "SalesQuotationLine",
            columns: CompanyIdRevenueAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotationLine_CompanyId_SalesQuotationId_LineNo",
            schema: "acct",
            table: "SalesQuotationLine",
            columns: CompanyIdSalesQuotationIdLineNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SalesQuotationLine_CompanyId_TaxCodeId",
            schema: "acct",
            table: "SalesQuotationLine",
            columns: CompanyIdTaxCodeIdColumns);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CustomerDocument_ImmutablePosted]
            ON [acct].[CustomerDocument]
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
                        THROW 51010, 'acct.CustomerDocument posted or reversed records cannot be deleted.', 1;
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
                          OR i.[CustomerPartyId] <> d.[CustomerPartyId]
                          OR i.[Kind] <> d.[Kind]
                          OR i.[Settlement] <> d.[Settlement]
                          OR i.[DocumentNumber] <> d.[DocumentNumber]
                          OR i.[NormalizedNumber] <> d.[NormalizedNumber]
                          OR i.[Fingerprint] <> d.[Fingerprint]
                          OR i.[DocumentDate] <> d.[DocumentDate]
                          OR i.[DueDate] <> d.[DueDate]
                          OR (i.[OriginalCustomerDocumentId] <> d.[OriginalCustomerDocumentId] OR (i.[OriginalCustomerDocumentId] IS NULL AND d.[OriginalCustomerDocumentId] IS NOT NULL) OR (i.[OriginalCustomerDocumentId] IS NOT NULL AND d.[OriginalCustomerDocumentId] IS NULL))
                          OR (i.[SalesOrderId] <> d.[SalesOrderId] OR (i.[SalesOrderId] IS NULL AND d.[SalesOrderId] IS NOT NULL) OR (i.[SalesOrderId] IS NOT NULL AND d.[SalesOrderId] IS NULL))
                          OR i.[SettlementAccountId] <> d.[SettlementAccountId]
                          OR i.[CurrencyCode] <> d.[CurrencyCode]
                          OR i.[PricingBasis] <> d.[PricingBasis]
                          OR i.[GrossAmount] <> d.[GrossAmount]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51010, 'acct.CustomerDocument posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CustomerDocumentLine_ImmutablePosted]
            ON [acct].[CustomerDocumentLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = d.[CompanyId]
                       AND cd.[Id] = d.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = i.[CompanyId]
                       AND cd.[Id] = i.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                BEGIN
                    THROW 51011, 'acct.CustomerDocumentLine records belonging to a posted or reversed customer document are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_CustomerDocumentLine_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_CustomerDocument_ImmutablePosted];
            """);

        migrationBuilder.DropTable(
            name: "CustomerDocumentLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "CustomerSalesProfile",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "CustomerSettlementAllocation",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "SalesQuotationLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "SalesOrderLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "CustomerDocument",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "SalesOrder",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "SalesQuotation",
            schema: "acct");
    }
}
