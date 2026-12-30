using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAdvancedIfrsExtensionsPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAccumulatedImpairmentAccountIdColumns = ["CompanyId", "AccumulatedImpairmentAccountId"];
    private static readonly string[] CompanyIdRevaluationGainLossAccountIdColumns = ["CompanyId", "RevaluationGainLossAccountId"];
    private static readonly string[] CompanyIdRevaluationSurplusAccountIdColumns = ["CompanyId", "RevaluationSurplusAccountId"];
    private static readonly string[] CompanyIdCancelledByUserIdColumns = ["CompanyId", "CancelledByUserId"];
    private static readonly string[] CompanyIdCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdCustomerDocumentIdColumns = ["CompanyId", "CustomerDocumentId"];
    private static readonly string[] CompanyIdCustomerPartyIdStatusColumns = ["CompanyId", "CustomerPartyId", "Status"];
    private static readonly string[] CompanyIdDeferredRevenueAccountIdColumns = ["CompanyId", "DeferredRevenueAccountId"];
    private static readonly string[] CompanyIdRevenueAccountIdColumns = ["CompanyId", "RevenueAccountId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdContractNoColumns = ["CompanyId", "ContractNo"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdRecognizedByUserIdColumns = ["CompanyId", "RecognizedByUserId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdStatusRecognitionDateColumns = ["CompanyId", "Status", "RecognitionDate"];
    private static readonly string[] CompanyIdDeferredRevenueContractIdSequenceNoColumns = ["CompanyId", "DeferredRevenueContractId", "SequenceNo"];
    private static readonly string[] CompanyIdFixedAssetIdRevaluationDateColumns = ["CompanyId", "FixedAssetId", "RevaluationDate"];
    private static readonly string[] CompanyIdRevaluationPnlAccountIdColumns = ["CompanyId", "RevaluationPnlAccountId"];
    private static readonly string[] CompanyIdReversedByUserIdColumns = ["CompanyId", "ReversedByUserId"];
    private static readonly string[] CompanyIdRevaluationNoColumns = ["CompanyId", "RevaluationNo"];
    private static readonly string[] CompanyIdContraInventoryAccountIdColumns = ["CompanyId", "ContraInventoryAccountId"];
    private static readonly string[] CompanyIdExpenseOrRecoveryAccountIdColumns = ["CompanyId", "ExpenseOrRecoveryAccountId"];
    private static readonly string[] CompanyIdInventoryItemIdWarehouseIdAdjustmentDateColumns = ["CompanyId", "InventoryItemId", "WarehouseId", "AdjustmentDate"];
    private static readonly string[] CompanyIdAdjustmentNoColumns = ["CompanyId", "AdjustmentNo"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine");

        migrationBuilder.AddColumn<long>(
            name: "AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "CumulativeImpairment",
            schema: "acct",
            table: "FixedAsset",
            type: "decimal(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "CumulativeRevaluationSurplus",
            schema: "acct",
            table: "FixedAsset",
            type: "decimal(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "PriorRevaluationLossInPnl",
            schema: "acct",
            table: "FixedAsset",
            type: "decimal(18,4)",
            precision: 18,
            scale: 4,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.CreateTable(
            name: "DeferredRevenueContract",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ContractNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CustomerPartyId = table.Column<long>(type: "bigint", nullable: false),
                CustomerDocumentId = table.Column<long>(type: "bigint", nullable: true),
                DeferredRevenueAccountId = table.Column<long>(type: "bigint", nullable: false),
                RevenueAccountId = table.Column<long>(type: "bigint", nullable: false),
                RecognitionMethod = table.Column<byte>(type: "tinyint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                TotalAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                RecognizedAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CancelledByUserId = table.Column<long>(type: "bigint", nullable: true),
                CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeferredRevenueContract", x => x.Id);
                table.UniqueConstraint("AK_DeferredRevenueContract_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_DeferredRevenueContract_Amounts", "[TotalAmount] > 0 AND [RecognizedAmount] >= 0 AND [RecognizedAmount] <= [TotalAmount]");
                table.CheckConstraint("CK_DeferredRevenueContract_Dates", "[EndDate] >= [StartDate]");
                table.CheckConstraint("CK_DeferredRevenueContract_Lifecycle", "([Status] IN (1, 2) AND [CancelledByUserId] IS NULL AND [CancelledAtUtc] IS NULL) OR ([Status] = 3 AND [CancelledByUserId] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_DeferredRevenueContract_Method", "[RecognitionMethod] IN (1, 2, 3)");
                table.CheckConstraint("CK_DeferredRevenueContract_Status", "[Status] IN (1, 2, 3)");
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_Account_CompanyId_DeferredRevenueAccountId",
                    columns: x => new { x.CompanyId, x.DeferredRevenueAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_Account_CompanyId_RevenueAccountId",
                    columns: x => new { x.CompanyId, x.RevenueAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_CustomerDocument_CompanyId_CustomerDocumentId",
                    columns: x => new { x.CompanyId, x.CustomerDocumentId },
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_Party_CompanyId_CustomerPartyId",
                    columns: x => new { x.CompanyId, x.CustomerPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_User_CompanyId_CancelledByUserId",
                    columns: x => new { x.CompanyId, x.CancelledByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueContract_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetRevaluation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FixedAssetId = table.Column<long>(type: "bigint", nullable: false),
                RevaluationNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                RevaluationDate = table.Column<DateOnly>(type: "date", nullable: false),
                PreviousCarryingAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                FairValue = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                OciDelta = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                PnlDelta = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                NewRevaluationSurplus = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                RevaluationSurplusAccountId = table.Column<long>(type: "bigint", nullable: false),
                RevaluationPnlAccountId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetRevaluation", x => x.Id);
                table.UniqueConstraint("AK_FixedAssetRevaluation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAssetRevaluation_Amounts", "[PreviousCarryingAmount] >= 0 AND [FairValue] >= 0 AND [NewRevaluationSurplus] >= 0");
                table.CheckConstraint("CK_FixedAssetRevaluation_Lifecycle", "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR ([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_FixedAssetRevaluation_Status", "[Status] IN (1, 2)");
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_Account_CompanyId_RevaluationPnlAccountId",
                    columns: x => new { x.CompanyId, x.RevaluationPnlAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_Account_CompanyId_RevaluationSurplusAccountId",
                    columns: x => new { x.CompanyId, x.RevaluationSurplusAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_FixedAsset_CompanyId_FixedAssetId",
                    columns: x => new { x.CompanyId, x.FixedAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_FixedAssetRevaluation_User_CompanyId_ReversedByUserId",
                    columns: x => new { x.CompanyId, x.ReversedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "InventoryNrvAdjustment",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                InventoryItemId = table.Column<long>(type: "bigint", nullable: false),
                WarehouseId = table.Column<long>(type: "bigint", nullable: false),
                AdjustmentNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                AdjustmentDate = table.Column<DateOnly>(type: "date", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                QuantityOnHand = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                HistoricalUnitCost = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                NetRealizableValuePerUnit = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                AdjustmentAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                CumulativeWriteDownAfter = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                ContraInventoryAccountId = table.Column<long>(type: "bigint", nullable: false),
                ExpenseOrRecoveryAccountId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryNrvAdjustment", x => x.Id);
                table.UniqueConstraint("AK_InventoryNrvAdjustment_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_InventoryNrvAdjustment_Amounts", "[QuantityOnHand] > 0 AND [HistoricalUnitCost] >= 0 AND [NetRealizableValuePerUnit] >= 0 AND [AdjustmentAmount] > 0 AND [CumulativeWriteDownAfter] >= 0");
                table.CheckConstraint("CK_InventoryNrvAdjustment_Kind", "[Kind] IN (1, 2)");
                table.CheckConstraint("CK_InventoryNrvAdjustment_Lifecycle", "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR ([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_InventoryNrvAdjustment_Status", "[Status] IN (1, 2)");
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_Account_CompanyId_ContraInventoryAccountId",
                    columns: x => new { x.CompanyId, x.ContraInventoryAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_Account_CompanyId_ExpenseOrRecoveryAccountId",
                    columns: x => new { x.CompanyId, x.ExpenseOrRecoveryAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_InventoryItem_InventoryItemId",
                    column: x => x.InventoryItemId,
                    principalSchema: "acct",
                    principalTable: "InventoryItem",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_User_CompanyId_ReversedByUserId",
                    columns: x => new { x.CompanyId, x.ReversedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_InventoryNrvAdjustment_Warehouse_WarehouseId",
                    column: x => x.WarehouseId,
                    principalSchema: "acct",
                    principalTable: "Warehouse",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "DeferredRevenueScheduleLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DeferredRevenueContractId = table.Column<long>(type: "bigint", nullable: false),
                SequenceNo = table.Column<int>(type: "int", nullable: false),
                PeriodStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                PeriodEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                RecognitionDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                RecognizedByUserId = table.Column<long>(type: "bigint", nullable: true),
                RecognizedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeferredRevenueScheduleLine", x => x.Id);
                table.UniqueConstraint("AK_DeferredRevenueScheduleLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_DeferredRevenueScheduleLine_Amount", "[Amount] > 0");
                table.CheckConstraint("CK_DeferredRevenueScheduleLine_Dates", "[PeriodEndDate] >= [PeriodStartDate]");
                table.CheckConstraint("CK_DeferredRevenueScheduleLine_Lifecycle", "([Status] IN (1, 4) AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [RecognizedByUserId] IS NULL AND [RecognizedAtUtc] IS NULL) OR ([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [RecognizedByUserId] IS NOT NULL AND [RecognizedAtUtc] IS NOT NULL) OR ([Status] = 3 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [RecognizedByUserId] IS NOT NULL AND [RecognizedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_DeferredRevenueScheduleLine_Sequence", "[SequenceNo] > 0");
                table.CheckConstraint("CK_DeferredRevenueScheduleLine_Status", "[Status] IN (1, 2, 3, 4)");
                table.ForeignKey(
                    name: "FK_DeferredRevenueScheduleLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_DeferredRevenueScheduleLine_DeferredRevenueContract_CompanyId_DeferredRevenueContractId",
                    columns: x => new { x.CompanyId, x.DeferredRevenueContractId },
                    principalSchema: "acct",
                    principalTable: "DeferredRevenueContract",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueScheduleLine_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueScheduleLine_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_DeferredRevenueScheduleLine_User_CompanyId_RecognizedByUserId",
                    columns: x => new { x.CompanyId, x.RecognizedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine",
            sql: "[ExposureKind] IN (1,2,3,4)");

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdAccumulatedImpairmentAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdRevaluationGainLossAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdRevaluationSurplusAccountIdColumns);

        migrationBuilder.AddCheckConstraint(
            name: "CK_FixedAsset_AdvancedIfrsBalances",
            schema: "acct",
            table: "FixedAsset",
            sql: "[CumulativeRevaluationSurplus] >= 0 AND [PriorRevaluationLossInPnl] >= 0 AND [CumulativeImpairment] >= 0");

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_CancelledByUserId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdCancelledByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_CustomerDocumentId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdCustomerDocumentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_CustomerPartyId_Status",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdCustomerPartyIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_DeferredRevenueAccountId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdDeferredRevenueAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueContract_CompanyId_RevenueAccountId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdRevenueAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_DeferredRevenueContract_Company_CommandId",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_DeferredRevenueContract_Company_ContractNo",
            schema: "acct",
            table: "DeferredRevenueContract",
            columns: CompanyIdContractNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueScheduleLine_CompanyId_JournalEntryId",
            schema: "acct",
            table: "DeferredRevenueScheduleLine",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueScheduleLine_CompanyId_RecognizedByUserId",
            schema: "acct",
            table: "DeferredRevenueScheduleLine",
            columns: CompanyIdRecognizedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueScheduleLine_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "DeferredRevenueScheduleLine",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeferredRevenueScheduleLine_CompanyId_Status_RecognitionDate",
            schema: "acct",
            table: "DeferredRevenueScheduleLine",
            columns: CompanyIdStatusRecognitionDateColumns);

        migrationBuilder.CreateIndex(
            name: "UX_DeferredRevenueScheduleLine_Company_Contract_Seq",
            schema: "acct",
            table: "DeferredRevenueScheduleLine",
            columns: CompanyIdDeferredRevenueContractIdSequenceNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_FixedAssetId_RevaluationDate",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdFixedAssetIdRevaluationDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_JournalEntryId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_RevaluationPnlAccountId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdRevaluationPnlAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdRevaluationSurplusAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetRevaluation_CompanyId_ReversedByUserId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdReversedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_FixedAssetRevaluation_Company_CommandId",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_FixedAssetRevaluation_Company_RevaluationNo",
            schema: "acct",
            table: "FixedAssetRevaluation",
            columns: CompanyIdRevaluationNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_ContraInventoryAccountId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdContraInventoryAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_ExpenseOrRecoveryAccountId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdExpenseOrRecoveryAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_InventoryItemId_WarehouseId_AdjustmentDate",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdInventoryItemIdWarehouseIdAdjustmentDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_JournalEntryId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_CompanyId_ReversedByUserId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdReversedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_InventoryItemId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            column: "InventoryItemId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryNrvAdjustment_WarehouseId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            column: "WarehouseId");

        migrationBuilder.CreateIndex(
            name: "UX_InventoryNrvAdjustment_Company_AdjustmentNo",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdAdjustmentNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_InventoryNrvAdjustment_Company_CommandId",
            schema: "acct",
            table: "InventoryNrvAdjustment",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdAccumulatedImpairmentAccountIdColumns,
            principalSchema: "acct",
            principalTable: "Account",
            principalColumns: CompanyIdIdColumns,
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdRevaluationGainLossAccountIdColumns,
            principalSchema: "acct",
            principalTable: "Account",
            principalColumns: CompanyIdIdColumns,
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdRevaluationSurplusAccountIdColumns,
            principalSchema: "acct",
            principalTable: "Account",
            principalColumns: CompanyIdIdColumns,
            onDelete: ReferentialAction.Restrict);

        // 51081: acct.InventoryNrvAdjustment
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_InventoryNrvAdjustment_ImmutablePosted]
            ON [acct].[InventoryNrvAdjustment]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51081, 'acct.InventoryNrvAdjustment records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] = 2
                        AND i.[ReversalJournalEntryId] IS NOT NULL
                        AND i.[ReversedByUserId] IS NOT NULL
                        AND i.[ReversedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[InventoryItemId] = i.[InventoryItemId]
                        AND d.[WarehouseId] = i.[WarehouseId]
                        AND d.[AdjustmentNo] = i.[AdjustmentNo]
                        AND d.[AdjustmentDate] = i.[AdjustmentDate]
                        AND d.[Kind] = i.[Kind]
                        AND d.[QuantityOnHand] = i.[QuantityOnHand]
                        AND d.[HistoricalUnitCost] = i.[HistoricalUnitCost]
                        AND d.[NetRealizableValuePerUnit] = i.[NetRealizableValuePerUnit]
                        AND d.[AdjustmentAmount] = i.[AdjustmentAmount]
                        AND d.[CumulativeWriteDownAfter] = i.[CumulativeWriteDownAfter]
                        AND d.[ContraInventoryAccountId] = i.[ContraInventoryAccountId]
                        AND d.[ExpenseOrRecoveryAccountId] = i.[ExpenseOrRecoveryAccountId]
                        AND d.[JournalEntryId] = i.[JournalEntryId]
                        AND d.[CommandId] = i.[CommandId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51081, 'acct.InventoryNrvAdjustment posted records are immutable except for governed Posted -> Reversed transitions.', 1;
                END;
            END;
            """);

        // 51082: acct.FixedAssetRevaluation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetRevaluation_ImmutablePosted]
            ON [acct].[FixedAssetRevaluation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51082, 'acct.FixedAssetRevaluation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] = 2
                        AND i.[ReversalJournalEntryId] IS NOT NULL
                        AND i.[ReversedByUserId] IS NOT NULL
                        AND i.[ReversedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[FixedAssetId] = i.[FixedAssetId]
                        AND d.[RevaluationNo] = i.[RevaluationNo]
                        AND d.[RevaluationDate] = i.[RevaluationDate]
                        AND d.[PreviousCarryingAmount] = i.[PreviousCarryingAmount]
                        AND d.[FairValue] = i.[FairValue]
                        AND d.[OciDelta] = i.[OciDelta]
                        AND d.[PnlDelta] = i.[PnlDelta]
                        AND d.[NewRevaluationSurplus] = i.[NewRevaluationSurplus]
                        AND d.[RevaluationSurplusAccountId] = i.[RevaluationSurplusAccountId]
                        AND d.[RevaluationPnlAccountId] = i.[RevaluationPnlAccountId]
                        AND d.[JournalEntryId] = i.[JournalEntryId]
                        AND d.[CommandId] = i.[CommandId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51082, 'acct.FixedAssetRevaluation posted records are immutable except for governed Posted -> Reversed transitions.', 1;
                END;
            END;
            """);

        // 51083: acct.DeferredRevenueContract
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_DeferredRevenueContract_ImmutableFinalized]
            ON [acct].[DeferredRevenueContract]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51083, 'acct.DeferredRevenueContract records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] IN (1, 2, 3)
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[ContractNo] = i.[ContractNo]
                        AND d.[CustomerPartyId] = i.[CustomerPartyId]
                        AND ISNULL(d.[CustomerDocumentId], -1) = ISNULL(i.[CustomerDocumentId], -1)
                        AND d.[DeferredRevenueAccountId] = i.[DeferredRevenueAccountId]
                        AND d.[RevenueAccountId] = i.[RevenueAccountId]
                        AND d.[RecognitionMethod] = i.[RecognitionMethod]
                        AND d.[StartDate] = i.[StartDate]
                        AND d.[EndDate] = i.[EndDate]
                        AND d.[TotalAmount] = i.[TotalAmount]
                        AND d.[CommandId] = i.[CommandId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        AND i.[RecognizedAmount] >= d.[RecognizedAmount]
                        AND i.[RecognizedAmount] <= i.[TotalAmount]
                    )
                )
                BEGIN
                    THROW 51083, 'acct.DeferredRevenueContract finalized records are immutable and contract terms cannot be altered.', 1;
                END;
            END;
            """);

        // 51084: acct.DeferredRevenueScheduleLine
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_DeferredRevenueScheduleLine_ImmutableRecognized]
            ON [acct].[DeferredRevenueScheduleLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51084, 'acct.DeferredRevenueScheduleLine records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[CompanyId] = i.[CompanyId]
                        AND d.[DeferredRevenueContractId] = i.[DeferredRevenueContractId]
                        AND d.[SequenceNo] = i.[SequenceNo]
                        AND d.[PeriodStartDate] = i.[PeriodStartDate]
                        AND d.[PeriodEndDate] = i.[PeriodEndDate]
                        AND d.[RecognitionDate] = i.[RecognitionDate]
                        AND d.[Amount] = i.[Amount]
                        AND (
                            (d.[Status] = 1 AND i.[Status] = 2 AND i.[JournalEntryId] IS NOT NULL AND i.[RecognizedByUserId] IS NOT NULL AND i.[RecognizedAtUtc] IS NOT NULL)
                            OR (d.[Status] = 1 AND i.[Status] = 4)
                            OR (d.[Status] = 2 AND i.[Status] = 3 AND i.[ReversalJournalEntryId] IS NOT NULL)
                        )
                    )
                )
                BEGIN
                    THROW 51084, 'acct.DeferredRevenueScheduleLine finalized rows are immutable except for governed lifecycle transitions.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_DeferredRevenueScheduleLine_ImmutableRecognized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_DeferredRevenueContract_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetRevaluation_ImmutablePosted];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_InventoryNrvAdjustment_ImmutablePosted];");

        migrationBuilder.DropForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropForeignKey(
            name: "FK_FixedAssetCategory_Account_CompanyId_RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropTable(
            name: "DeferredRevenueScheduleLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetRevaluation",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "InventoryNrvAdjustment",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "DeferredRevenueContract",
            schema: "acct");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine");

        migrationBuilder.DropIndex(
            name: "IX_FixedAssetCategory_CompanyId_AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropIndex(
            name: "IX_FixedAssetCategory_CompanyId_RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropIndex(
            name: "IX_FixedAssetCategory_CompanyId_RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FixedAsset_AdvancedIfrsBalances",
            schema: "acct",
            table: "FixedAsset");

        migrationBuilder.DropColumn(
            name: "AccumulatedImpairmentAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropColumn(
            name: "RevaluationGainLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropColumn(
            name: "RevaluationSurplusAccountId",
            schema: "acct",
            table: "FixedAssetCategory");

        migrationBuilder.DropColumn(
            name: "CumulativeImpairment",
            schema: "acct",
            table: "FixedAsset");

        migrationBuilder.DropColumn(
            name: "CumulativeRevaluationSurplus",
            schema: "acct",
            table: "FixedAsset");

        migrationBuilder.DropColumn(
            name: "PriorRevaluationLossInPnl",
            schema: "acct",
            table: "FixedAsset");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine",
            sql: "[ExposureKind] IN (1,2,3)");
    }
}
