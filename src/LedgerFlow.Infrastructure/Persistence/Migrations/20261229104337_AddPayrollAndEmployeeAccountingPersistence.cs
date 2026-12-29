using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPayrollAndEmployeeAccountingPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdBranchIdColumns = ["CompanyId", "BranchId"];
    private static readonly string[] CompanyIdCostCenterIdColumns = ["CompanyId", "CostCenterId"];
    private static readonly string[] CompanyIdDepartmentIdColumns = ["CompanyId", "DepartmentId"];
    private static readonly string[] CompanyIdExpenseAccountIdColumns = ["CompanyId", "ExpenseAccountId"];
    private static readonly string[] CompanyIdProfitCenterIdColumns = ["CompanyId", "ProfitCenterId"];
    private static readonly string[] CompanyIdProjectIdColumns = ["CompanyId", "ProjectId"];
    private static readonly string[] CompanyIdEmployeeCodeColumns = ["CompanyId", "EmployeeCode"];
    private static readonly string[] CompanyIdNationalIdHashColumns = ["CompanyId", "NationalIdHash"];
    private static readonly string[] CompanyIdActivationStateColumns = ["CompanyId", "ActivationState"];
    private static readonly string[] CompanyIdActivationIdColumns = ["CompanyId", "ActivationId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdEmployerSscExpenseAccountIdColumns = ["CompanyId", "EmployerSscExpenseAccountId"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdIncomeTaxPayableAccountIdColumns = ["CompanyId", "IncomeTaxPayableAccountId"];
    private static readonly string[] CompanyIdJournalEntryIdColumns = ["CompanyId", "JournalEntryId"];
    private static readonly string[] CompanyIdNetPayrollPayableAccountIdColumns = ["CompanyId", "NetPayrollPayableAccountId"];
    private static readonly string[] CompanyIdOtherDeductionsPayableAccountIdColumns = ["CompanyId", "OtherDeductionsPayableAccountId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdRuleVersionIdColumns = ["CompanyId", "RuleVersionId"];
    private static readonly string[] CompanyIdSscPayableAccountIdColumns = ["CompanyId", "SscPayableAccountId"];
    private static readonly string[] CompanyIdAccountingPeriodIdRunKindColumns = ["CompanyId", "AccountingPeriodId", "RunKind"];
    private static readonly string[] CompanyIdRunNoColumns = ["CompanyId", "RunNo"];
    private static readonly string[] CompanyIdEmployeeIdColumns = ["CompanyId", "EmployeeId"];
    private static readonly string[] CompanyIdPayrollRunIdEmployeeIdColumns = ["CompanyId", "PayrollRunId", "EmployeeId"];
    private static readonly string[] CompanyIdRuleCodeVersionNumberColumns = ["CompanyId", "RuleCode", "VersionNumber"];
    private static readonly string[] CompanyIdRuleVersionIdBracketOrderColumns = ["CompanyId", "RuleVersionId", "BracketOrder"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");

        migrationBuilder.CreateTable(
            name: "PayrollEmployee",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                EmployeeCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FullNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                FullNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NationalIdMasked = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                NationalIdHash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                IbanMasked = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                BankName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                HireDate = table.Column<DateOnly>(type: "date", nullable: false),
                TerminationDate = table.Column<DateOnly>(type: "date", nullable: true),
                BaseSalary = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                HousingAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TransportAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                OtherFixedAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                IsSocialSecurityEligible = table.Column<bool>(type: "bit", nullable: false),
                IsIncomeTaxExempt = table.Column<bool>(type: "bit", nullable: false),
                AnnualPersonalExemption = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                ExpenseAccountId = table.Column<long>(type: "bigint", nullable: false),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ProjectId = table.Column<long>(type: "bigint", nullable: true),
                ProfitCenterId = table.Column<long>(type: "bigint", nullable: true),
                PrivacySubjectReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollEmployee", x => x.Id);
                table.UniqueConstraint("AK_PayrollEmployee_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PayrollEmployee_Amounts", "[BaseSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherFixedAllowance] >= 0 AND [AnnualPersonalExemption] >= 0");
                table.CheckConstraint("CK_PayrollEmployee_Dates", "[TerminationDate] IS NULL OR [TerminationDate] >= [HireDate]");
                table.CheckConstraint("CK_PayrollEmployee_Status", "[Status] IN (1,2,3)");
                table.ForeignKey(
                    name: "FK_PayrollEmployee_Account_CompanyId_ExpenseAccountId",
                    columns: x => new { x.CompanyId, x.ExpenseAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollEmployee_Branch_CompanyId_BranchId",
                    columns: x => new { x.CompanyId, x.BranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollEmployee_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_PayrollEmployee_CostCenter_CompanyId_CostCenterId",
                    columns: x => new { x.CompanyId, x.CostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollEmployee_Department_CompanyId_DepartmentId",
                    columns: x => new { x.CompanyId, x.DepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollEmployee_ProfitCenter_CompanyId_ProfitCenterId",
                    columns: x => new { x.CompanyId, x.ProfitCenterId },
                    principalSchema: "acct",
                    principalTable: "ProfitCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollEmployee_Project_CompanyId_ProjectId",
                    columns: x => new { x.CompanyId, x.ProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "PayrollRegimeActivation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ActivationState = table.Column<byte>(type: "tinyint", nullable: false),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AuthorityVerifiedOn = table.Column<DateOnly>(type: "date", nullable: false),
                ProfessionalReviewReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ReviewedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                PrivacyAssessmentReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ReviewValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RevokedByUserId = table.Column<long>(type: "bigint", nullable: true),
                RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RevocationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollRegimeActivation", x => x.Id);
                table.UniqueConstraint("AK_PayrollRegimeActivation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PayrollRegimeActivation_State", "[ActivationState] IN (0,1,2)");
                table.CheckConstraint("CK_PayrollRegimeActivation_Validity", "[ReviewValidUntil] >= [AuthorityVerifiedOn]");
                table.ForeignKey(
                    name: "FK_PayrollRegimeActivation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "PayrollStatutoryRuleVersion",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RuleCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                EmployeeSscRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                EmployerSscRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                SscMonthlySalaryCeiling = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: true),
                StandardAnnualExemption = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AuthorityVerifiedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ActivatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ActivatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SupersededAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollStatutoryRuleVersion", x => x.Id);
                table.UniqueConstraint("AK_PayrollStatutoryRuleVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PayrollStatutoryRuleVersion_Amounts", "([SscMonthlySalaryCeiling] IS NULL OR [SscMonthlySalaryCeiling] >= 0) AND [StandardAnnualExemption] >= 0");
                table.CheckConstraint("CK_PayrollStatutoryRuleVersion_Dates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_PayrollStatutoryRuleVersion_Rates", "[EmployeeSscRate] >= 0 AND [EmployeeSscRate] <= 1 AND [EmployerSscRate] >= 0 AND [EmployerSscRate] <= 1");
                table.CheckConstraint("CK_PayrollStatutoryRuleVersion_Status", "[Status] IN (0,1,2)");
                table.CheckConstraint("CK_PayrollStatutoryRuleVersion_VersionNumber", "[VersionNumber] >= 1");
                table.ForeignKey(
                    name: "FK_PayrollStatutoryRuleVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "PayrollRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RunNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: false),
                RunKind = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                PayDate = table.Column<DateOnly>(type: "date", nullable: false),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                RuleVersionId = table.Column<long>(type: "bigint", nullable: false),
                ActivationId = table.Column<long>(type: "bigint", nullable: false),
                EmployerSscExpenseAccountId = table.Column<long>(type: "bigint", nullable: false),
                NetPayrollPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                SscPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                IncomeTaxPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                OtherDeductionsPayableAccountId = table.Column<long>(type: "bigint", nullable: false),
                EmployeeCount = table.Column<int>(type: "int", nullable: false),
                TotalGrossSalary = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TotalEmployeeSsc = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TotalEmployerSsc = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TotalIncomeTax = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TotalOtherDeductions = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TotalNetPay = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                WorkflowApprovalId = table.Column<long>(type: "bigint", nullable: true),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CalculatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                CalculatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ApprovedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                PostedByUserId = table.Column<long>(type: "bigint", nullable: true),
                PostedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollRun", x => x.Id);
                table.UniqueConstraint("AK_PayrollRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PayrollRun_Kind", "[RunKind] IN (1,2)");
                table.CheckConstraint("CK_PayrollRun_Status", "[Status] IN (0,1,2,3,4,5,6)");
                table.CheckConstraint("CK_PayrollRun_Totals", "[EmployeeCount] >= 0 AND [TotalGrossSalary] >= 0 AND [TotalEmployeeSsc] >= 0 AND [TotalEmployerSsc] >= 0 AND [TotalIncomeTax] >= 0 AND [TotalOtherDeductions] >= 0 AND [TotalNetPay] >= 0");
                table.ForeignKey(
                    name: "FK_PayrollRun_Account_CompanyId_EmployerSscExpenseAccountId",
                    columns: x => new { x.CompanyId, x.EmployerSscExpenseAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_Account_CompanyId_IncomeTaxPayableAccountId",
                    columns: x => new { x.CompanyId, x.IncomeTaxPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_Account_CompanyId_NetPayrollPayableAccountId",
                    columns: x => new { x.CompanyId, x.NetPayrollPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_Account_CompanyId_OtherDeductionsPayableAccountId",
                    columns: x => new { x.CompanyId, x.OtherDeductionsPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_Account_CompanyId_SscPayableAccountId",
                    columns: x => new { x.CompanyId, x.SscPayableAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_PayrollRun_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_PayrollRegimeActivation_CompanyId_ActivationId",
                    columns: x => new { x.CompanyId, x.ActivationId },
                    principalSchema: "acct",
                    principalTable: "PayrollRegimeActivation",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRun_PayrollStatutoryRuleVersion_CompanyId_RuleVersionId",
                    columns: x => new { x.CompanyId, x.RuleVersionId },
                    principalSchema: "acct",
                    principalTable: "PayrollStatutoryRuleVersion",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "PayrollStatutoryTaxBracket",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RuleVersionId = table.Column<long>(type: "bigint", nullable: false),
                BracketOrder = table.Column<int>(type: "int", nullable: false),
                AnnualLowerBound = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                AnnualUpperBound = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: true),
                MarginalRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollStatutoryTaxBracket", x => x.Id);
                table.CheckConstraint("CK_PayrollStatutoryTaxBracket_Bounds", "[AnnualLowerBound] >= 0 AND ([AnnualUpperBound] IS NULL OR [AnnualUpperBound] > [AnnualLowerBound])");
                table.CheckConstraint("CK_PayrollStatutoryTaxBracket_Order", "[BracketOrder] >= 1");
                table.CheckConstraint("CK_PayrollStatutoryTaxBracket_Rate", "[MarginalRate] >= 0 AND [MarginalRate] <= 1");
                table.ForeignKey(
                    name: "FK_PayrollStatutoryTaxBracket_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_PayrollStatutoryTaxBracket_PayrollStatutoryRuleVersion_CompanyId_RuleVersionId",
                    columns: x => new { x.CompanyId, x.RuleVersionId },
                    principalSchema: "acct",
                    principalTable: "PayrollStatutoryRuleVersion",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "PayrollRunLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PayrollRunId = table.Column<long>(type: "bigint", nullable: false),
                EmployeeId = table.Column<long>(type: "bigint", nullable: false),
                ExpenseAccountId = table.Column<long>(type: "bigint", nullable: false),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ProjectId = table.Column<long>(type: "bigint", nullable: true),
                ProfitCenterId = table.Column<long>(type: "bigint", nullable: true),
                BaseSalary = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                HousingAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                TransportAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                OtherFixedAllowance = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                GrossSalary = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                InsurableSalary = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                EmployeeSscAmount = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                EmployerSscAmount = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                AnnualizedTaxableIncome = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                IncomeTaxAmount = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                OtherDeductionsAmount = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                NetPay = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PayrollRunLine", x => x.Id);
                table.CheckConstraint("CK_PayrollRunLine_Amounts", "[BaseSalary] >= 0 AND [HousingAllowance] >= 0 AND [TransportAllowance] >= 0 AND [OtherFixedAllowance] >= 0 AND [GrossSalary] > 0 AND [InsurableSalary] >= 0 AND [EmployeeSscAmount] >= 0 AND [EmployerSscAmount] >= 0 AND [AnnualizedTaxableIncome] >= 0 AND [IncomeTaxAmount] >= 0 AND [OtherDeductionsAmount] >= 0 AND [NetPay] >= 0");
                table.ForeignKey(
                    name: "FK_PayrollRunLine_Account_CompanyId_ExpenseAccountId",
                    columns: x => new { x.CompanyId, x.ExpenseAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_Branch_CompanyId_BranchId",
                    columns: x => new { x.CompanyId, x.BranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_PayrollRunLine_CostCenter_CompanyId_CostCenterId",
                    columns: x => new { x.CompanyId, x.CostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_Department_CompanyId_DepartmentId",
                    columns: x => new { x.CompanyId, x.DepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_PayrollEmployee_CompanyId_EmployeeId",
                    columns: x => new { x.CompanyId, x.EmployeeId },
                    principalSchema: "acct",
                    principalTable: "PayrollEmployee",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_PayrollRun_CompanyId_PayrollRunId",
                    columns: x => new { x.CompanyId, x.PayrollRunId },
                    principalSchema: "acct",
                    principalTable: "PayrollRun",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_ProfitCenter_CompanyId_ProfitCenterId",
                    columns: x => new { x.CompanyId, x.ProfitCenterId },
                    principalSchema: "acct",
                    principalTable: "ProfitCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_PayrollRunLine_Project_CompanyId_ProjectId",
                    columns: x => new { x.CompanyId, x.ProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20)");

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_BranchId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_CostCenterId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_DepartmentId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_ExpenseAccountId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdExpenseAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdProfitCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollEmployee_CompanyId_ProjectId",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollEmployee_Company_EmployeeCode",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdEmployeeCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollEmployee_Company_NationalIdHash",
            schema: "acct",
            table: "PayrollEmployee",
            columns: CompanyIdNationalIdHashColumns,
            unique: true,
            filter: "[NationalIdHash] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRegimeActivation_CompanyId_ActivationState",
            schema: "acct",
            table: "PayrollRegimeActivation",
            columns: CompanyIdActivationStateColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_ActivationId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdActivationIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_CommandId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_EmployerSscExpenseAccountId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdEmployerSscExpenseAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_FiscalYearId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_IncomeTaxPayableAccountId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdIncomeTaxPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_JournalEntryId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_NetPayrollPayableAccountId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdNetPayrollPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_OtherDeductionsPayableAccountId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdOtherDeductionsPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_RuleVersionId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdRuleVersionIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRun_CompanyId_SscPayableAccountId",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdSscPayableAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollRun_Company_Period_Kind_Active",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdAccountingPeriodIdRunKindColumns,
            unique: true,
            filter: "[Status] <> 5 AND [Status] <> 6");

        migrationBuilder.CreateIndex(
            name: "UX_PayrollRun_Company_RunNo",
            schema: "acct",
            table: "PayrollRun",
            columns: CompanyIdRunNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_BranchId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_CostCenterId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_DepartmentId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_EmployeeId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdEmployeeIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_ExpenseAccountId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdExpenseAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdProfitCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PayrollRunLine_CompanyId_ProjectId",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollRunLine_Company_Run_Employee",
            schema: "acct",
            table: "PayrollRunLine",
            columns: CompanyIdPayrollRunIdEmployeeIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollStatutoryRuleVersion_Company_Code_Version",
            schema: "acct",
            table: "PayrollStatutoryRuleVersion",
            columns: CompanyIdRuleCodeVersionNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_PayrollStatutoryTaxBracket_Company_Rule_Order",
            schema: "acct",
            table: "PayrollStatutoryTaxBracket",
            columns: CompanyIdRuleVersionIdBracketOrderColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PayrollStatutoryRuleVersion_ImmutableActive]
            ON [acct].[PayrollStatutoryRuleVersion]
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
                        THROW 51037, 'acct.PayrollStatutoryRuleVersion active or superseded records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (1, 2)
                      AND (
                          NOT (d.[Status] = 1 AND i.[Status] = 2)
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[RuleCode] <> d.[RuleCode]
                          OR i.[VersionNumber] <> d.[VersionNumber]
                          OR i.[EffectiveFrom] <> d.[EffectiveFrom]
                          OR (d.[EffectiveTo] IS NOT NULL AND (i.[EffectiveTo] IS NULL OR i.[EffectiveTo] <> d.[EffectiveTo]))
                          OR i.[EmployeeSscRate] <> d.[EmployeeSscRate]
                          OR i.[EmployerSscRate] <> d.[EmployerSscRate]
                          OR (i.[SscMonthlySalaryCeiling] <> d.[SscMonthlySalaryCeiling] OR (i.[SscMonthlySalaryCeiling] IS NULL AND d.[SscMonthlySalaryCeiling] IS NOT NULL) OR (i.[SscMonthlySalaryCeiling] IS NOT NULL AND d.[SscMonthlySalaryCeiling] IS NULL))
                          OR i.[StandardAnnualExemption] <> d.[StandardAnnualExemption]
                          OR i.[AuthorityReference] <> d.[AuthorityReference]
                          OR i.[AuthorityVerifiedOn] <> d.[AuthorityVerifiedOn]
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[ActivatedByUserId] <> d.[ActivatedByUserId] OR (i.[ActivatedByUserId] IS NULL AND d.[ActivatedByUserId] IS NOT NULL) OR (i.[ActivatedByUserId] IS NOT NULL AND d.[ActivatedByUserId] IS NULL))
                          OR (i.[ActivatedAtUtc] <> d.[ActivatedAtUtc] OR (i.[ActivatedAtUtc] IS NULL AND d.[ActivatedAtUtc] IS NOT NULL) OR (i.[ActivatedAtUtc] IS NOT NULL AND d.[ActivatedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51037, 'acct.PayrollStatutoryRuleVersion active or superseded records are immutable except for governed Active-to-Superseded transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PayrollStatutoryTaxBracket_ImmutableActive]
            ON [acct].[PayrollStatutoryTaxBracket]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[PayrollStatutoryRuleVersion] AS rv
                        ON rv.[CompanyId] = d.[CompanyId]
                       AND rv.[Id] = d.[RuleVersionId]
                    WHERE rv.[Status] <> 0
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[PayrollStatutoryRuleVersion] AS rv
                        ON rv.[CompanyId] = i.[CompanyId]
                       AND rv.[Id] = i.[RuleVersionId]
                    WHERE rv.[Status] <> 0
                )
                BEGIN
                    THROW 51038, 'acct.PayrollStatutoryTaxBracket records belonging to an active or superseded rule version are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PayrollRegimeActivation_ImmutableRevoked]
            ON [acct].[PayrollRegimeActivation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51039, 'acct.PayrollRegimeActivation records are immutable governance evidence and cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[ActivationState] IN (1, 2)
                      AND (
                          NOT (d.[ActivationState] = 1 AND i.[ActivationState] = 2)
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[AuthorityReference] <> d.[AuthorityReference]
                          OR i.[AuthorityVerifiedOn] <> d.[AuthorityVerifiedOn]
                          OR i.[ProfessionalReviewReference] <> d.[ProfessionalReviewReference]
                          OR i.[ReviewedBy] <> d.[ReviewedBy]
                          OR i.[PrivacyAssessmentReference] <> d.[PrivacyAssessmentReference]
                          OR i.[ReviewValidUntil] <> d.[ReviewValidUntil]
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51039, 'acct.PayrollRegimeActivation active or revoked records are immutable except for governed Active-to-Revoked transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PayrollRun_ImmutablePosted]
            ON [acct].[PayrollRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (4, 5))
                    BEGIN
                        THROW 51040, 'acct.PayrollRun posted or reversed records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (4, 5)
                      AND (
                          NOT (d.[Status] = 4 AND i.[Status] = 5)
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[RunNo] <> d.[RunNo]
                          OR i.[FiscalYearId] <> d.[FiscalYearId]
                          OR i.[AccountingPeriodId] <> d.[AccountingPeriodId]
                          OR i.[RunKind] <> d.[RunKind]
                          OR i.[PayDate] <> d.[PayDate]
                          OR i.[CurrencyCode] <> d.[CurrencyCode]
                          OR i.[RuleVersionId] <> d.[RuleVersionId]
                          OR i.[ActivationId] <> d.[ActivationId]
                          OR i.[EmployerSscExpenseAccountId] <> d.[EmployerSscExpenseAccountId]
                          OR i.[NetPayrollPayableAccountId] <> d.[NetPayrollPayableAccountId]
                          OR i.[SscPayableAccountId] <> d.[SscPayableAccountId]
                          OR i.[IncomeTaxPayableAccountId] <> d.[IncomeTaxPayableAccountId]
                          OR i.[OtherDeductionsPayableAccountId] <> d.[OtherDeductionsPayableAccountId]
                          OR i.[EmployeeCount] <> d.[EmployeeCount]
                          OR i.[TotalGrossSalary] <> d.[TotalGrossSalary]
                          OR i.[TotalEmployeeSsc] <> d.[TotalEmployeeSsc]
                          OR i.[TotalEmployerSsc] <> d.[TotalEmployerSsc]
                          OR i.[TotalIncomeTax] <> d.[TotalIncomeTax]
                          OR i.[TotalOtherDeductions] <> d.[TotalOtherDeductions]
                          OR i.[TotalNetPay] <> d.[TotalNetPay]
                          OR (i.[WorkflowApprovalId] <> d.[WorkflowApprovalId] OR (i.[WorkflowApprovalId] IS NULL AND d.[WorkflowApprovalId] IS NOT NULL) OR (i.[WorkflowApprovalId] IS NOT NULL AND d.[WorkflowApprovalId] IS NULL))
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR i.[CommandId] <> d.[CommandId]
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[CalculatedByUserId] <> d.[CalculatedByUserId] OR (i.[CalculatedByUserId] IS NULL AND d.[CalculatedByUserId] IS NOT NULL) OR (i.[CalculatedByUserId] IS NOT NULL AND d.[CalculatedByUserId] IS NULL))
                          OR (i.[CalculatedAtUtc] <> d.[CalculatedAtUtc] OR (i.[CalculatedAtUtc] IS NULL AND d.[CalculatedAtUtc] IS NOT NULL) OR (i.[CalculatedAtUtc] IS NOT NULL AND d.[CalculatedAtUtc] IS NULL))
                          OR (i.[ApprovedByUserId] <> d.[ApprovedByUserId] OR (i.[ApprovedByUserId] IS NULL AND d.[ApprovedByUserId] IS NOT NULL) OR (i.[ApprovedByUserId] IS NOT NULL AND d.[ApprovedByUserId] IS NULL))
                          OR (i.[ApprovedAtUtc] <> d.[ApprovedAtUtc] OR (i.[ApprovedAtUtc] IS NULL AND d.[ApprovedAtUtc] IS NOT NULL) OR (i.[ApprovedAtUtc] IS NOT NULL AND d.[ApprovedAtUtc] IS NULL))
                          OR (i.[PostedByUserId] <> d.[PostedByUserId] OR (i.[PostedByUserId] IS NULL AND d.[PostedByUserId] IS NOT NULL) OR (i.[PostedByUserId] IS NOT NULL AND d.[PostedByUserId] IS NULL))
                          OR (i.[PostedAtUtc] <> d.[PostedAtUtc] OR (i.[PostedAtUtc] IS NULL AND d.[PostedAtUtc] IS NOT NULL) OR (i.[PostedAtUtc] IS NOT NULL AND d.[PostedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51040, 'acct.PayrollRun posted or reversed records are immutable except for governed Posted-to-Reversed transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PayrollRunLine_ImmutableFinalized]
            ON [acct].[PayrollRunLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[PayrollRun] AS pr
                        ON pr.[CompanyId] = d.[CompanyId]
                       AND pr.[Id] = d.[PayrollRunId]
                    WHERE pr.[Status] IN (3, 4, 5, 6)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[PayrollRun] AS pr
                        ON pr.[CompanyId] = i.[CompanyId]
                       AND pr.[Id] = i.[PayrollRunId]
                    WHERE pr.[Status] IN (3, 4, 5, 6)
                )
                BEGIN
                    THROW 51041, 'acct.PayrollRunLine records belonging to an approved, posted, reversed, or cancelled payroll run are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_PayrollRunLine_ImmutableFinalized];
            DROP TRIGGER IF EXISTS [acct].[TR_PayrollRun_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_PayrollRegimeActivation_ImmutableRevoked];
            DROP TRIGGER IF EXISTS [acct].[TR_PayrollStatutoryTaxBracket_ImmutableActive];
            DROP TRIGGER IF EXISTS [acct].[TR_PayrollStatutoryRuleVersion_ImmutableActive];
            """);

        migrationBuilder.DropTable(
            name: "PayrollRunLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PayrollStatutoryTaxBracket",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PayrollEmployee",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PayrollRun",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PayrollRegimeActivation",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PayrollStatutoryRuleVersion",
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
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19)");
    }
}
