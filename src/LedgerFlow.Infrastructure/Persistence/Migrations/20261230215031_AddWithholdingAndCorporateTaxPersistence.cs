using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddWithholdingAndCorporateTaxPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdCorporateTaxRuleIdColumns = ["CompanyId", "CorporateTaxRuleId"];
    private static readonly string[] CompanyIdCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdFiscalYearIdAssessmentDateColumns = ["CompanyId", "FiscalYearId", "AssessmentDate"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdPostedByUserIdColumns = ["CompanyId", "PostedByUserId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdReversedByUserIdColumns = ["CompanyId", "ReversedByUserId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdProvisionNoColumns = ["CompanyId", "ProvisionNo"];
    private static readonly string[] CompanyIdTaxExpenseAccountIdColumns = ["CompanyId", "TaxExpenseAccountId"];
    private static readonly string[] CompanyIdTaxPayableAccountIdColumns = ["CompanyId", "TaxPayableAccountId"];
    private static readonly string[] CompanyIdUpdatedByUserIdColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdCodeEffectiveFromColumns = ["CompanyId", "Code", "EffectiveFrom"];
    private static readonly string[] CompanyIdTaxLiabilityAccountIdColumns = ["CompanyId", "TaxLiabilityAccountId"];
    private static readonly string[] CompanyIdExpenseOrPayableAccountIdColumns = ["CompanyId", "ExpenseOrPayableAccountId"];
    private static readonly string[] CompanyIdSupplierDocumentIdColumns = ["CompanyId", "SupplierDocumentId"];
    private static readonly string[] CompanyIdSupplierPartyIdTransactionDateColumns = ["CompanyId", "SupplierPartyId", "TransactionDate"];
    private static readonly string[] CompanyIdWithholdingTaxRuleIdColumns = ["CompanyId", "WithholdingTaxRuleId"];
    private static readonly string[] CompanyIdTransactionNoColumns = ["CompanyId", "TransactionNo"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "CorporateTaxRule",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                SectorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TaxRatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                NationalContributionRatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                LossCarryforwardLimitYears = table.Column<int>(type: "int", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TaxExpenseAccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CorporateTaxRule", x => x.Id);
                table.UniqueConstraint("AK_CorporateTaxRule_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CorporateTaxRule_Dates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_CorporateTaxRule_LossCarryforward", "[LossCarryforwardLimitYears] >= 0");
                table.CheckConstraint("CK_CorporateTaxRule_Rates", "[TaxRatePercent] >= 0 AND [TaxRatePercent] <= 100 AND [NationalContributionRatePercent] >= 0 AND [NationalContributionRatePercent] <= 100");
                table.ForeignKey(
                    name: "FK_CorporateTaxRule_Account_CompanyId_TaxExpenseAccountId",
                    columns: x => new { x.CompanyId, x.TaxExpenseAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxRule_Account_CompanyId_TaxPayableAccountId",
                    columns: x => new { x.CompanyId, x.TaxPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxRule_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_CorporateTaxRule_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxRule_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "WithholdingTaxRule",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TaxLiabilityAccountId = table.Column<long>(type: "bigint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WithholdingTaxRule", x => x.Id);
                table.UniqueConstraint("AK_WithholdingTaxRule_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WithholdingTaxRule_Dates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_WithholdingTaxRule_Rate", "[RatePercent] > 0 AND [RatePercent] <= 100");
                table.ForeignKey(
                    name: "FK_WithholdingTaxRule_Account_CompanyId_TaxLiabilityAccountId",
                    columns: x => new { x.CompanyId, x.TaxLiabilityAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxRule_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_WithholdingTaxRule_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxRule_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "CorporateTaxProvision",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ProvisionNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                CorporateTaxRuleId = table.Column<long>(type: "bigint", nullable: false),
                AssessmentDate = table.Column<DateOnly>(type: "date", nullable: false),
                AccountingProfitBeforeTax = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                NonDeductibleExpenses = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                TaxExemptIncome = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                PriorLossCarryforwardApplied = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                TaxableIncome = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                CorporateTaxAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                NationalContributionAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                TotalTaxProvision = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                AdvanceTaxPayments = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                WithholdingTaxCredits = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                NetTaxPayable = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                FilingReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                FiledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedByUserId = table.Column<long>(type: "bigint", nullable: true),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CorporateTaxProvision", x => x.Id);
                table.UniqueConstraint("AK_CorporateTaxProvision_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CorporateTaxProvision_Amounts", "[NonDeductibleExpenses] >= 0 AND [TaxExemptIncome] >= 0 AND [PriorLossCarryforwardApplied] >= 0 AND [TaxableIncome] >= 0 AND [CorporateTaxAmount] >= 0 AND [NationalContributionAmount] >= 0 AND [TotalTaxProvision] >= 0 AND [AdvanceTaxPayments] >= 0 AND [WithholdingTaxCredits] >= 0 AND [TotalTaxProvision] = [CorporateTaxAmount] + [NationalContributionAmount]");
                table.CheckConstraint("CK_CorporateTaxProvision_Lifecycle", "([Status] = 1 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [PostedByUserId] IS NULL AND [PostedAtUtc] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL) OR ([Status] = 2 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL AND ([TotalTaxProvision] = 0 OR [JournalEntryId] IS NOT NULL)) OR ([Status] = 3 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [FilingReference] IS NULL AND [FiledAtUtc] IS NULL AND ([JournalEntryId] IS NULL OR ([ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId]))) OR ([Status] = 4 AND [PostedByUserId] IS NOT NULL AND [PostedAtUtc] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [FilingReference] IS NOT NULL AND [FiledAtUtc] IS NOT NULL AND ([TotalTaxProvision] = 0 OR [JournalEntryId] IS NOT NULL))");
                table.CheckConstraint("CK_CorporateTaxProvision_Status", "[Status] IN (1, 2, 3, 4)");
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_CorporateTaxRule_CompanyId_CorporateTaxRuleId",
                    columns: x => new { x.CompanyId, x.CorporateTaxRuleId },
                    principalSchema: "acct",
                    principalTable: "CorporateTaxRule",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_User_CompanyId_PostedByUserId",
                    columns: x => new { x.CompanyId, x.PostedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_CorporateTaxProvision_User_CompanyId_ReversedByUserId",
                    columns: x => new { x.CompanyId, x.ReversedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "WithholdingTaxTransaction",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TransactionNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                WithholdingTaxRuleId = table.Column<long>(type: "bigint", nullable: false),
                SupplierPartyId = table.Column<long>(type: "bigint", nullable: false),
                SupplierDocumentId = table.Column<long>(type: "bigint", nullable: true),
                TransactionDate = table.Column<DateOnly>(type: "date", nullable: false),
                GrossAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                RatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                WithheldAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                NetPayableAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                ExpenseOrPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                TaxLiabilityAccountId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                RemittanceReference = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                RemittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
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
                table.PrimaryKey("PK_WithholdingTaxTransaction", x => x.Id);
                table.UniqueConstraint("AK_WithholdingTaxTransaction_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_WithholdingTaxTransaction_Amounts", "[GrossAmount] > 0 AND [RatePercent] > 0 AND [RatePercent] <= 100 AND [WithheldAmount] >= 0 AND [NetPayableAmount] >= 0 AND [WithheldAmount] + [NetPayableAmount] = [GrossAmount]");
                table.CheckConstraint("CK_WithholdingTaxTransaction_Lifecycle", "([Status] = 1 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [RemittanceReference] IS NULL AND [RemittedAtUtc] IS NULL) OR ([Status] = 2 AND [ReversalJournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] <> [JournalEntryId] AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL AND [RemittanceReference] IS NULL AND [RemittedAtUtc] IS NULL) OR ([Status] = 3 AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL AND [RemittanceReference] IS NOT NULL AND [RemittedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_WithholdingTaxTransaction_Status", "[Status] IN (1, 2, 3)");
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_Account_CompanyId_ExpenseOrPayableAccountId",
                    columns: x => new { x.CompanyId, x.ExpenseOrPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_Account_CompanyId_TaxLiabilityAccountId",
                    columns: x => new { x.CompanyId, x.TaxLiabilityAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_Party_CompanyId_SupplierPartyId",
                    columns: x => new { x.CompanyId, x.SupplierPartyId },
                    principalSchema: "acct",
                    principalTable: "Party",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_SupplierDocument_CompanyId_SupplierDocumentId",
                    columns: x => new { x.CompanyId, x.SupplierDocumentId },
                    principalSchema: "acct",
                    principalTable: "SupplierDocument",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_User_CompanyId_ReversedByUserId",
                    columns: x => new { x.CompanyId, x.ReversedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_WithholdingTaxTransaction_WithholdingTaxRule_CompanyId_WithholdingTaxRuleId",
                    columns: x => new { x.CompanyId, x.WithholdingTaxRuleId },
                    principalSchema: "acct",
                    principalTable: "WithholdingTaxRule",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_CorporateTaxRuleId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdCorporateTaxRuleIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_FiscalYearId_AssessmentDate",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdFiscalYearIdAssessmentDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_JournalEntryId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_PostedByUserId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdPostedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxProvision_CompanyId_ReversedByUserId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdReversedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_CorporateTaxProvision_Company_CommandId",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_CorporateTaxProvision_Company_ProvisionNo",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyIdProvisionNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxRule_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "CorporateTaxRule",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxRule_CompanyId_TaxExpenseAccountId",
            schema: "acct",
            table: "CorporateTaxRule",
            columns: CompanyIdTaxExpenseAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxRule_CompanyId_TaxPayableAccountId",
            schema: "acct",
            table: "CorporateTaxRule",
            columns: CompanyIdTaxPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_CorporateTaxRule_CompanyId_UpdatedByUserId",
            schema: "acct",
            table: "CorporateTaxRule",
            columns: CompanyIdUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_CorporateTaxRule_Company_Code_EffectiveFrom",
            schema: "acct",
            table: "CorporateTaxRule",
            columns: CompanyIdCodeEffectiveFromColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxRule_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "WithholdingTaxRule",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxRule_CompanyId_TaxLiabilityAccountId",
            schema: "acct",
            table: "WithholdingTaxRule",
            columns: CompanyIdTaxLiabilityAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxRule_CompanyId_UpdatedByUserId",
            schema: "acct",
            table: "WithholdingTaxRule",
            columns: CompanyIdUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_WithholdingTaxRule_Company_Code_EffectiveFrom",
            schema: "acct",
            table: "WithholdingTaxRule",
            columns: CompanyIdCodeEffectiveFromColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_ExpenseOrPayableAccountId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdExpenseOrPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_JournalEntryId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_ReversedByUserId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdReversedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_SupplierDocumentId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdSupplierDocumentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_SupplierPartyId_TransactionDate",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdSupplierPartyIdTransactionDateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_TaxLiabilityAccountId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdTaxLiabilityAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_WithholdingTaxTransaction_CompanyId_WithholdingTaxRuleId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdWithholdingTaxRuleIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_WithholdingTaxTransaction_Company_CommandId",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_WithholdingTaxTransaction_Company_TransactionNo",
            schema: "acct",
            table: "WithholdingTaxTransaction",
            columns: CompanyIdTransactionNoColumns,
            unique: true);

        // 51085: acct.WithholdingTaxRule
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_WithholdingTaxRule_ImmutableDeactivated]
            ON [acct].[WithholdingTaxRule]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51085, 'acct.WithholdingTaxRule records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActive] = 1
                        AND i.[IsActive] = 0
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[Code] = i.[Code]
                        AND d.[NameEn] = i.[NameEn]
                        AND d.[NameAr] = i.[NameAr]
                        AND d.[RatePercent] = i.[RatePercent]
                        AND d.[EffectiveFrom] = i.[EffectiveFrom]
                        AND ISNULL(CONVERT(varchar(10), d.[EffectiveTo], 126), '') = ISNULL(CONVERT(varchar(10), i.[EffectiveTo], 126), '')
                        AND d.[AuthorityReference] = i.[AuthorityReference]
                        AND d.[TaxLiabilityAccountId] = i.[TaxLiabilityAccountId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51085, 'acct.WithholdingTaxRule records are immutable except for Active -> Inactive deactivation.', 1;
                END;
            END;
            """);

        // 51086: acct.WithholdingTaxTransaction
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_WithholdingTaxTransaction_ImmutablePosted]
            ON [acct].[WithholdingTaxTransaction]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51086, 'acct.WithholdingTaxTransaction records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[TransactionNo] = i.[TransactionNo]
                        AND d.[WithholdingTaxRuleId] = i.[WithholdingTaxRuleId]
                        AND d.[SupplierPartyId] = i.[SupplierPartyId]
                        AND ISNULL(d.[SupplierDocumentId], -1) = ISNULL(i.[SupplierDocumentId], -1)
                        AND d.[TransactionDate] = i.[TransactionDate]
                        AND d.[GrossAmount] = i.[GrossAmount]
                        AND d.[RatePercent] = i.[RatePercent]
                        AND d.[WithheldAmount] = i.[WithheldAmount]
                        AND d.[NetPayableAmount] = i.[NetPayableAmount]
                        AND d.[ExpenseOrPayableAccountId] = i.[ExpenseOrPayableAccountId]
                        AND d.[TaxLiabilityAccountId] = i.[TaxLiabilityAccountId]
                        AND d.[JournalEntryId] = i.[JournalEntryId]
                        AND d.[CommandId] = i.[CommandId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        AND (
                            (i.[Status] = 2 AND i.[ReversalJournalEntryId] IS NOT NULL AND i.[ReversedByUserId] IS NOT NULL AND i.[ReversedAtUtc] IS NOT NULL)
                            OR (i.[Status] = 3 AND i.[RemittanceReference] IS NOT NULL AND i.[RemittedAtUtc] IS NOT NULL)
                        )
                    )
                )
                BEGIN
                    THROW 51086, 'acct.WithholdingTaxTransaction posted records are immutable except for governed Posted -> Reversed or Posted -> Remitted transitions.', 1;
                END;
            END;
            """);

        // 51087: acct.CorporateTaxRule
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CorporateTaxRule_ImmutableDeactivated]
            ON [acct].[CorporateTaxRule]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51087, 'acct.CorporateTaxRule records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActive] = 1
                        AND i.[IsActive] = 0
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[Code] = i.[Code]
                        AND d.[SectorName] = i.[SectorName]
                        AND d.[TaxRatePercent] = i.[TaxRatePercent]
                        AND d.[NationalContributionRatePercent] = i.[NationalContributionRatePercent]
                        AND d.[LossCarryforwardLimitYears] = i.[LossCarryforwardLimitYears]
                        AND d.[EffectiveFrom] = i.[EffectiveFrom]
                        AND ISNULL(CONVERT(varchar(10), d.[EffectiveTo], 126), '') = ISNULL(CONVERT(varchar(10), i.[EffectiveTo], 126), '')
                        AND d.[AuthorityReference] = i.[AuthorityReference]
                        AND d.[TaxExpenseAccountId] = i.[TaxExpenseAccountId]
                        AND d.[TaxPayableAccountId] = i.[TaxPayableAccountId]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51087, 'acct.CorporateTaxRule records are immutable except for Active -> Inactive deactivation.', 1;
                END;
            END;
            """);

        // 51088: acct.CorporateTaxProvision
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CorporateTaxProvision_ImmutableFinalized]
            ON [acct].[CorporateTaxProvision]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51088, 'acct.CorporateTaxProvision records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        (
                            d.[Status] = 1
                            AND i.[Status] IN (1, 2)
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[ProvisionNo] = i.[ProvisionNo]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[CreatedByUserId] = i.[CreatedByUserId]
                            AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                        )
                        OR (
                            d.[Status] = 2
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[ProvisionNo] = i.[ProvisionNo]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[CorporateTaxRuleId] = i.[CorporateTaxRuleId]
                            AND d.[AssessmentDate] = i.[AssessmentDate]
                            AND d.[AccountingProfitBeforeTax] = i.[AccountingProfitBeforeTax]
                            AND d.[NonDeductibleExpenses] = i.[NonDeductibleExpenses]
                            AND d.[TaxExemptIncome] = i.[TaxExemptIncome]
                            AND d.[PriorLossCarryforwardApplied] = i.[PriorLossCarryforwardApplied]
                            AND d.[TaxableIncome] = i.[TaxableIncome]
                            AND d.[CorporateTaxAmount] = i.[CorporateTaxAmount]
                            AND d.[NationalContributionAmount] = i.[NationalContributionAmount]
                            AND d.[TotalTaxProvision] = i.[TotalTaxProvision]
                            AND d.[AdvanceTaxPayments] = i.[AdvanceTaxPayments]
                            AND d.[WithholdingTaxCredits] = i.[WithholdingTaxCredits]
                            AND d.[NetTaxPayable] = i.[NetTaxPayable]
                            AND ISNULL(d.[JournalEntryId], -1) = ISNULL(i.[JournalEntryId], -1)
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[CreatedByUserId] = i.[CreatedByUserId]
                            AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                            AND ISNULL(d.[PostedByUserId], -1) = ISNULL(i.[PostedByUserId], -1)
                            AND d.[PostedAtUtc] = i.[PostedAtUtc]
                            AND (
                                (i.[Status] = 3 AND i.[ReversedByUserId] IS NOT NULL AND i.[ReversedAtUtc] IS NOT NULL)
                                OR (i.[Status] = 4 AND i.[FilingReference] IS NOT NULL AND i.[FiledAtUtc] IS NOT NULL)
                            )
                        )
                    )
                )
                BEGIN
                    THROW 51088, 'acct.CorporateTaxProvision finalized records are immutable except for governed Draft -> Posted, Posted -> Reversed, or Posted -> Filed transitions.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_CorporateTaxProvision_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_CorporateTaxRule_ImmutableDeactivated];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_WithholdingTaxTransaction_ImmutablePosted];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_WithholdingTaxRule_ImmutableDeactivated];");

        migrationBuilder.DropTable(
            name: "CorporateTaxProvision",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "WithholdingTaxTransaction",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "CorporateTaxRule",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "WithholdingTaxRule",
            schema: "acct");
    }
}
