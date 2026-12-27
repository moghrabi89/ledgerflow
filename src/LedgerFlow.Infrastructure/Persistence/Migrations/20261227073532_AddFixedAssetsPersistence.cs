using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFixedAssetsPersistence : Migration
{
    private static readonly string[] CompanyIdAccountingPeriodIdColumns = ["CompanyId", "AccountingPeriodId"];
    private static readonly string[] CompanyIdAccumulatedDepreciationAccountIdColumns = ["CompanyId", "AccumulatedDepreciationAccountId"];
    private static readonly string[] CompanyIdAcquisitionJournalEntryIdColumns = ["CompanyId", "AcquisitionJournalEntryId"];
    private static readonly string[] CompanyIdAssetCodeColumns = ["CompanyId", "AssetCode"];
    private static readonly string[] CompanyIdAssetCostAccountIdColumns = ["CompanyId", "AssetCostAccountId"];
    private static readonly string[] CompanyIdBranchIdColumns = ["CompanyId", "BranchId"];
    private static readonly string[] CompanyIdCategoryIdStatusColumns = ["CompanyId", "CategoryId", "Status"];
    private static readonly string[] CompanyIdCodeColumns = ["CompanyId", "Code"];
    private static readonly string[] CompanyIdCostCenterIdColumns = ["CompanyId", "CostCenterId"];
    private static readonly string[] CompanyIdDepartmentIdColumns = ["CompanyId", "DepartmentId"];
    private static readonly string[] CompanyIdDepreciationExpenseAccountIdColumns = ["CompanyId", "DepreciationExpenseAccountId"];
    private static readonly string[] CompanyIdDepreciationRunIdFixedAssetIdColumns = ["CompanyId", "DepreciationRunId", "FixedAssetId"];
    private static readonly string[] CompanyIdDisposalGainAccountIdColumns = ["CompanyId", "DisposalGainAccountId"];
    private static readonly string[] CompanyIdDisposalLossAccountIdColumns = ["CompanyId", "DisposalLossAccountId"];
    private static readonly string[] CompanyIdDisposalNumberColumns = ["CompanyId", "DisposalNumber"];
    private static readonly string[] CompanyIdFixedAssetIdColumns = ["CompanyId", "FixedAssetId"];
    private static readonly string[] CompanyIdFixedAssetIdDisposalDateColumns = ["CompanyId", "FixedAssetId", "DisposalDate"];
    private static readonly string[] CompanyIdFixedAssetIdImpairmentDateColumns = ["CompanyId", "FixedAssetId", "ImpairmentDate"];
    private static readonly string[] CompanyIdFixedAssetIdTransferDateColumns = ["CompanyId", "FixedAssetId", "TransferDate"];
    private static readonly string[] CompanyIdFromBranchIdColumns = ["CompanyId", "FromBranchId"];
    private static readonly string[] CompanyIdFromCostCenterIdColumns = ["CompanyId", "FromCostCenterId"];
    private static readonly string[] CompanyIdFromDepartmentIdColumns = ["CompanyId", "FromDepartmentId"];
    private static readonly string[] CompanyIdFromProjectIdColumns = ["CompanyId", "FromProjectId"];
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdImpairmentLossAccountIdColumns = ["CompanyId", "ImpairmentLossAccountId"];
    private static readonly string[] CompanyIdImpairmentNumberColumns = ["CompanyId", "ImpairmentNumber"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdLastDepreciationPeriodIdColumns = ["CompanyId", "LastDepreciationPeriodId"];
    private static readonly string[] CompanyIdParentAssetIdColumns = ["CompanyId", "ParentAssetId"];
    private static readonly string[] CompanyIdProceedsAccountIdColumns = ["CompanyId", "ProceedsAccountId"];
    private static readonly string[] CompanyIdProjectIdColumns = ["CompanyId", "ProjectId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdRunNumberColumns = ["CompanyId", "RunNumber"];
    private static readonly string[] CompanyIdSupplierDocumentLineIdColumns = ["CompanyId", "SupplierDocumentLineId"];
    private static readonly string[] CompanyIdToBranchIdColumns = ["CompanyId", "ToBranchId"];
    private static readonly string[] CompanyIdToCostCenterIdColumns = ["CompanyId", "ToCostCenterId"];
    private static readonly string[] CompanyIdToDepartmentIdColumns = ["CompanyId", "ToDepartmentId"];
    private static readonly string[] CompanyIdToProjectIdColumns = ["CompanyId", "ToProjectId"];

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
            name: "FixedAssetCategory",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                DefaultUsefulLifeMonths = table.Column<int>(type: "int", nullable: false),
                DefaultDepreciationMethod = table.Column<byte>(type: "tinyint", nullable: false),
                DefaultDecliningBalanceRatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: true),
                AssetCostAccountId = table.Column<long>(type: "bigint", nullable: false),
                AccumulatedDepreciationAccountId = table.Column<long>(type: "bigint", nullable: false),
                DepreciationExpenseAccountId = table.Column<long>(type: "bigint", nullable: false),
                DisposalGainAccountId = table.Column<long>(type: "bigint", nullable: false),
                DisposalLossAccountId = table.Column<long>(type: "bigint", nullable: false),
                ImpairmentLossAccountId = table.Column<long>(type: "bigint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetCategory", x => x.Id);
                table.UniqueConstraint("AK_FixedAssetCategory_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAssetCategory_DefaultMethod", "[DefaultDepreciationMethod] IN (1, 2)");
                table.CheckConstraint("CK_FixedAssetCategory_DefaultUsefulLife", "[DefaultUsefulLifeMonths] > 0");
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_AccumulatedDepreciationAccountId",
                    columns: x => new { x.CompanyId, x.AccumulatedDepreciationAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_AssetCostAccountId",
                    columns: x => new { x.CompanyId, x.AssetCostAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_DepreciationExpenseAccountId",
                    columns: x => new { x.CompanyId, x.DepreciationExpenseAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_DisposalGainAccountId",
                    columns: x => new { x.CompanyId, x.DisposalGainAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_DisposalLossAccountId",
                    columns: x => new { x.CompanyId, x.DisposalLossAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Account_CompanyId_ImpairmentLossAccountId",
                    columns: x => new { x.CompanyId, x.ImpairmentLossAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetCategory_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetDepreciationRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RunNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: false),
                RunDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                AssetCount = table.Column<int>(type: "int", nullable: false),
                TotalDepreciationBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetDepreciationRun", x => x.Id);
                table.UniqueConstraint("AK_FixedAssetDepreciationRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAssetDepreciationRun_Status", "[Status] IN (1, 2)");
                table.CheckConstraint("CK_FixedAssetDepreciationRun_Totals", "[AssetCount] >= 0 AND [TotalDepreciationBase] >= 0");
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationRun_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationRun_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationRun_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAsset",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                AssetCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                SerialNumber = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                CategoryId = table.Column<long>(type: "bigint", nullable: false),
                ParentAssetId = table.Column<long>(type: "bigint", nullable: true),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ProjectId = table.Column<long>(type: "bigint", nullable: true),
                Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Custodian = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AcquisitionDate = table.Column<DateOnly>(type: "date", nullable: false),
                InServiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExchangeRate = table.Column<decimal>(type: "decimal(19,12)", precision: 19, scale: 12, nullable: false),
                AcquisitionCostTransaction = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AcquisitionCostBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                SalvageValueBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                UsefulLifeMonths = table.Column<int>(type: "int", nullable: false),
                DepreciationMethod = table.Column<byte>(type: "tinyint", nullable: false),
                DecliningBalanceRatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                SupplierDocumentLineId = table.Column<long>(type: "bigint", nullable: true),
                AcquisitionJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                LastDepreciationPeriodId = table.Column<long>(type: "bigint", nullable: true),
                DisposedDate = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAsset", x => x.Id);
                table.UniqueConstraint("AK_FixedAsset_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAsset_Dates", "[InServiceDate] >= [AcquisitionDate]");
                table.CheckConstraint("CK_FixedAsset_DepreciationMethod", "[DepreciationMethod] IN (1, 2)");
                table.CheckConstraint("CK_FixedAsset_NbvFloor", "[Status] IN (3, 4) OR [NetBookValueBase] >= [SalvageValueBase]");
                table.CheckConstraint("CK_FixedAsset_SalvageBounds", "[SalvageValueBase] >= 0 AND [SalvageValueBase] <= [AcquisitionCostBase]");
                table.CheckConstraint("CK_FixedAsset_Status", "[Status] IN (0, 1, 2, 3, 4)");
                table.CheckConstraint("CK_FixedAsset_UsefulLife", "[UsefulLifeMonths] > 0");
                table.ForeignKey(
                    name: "FK_FixedAsset_AccountingPeriod_CompanyId_LastDepreciationPeriodId",
                    columns: x => new { x.CompanyId, x.LastDepreciationPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_Branch_CompanyId_BranchId",
                    columns: x => new { x.CompanyId, x.BranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_CostCenter_CompanyId_CostCenterId",
                    columns: x => new { x.CompanyId, x.CostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_Department_CompanyId_DepartmentId",
                    columns: x => new { x.CompanyId, x.DepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_FixedAssetCategory_CompanyId_CategoryId",
                    columns: x => new { x.CompanyId, x.CategoryId },
                    principalSchema: "acct",
                    principalTable: "FixedAssetCategory",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_FixedAsset_CompanyId_ParentAssetId",
                    columns: x => new { x.CompanyId, x.ParentAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_JournalEntry_CompanyId_AcquisitionJournalEntryId",
                    columns: x => new { x.CompanyId, x.AcquisitionJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_Project_CompanyId_ProjectId",
                    columns: x => new { x.CompanyId, x.ProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAsset_SupplierDocumentLine_CompanyId_SupplierDocumentLineId",
                    columns: x => new { x.CompanyId, x.SupplierDocumentLineId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocumentLine",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetDepreciationLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DepreciationRunId = table.Column<long>(type: "bigint", nullable: false),
                FixedAssetId = table.Column<long>(type: "bigint", nullable: false),
                DepreciationAmountBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationBeforeBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationAfterBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueBeforeBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueAfterBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                WasProRata = table.Column<bool>(type: "bit", nullable: false),
                WasCappedAtSalvage = table.Column<bool>(type: "bit", nullable: false),
                BecameFullyDepreciated = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetDepreciationLine", x => x.Id);
                table.CheckConstraint("CK_FixedAssetDepreciationLine_Amounts", "[DepreciationAmountBase] > 0 AND [AccumulatedDepreciationAfterBase] >= [AccumulatedDepreciationBeforeBase]");
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationLine_FixedAssetDepreciationRun_CompanyId_DepreciationRunId",
                    columns: x => new { x.CompanyId, x.DepreciationRunId },
                    principalSchema: "acct",
                    principalTable: "FixedAssetDepreciationRun",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDepreciationLine_FixedAsset_CompanyId_FixedAssetId",
                    columns: x => new { x.CompanyId, x.FixedAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetDisposal",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DisposalNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FixedAssetId = table.Column<long>(type: "bigint", nullable: false),
                DisposalKind = table.Column<byte>(type: "tinyint", nullable: false),
                DisposalDate = table.Column<DateOnly>(type: "date", nullable: false),
                AcquisitionCostBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ProceedsBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                GainOrLossBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ProceedsAccountId = table.Column<long>(type: "bigint", nullable: true),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetDisposal", x => x.Id);
                table.UniqueConstraint("AK_FixedAssetDisposal_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAssetDisposal_Amounts", "[AcquisitionCostBase] > 0 AND [AccumulatedDepreciationBase] >= 0 AND [ProceedsBase] >= 0");
                table.CheckConstraint("CK_FixedAssetDisposal_Kind", "[DisposalKind] IN (1, 2, 3)");
                table.CheckConstraint("CK_FixedAssetDisposal_Status", "[Status] IN (1, 2)");
                table.ForeignKey(
                    name: "FK_FixedAssetDisposal_Account_CompanyId_ProceedsAccountId",
                    columns: x => new { x.CompanyId, x.ProceedsAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDisposal_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDisposal_FixedAsset_CompanyId_FixedAssetId",
                    columns: x => new { x.CompanyId, x.FixedAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDisposal_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetDisposal_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetImpairment",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ImpairmentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FixedAssetId = table.Column<long>(type: "bigint", nullable: false),
                ImpairmentDate = table.Column<DateOnly>(type: "date", nullable: false),
                ImpairmentAmountBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationBeforeBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                AccumulatedDepreciationAfterBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueBeforeBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetBookValueAfterBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetImpairment", x => x.Id);
                table.UniqueConstraint("AK_FixedAssetImpairment_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FixedAssetImpairment_Amount", "[ImpairmentAmountBase] > 0");
                table.CheckConstraint("CK_FixedAssetImpairment_Status", "[Status] IN (1, 2)");
                table.ForeignKey(
                    name: "FK_FixedAssetImpairment_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetImpairment_FixedAsset_CompanyId_FixedAssetId",
                    columns: x => new { x.CompanyId, x.FixedAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetImpairment_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetImpairment_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FixedAssetTransfer",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FixedAssetId = table.Column<long>(type: "bigint", nullable: false),
                TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                FromBranchId = table.Column<long>(type: "bigint", nullable: true),
                ToBranchId = table.Column<long>(type: "bigint", nullable: true),
                FromDepartmentId = table.Column<long>(type: "bigint", nullable: true),
                ToDepartmentId = table.Column<long>(type: "bigint", nullable: true),
                FromCostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ToCostCenterId = table.Column<long>(type: "bigint", nullable: true),
                FromProjectId = table.Column<long>(type: "bigint", nullable: true),
                ToProjectId = table.Column<long>(type: "bigint", nullable: true),
                FromLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ToLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                FromCustodian = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ToCustodian = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FixedAssetTransfer", x => x.Id);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Branch_CompanyId_FromBranchId",
                    columns: x => new { x.CompanyId, x.FromBranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Branch_CompanyId_ToBranchId",
                    columns: x => new { x.CompanyId, x.ToBranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_CostCenter_CompanyId_FromCostCenterId",
                    columns: x => new { x.CompanyId, x.FromCostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_CostCenter_CompanyId_ToCostCenterId",
                    columns: x => new { x.CompanyId, x.ToCostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Department_CompanyId_FromDepartmentId",
                    columns: x => new { x.CompanyId, x.FromDepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Department_CompanyId_ToDepartmentId",
                    columns: x => new { x.CompanyId, x.ToDepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_FixedAsset_CompanyId_FixedAssetId",
                    columns: x => new { x.CompanyId, x.FixedAssetId },
                    principalSchema: "acct",
                    principalTable: "FixedAsset",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Project_CompanyId_FromProjectId",
                    columns: x => new { x.CompanyId, x.FromProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FixedAssetTransfer_Project_CompanyId_ToProjectId",
                    columns: x => new { x.CompanyId, x.ToProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18)");

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_AcquisitionJournalEntryId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdAcquisitionJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_AssetCode",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdAssetCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_BranchId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_CategoryId_Status",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdCategoryIdStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_CostCenterId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_DepartmentId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_LastDepreciationPeriodId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdLastDepreciationPeriodIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_ParentAssetId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdParentAssetIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_ProjectId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAsset_CompanyId_SupplierDocumentLineId",
            schema: "acct",
            table: "FixedAsset",
            columns: CompanyIdSupplierDocumentLineIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_AccumulatedDepreciationAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdAccumulatedDepreciationAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_AssetCostAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdAssetCostAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_Code",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_DepreciationExpenseAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdDepreciationExpenseAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_DisposalGainAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdDisposalGainAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_DisposalLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdDisposalLossAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetCategory_CompanyId_ImpairmentLossAccountId",
            schema: "acct",
            table: "FixedAssetCategory",
            columns: CompanyIdImpairmentLossAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationLine_CompanyId_DepreciationRunId_FixedAssetId",
            schema: "acct",
            table: "FixedAssetDepreciationLine",
            columns: CompanyIdDepreciationRunIdFixedAssetIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationLine_CompanyId_FixedAssetId",
            schema: "acct",
            table: "FixedAssetDepreciationLine",
            columns: CompanyIdFixedAssetIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationRun_CompanyId_AccountingPeriodId",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            columns: CompanyIdAccountingPeriodIdColumns,
            unique: true,
            filter: "[Status] = 1");

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationRun_CompanyId_JournalEntryId",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationRun_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDepreciationRun_CompanyId_RunNumber",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            columns: CompanyIdRunNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDisposal_CompanyId_DisposalNumber",
            schema: "acct",
            table: "FixedAssetDisposal",
            columns: CompanyIdDisposalNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDisposal_CompanyId_FixedAssetId_DisposalDate",
            schema: "acct",
            table: "FixedAssetDisposal",
            columns: CompanyIdFixedAssetIdDisposalDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDisposal_CompanyId_JournalEntryId",
            schema: "acct",
            table: "FixedAssetDisposal",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDisposal_CompanyId_ProceedsAccountId",
            schema: "acct",
            table: "FixedAssetDisposal",
            columns: CompanyIdProceedsAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetDisposal_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FixedAssetDisposal",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetImpairment_CompanyId_FixedAssetId_ImpairmentDate",
            schema: "acct",
            table: "FixedAssetImpairment",
            columns: CompanyIdFixedAssetIdImpairmentDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetImpairment_CompanyId_ImpairmentNumber",
            schema: "acct",
            table: "FixedAssetImpairment",
            columns: CompanyIdImpairmentNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetImpairment_CompanyId_JournalEntryId",
            schema: "acct",
            table: "FixedAssetImpairment",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetImpairment_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FixedAssetImpairment",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_FixedAssetId_TransferDate",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdFixedAssetIdTransferDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_FromBranchId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdFromBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_FromCostCenterId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdFromCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_FromDepartmentId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdFromDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_FromProjectId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdFromProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_ToBranchId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdToBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_ToCostCenterId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdToCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_ToDepartmentId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdToDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FixedAssetTransfer_CompanyId_ToProjectId",
            schema: "acct",
            table: "FixedAssetTransfer",
            columns: CompanyIdToProjectIdColumns);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetDepreciationRun_ImmutablePosted]
            ON [acct].[FixedAssetDepreciationRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (1, 2))
                    BEGIN
                        THROW 51017, 'acct.FixedAssetDepreciationRun posted or reversed records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (1, 2)
                      AND (
                          d.[Status] <> 1
                          OR i.[Status] <> 2
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[RunNumber] <> d.[RunNumber]
                          OR i.[AccountingPeriodId] <> d.[AccountingPeriodId]
                          OR i.[RunDate] <> d.[RunDate]
                          OR i.[AssetCount] <> d.[AssetCount]
                          OR i.[TotalDepreciationBase] <> d.[TotalDepreciationBase]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[PostedAtUtc] <> d.[PostedAtUtc] OR (i.[PostedAtUtc] IS NULL AND d.[PostedAtUtc] IS NOT NULL) OR (i.[PostedAtUtc] IS NOT NULL AND d.[PostedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51017, 'acct.FixedAssetDepreciationRun posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetDepreciationLine_ImmutablePosted]
            ON [acct].[FixedAssetDepreciationLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[FixedAssetDepreciationRun] AS r
                        ON r.[CompanyId] = d.[CompanyId]
                       AND r.[Id] = d.[DepreciationRunId]
                    WHERE r.[Status] IN (1, 2)
                )
                BEGIN
                    THROW 51018, 'acct.FixedAssetDepreciationLine posted records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetDisposal_ImmutablePosted]
            ON [acct].[FixedAssetDisposal]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (1, 2))
                    BEGIN
                        THROW 51019, 'acct.FixedAssetDisposal posted or reversed records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (1, 2)
                      AND (
                          d.[Status] <> 1
                          OR i.[Status] <> 2
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[DisposalNumber] <> d.[DisposalNumber]
                          OR i.[FixedAssetId] <> d.[FixedAssetId]
                          OR i.[DisposalKind] <> d.[DisposalKind]
                          OR i.[DisposalDate] <> d.[DisposalDate]
                          OR i.[AcquisitionCostBase] <> d.[AcquisitionCostBase]
                          OR i.[AccumulatedDepreciationBase] <> d.[AccumulatedDepreciationBase]
                          OR i.[NetBookValueBase] <> d.[NetBookValueBase]
                          OR i.[ProceedsBase] <> d.[ProceedsBase]
                          OR i.[GainOrLossBase] <> d.[GainOrLossBase]
                          OR (i.[ProceedsAccountId] <> d.[ProceedsAccountId] OR (i.[ProceedsAccountId] IS NULL AND d.[ProceedsAccountId] IS NOT NULL) OR (i.[ProceedsAccountId] IS NOT NULL AND d.[ProceedsAccountId] IS NULL))
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[PostedAtUtc] <> d.[PostedAtUtc] OR (i.[PostedAtUtc] IS NULL AND d.[PostedAtUtc] IS NOT NULL) OR (i.[PostedAtUtc] IS NOT NULL AND d.[PostedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51019, 'acct.FixedAssetDisposal posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetDisposal_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetDepreciationLine_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetDepreciationRun_ImmutablePosted];
            """);

        migrationBuilder.DropTable(
            name: "FixedAssetDepreciationLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetDisposal",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetImpairment",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetTransfer",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetDepreciationRun",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAsset",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FixedAssetCategory",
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
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14)");
    }
}
