using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddBudgetingAndForecastingPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAccountIdColumns = ["CompanyId", "AccountId"];
    private static readonly string[] CompanyIdAccountingPeriodIdColumns = ["CompanyId", "AccountingPeriodId"];
    private static readonly string[] CompanyIdBranchIdColumns = ["CompanyId", "BranchId"];
    private static readonly string[] CompanyIdCostCenterIdColumns = ["CompanyId", "CostCenterId"];
    private static readonly string[] CompanyIdDepartmentIdColumns = ["CompanyId", "DepartmentId"];
    private static readonly string[] CompanyIdProfitCenterIdColumns = ["CompanyId", "ProfitCenterId"];
    private static readonly string[] CompanyIdProjectIdColumns = ["CompanyId", "ProjectId"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdBudgetCodeVersionNumberColumns = ["CompanyId", "BudgetCode", "VersionNumber"];
    private static readonly string[] CompanyIdBudgetVersionIdRevisionNoColumns = ["CompanyId", "BudgetVersionId", "RevisionNo"];
    private static readonly string[] CompanyIdBudgetVersionLineKeyColumns = ["CompanyId", "BudgetVersionId", "AccountId", "AccountingPeriodId", "DimensionKey"];
    private static readonly string[] CompanyIdBudgetRevisionLineKeyColumns = ["CompanyId", "BudgetRevisionId", "AccountId", "AccountingPeriodId", "DimensionKey"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "BudgetVersion",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                BudgetCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                WarningThresholdPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 85.00m),
                ExceededThresholdPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 100.00m),
                TotalPlannedAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                WorkflowApprovalRequestId = table.Column<long>(type: "bigint", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ApprovedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LockedByUserId = table.Column<long>(type: "bigint", nullable: true),
                LockedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SupersededAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BudgetVersion", x => x.Id);
                table.UniqueConstraint("AK_BudgetVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_BudgetVersion_Kind", "[Kind] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_BudgetVersion_Status", "[Status] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_BudgetVersion_Thresholds", "[WarningThresholdPercent] > 0 AND [ExceededThresholdPercent] >= [WarningThresholdPercent]");
                table.CheckConstraint("CK_BudgetVersion_TotalPlannedAmount", "[TotalPlannedAmount] >= 0");
                table.CheckConstraint("CK_BudgetVersion_VersionNumber", "[VersionNumber] >= 1");
                table.ForeignKey(
                    name: "FK_BudgetVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BudgetVersion_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BudgetLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BudgetVersionId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: false),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ProjectId = table.Column<long>(type: "bigint", nullable: true),
                ProfitCenterId = table.Column<long>(type: "bigint", nullable: true),
                DimensionKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                PlannedAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BudgetLine", x => x.Id);
                table.CheckConstraint("CK_BudgetLine_PlannedAmount", "[PlannedAmount] >= 0");
                table.ForeignKey(
                    name: "FK_BudgetLine_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_Branch_CompanyId_BranchId",
                    columns: x => new { x.CompanyId, x.BranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_BudgetVersion_CompanyId_BudgetVersionId",
                    columns: x => new { x.CompanyId, x.BudgetVersionId },
                    principalSchema: "acct",
                    principalTable: "BudgetVersion",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_CostCenter_CompanyId_CostCenterId",
                    columns: x => new { x.CompanyId, x.CostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_Department_CompanyId_DepartmentId",
                    columns: x => new { x.CompanyId, x.DepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_ProfitCenter_CompanyId_ProfitCenterId",
                    columns: x => new { x.CompanyId, x.ProfitCenterId },
                    principalSchema: "acct",
                    principalTable: "ProfitCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetLine_Project_CompanyId_ProjectId",
                    columns: x => new { x.CompanyId, x.ProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "BudgetRevision",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BudgetVersionId = table.Column<long>(type: "bigint", nullable: false),
                RevisionNo = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                NetDeltaAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                WorkflowApprovalRequestId = table.Column<long>(type: "bigint", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ApprovedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BudgetRevision", x => x.Id);
                table.UniqueConstraint("AK_BudgetRevision_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_BudgetRevision_Kind", "[Kind] BETWEEN 1 AND 3");
                table.CheckConstraint("CK_BudgetRevision_RevisionNo", "[RevisionNo] >= 1");
                table.CheckConstraint("CK_BudgetRevision_Status", "[Status] IN (1, 2)");
                table.CheckConstraint("CK_BudgetRevision_TransferZeroNet", "([Kind] <> 1 OR [NetDeltaAmount] = 0)");
                table.ForeignKey(
                    name: "FK_BudgetRevision_BudgetVersion_CompanyId_BudgetVersionId",
                    columns: x => new { x.CompanyId, x.BudgetVersionId },
                    principalSchema: "acct",
                    principalTable: "BudgetVersion",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "BudgetRevisionLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BudgetRevisionId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: false),
                BranchId = table.Column<long>(type: "bigint", nullable: true),
                DepartmentId = table.Column<long>(type: "bigint", nullable: true),
                CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                ProjectId = table.Column<long>(type: "bigint", nullable: true),
                ProfitCenterId = table.Column<long>(type: "bigint", nullable: true),
                DimensionKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                PreviousAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                DeltaAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NewAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BudgetRevisionLine", x => x.Id);
                table.CheckConstraint("CK_BudgetRevisionLine_Amounts", "[DeltaAmount] <> 0 AND [NewAmount] >= 0 AND [PreviousAmount] >= 0");
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_Branch_CompanyId_BranchId",
                    columns: x => new { x.CompanyId, x.BranchId },
                    principalSchema: "acct",
                    principalTable: "Branch",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_BudgetRevision_CompanyId_BudgetRevisionId",
                    columns: x => new { x.CompanyId, x.BudgetRevisionId },
                    principalSchema: "acct",
                    principalTable: "BudgetRevision",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_CostCenter_CompanyId_CostCenterId",
                    columns: x => new { x.CompanyId, x.CostCenterId },
                    principalSchema: "acct",
                    principalTable: "CostCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_Department_CompanyId_DepartmentId",
                    columns: x => new { x.CompanyId, x.DepartmentId },
                    principalSchema: "acct",
                    principalTable: "Department",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_ProfitCenter_CompanyId_ProfitCenterId",
                    columns: x => new { x.CompanyId, x.ProfitCenterId },
                    principalSchema: "acct",
                    principalTable: "ProfitCenter",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_BudgetRevisionLine_Project_CompanyId_ProjectId",
                    columns: x => new { x.CompanyId, x.ProjectId },
                    principalSchema: "acct",
                    principalTable: "Project",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_AccountId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_AccountingPeriodId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdAccountingPeriodIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_BranchId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_CostCenterId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_DepartmentId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdProfitCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetLine_CompanyId_ProjectId",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_BudgetLine_Company_Version_Account_Period_DimKey",
            schema: "acct",
            table: "BudgetLine",
            columns: CompanyIdBudgetVersionLineKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_BudgetRevision_Company_Version_RevNo",
            schema: "acct",
            table: "BudgetRevision",
            columns: CompanyIdBudgetVersionIdRevisionNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_AccountId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_AccountingPeriodId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdAccountingPeriodIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_BranchId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_CostCenterId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_DepartmentId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdProfitCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetRevisionLine_CompanyId_ProjectId",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_BudgetRevisionLine_Company_Revision_Account_Period_DimKey",
            schema: "acct",
            table: "BudgetRevisionLine",
            columns: CompanyIdBudgetRevisionLineKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BudgetVersion_CompanyId_FiscalYearId",
            schema: "acct",
            table: "BudgetVersion",
            columns: CompanyIdFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_BudgetVersion_Company_Code_Version",
            schema: "acct",
            table: "BudgetVersion",
            columns: CompanyIdBudgetCodeVersionNumberColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BudgetVersion_ImmutableApproved]
            ON [acct].[BudgetVersion]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (2, 3, 4))
                    BEGIN
                        THROW 51033, 'acct.BudgetVersion approved, locked, or superseded records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (2, 3, 4)
                      AND (
                          NOT (
                              (d.[Status] = 2 AND i.[Status] = 3
                               AND (i.[SupersededAtUtc] = d.[SupersededAtUtc] OR (i.[SupersededAtUtc] IS NULL AND d.[SupersededAtUtc] IS NULL)))
                              OR
                              (d.[Status] IN (2, 3) AND i.[Status] = 4
                               AND (i.[LockedByUserId] = d.[LockedByUserId] OR (i.[LockedByUserId] IS NULL AND d.[LockedByUserId] IS NULL))
                               AND (i.[LockedAtUtc] = d.[LockedAtUtc] OR (i.[LockedAtUtc] IS NULL AND d.[LockedAtUtc] IS NULL)))
                          )
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[FiscalYearId] <> d.[FiscalYearId]
                          OR i.[BudgetCode] <> d.[BudgetCode]
                          OR i.[NameEn] <> d.[NameEn]
                          OR i.[NameAr] <> d.[NameAr]
                          OR i.[Kind] <> d.[Kind]
                          OR i.[VersionNumber] <> d.[VersionNumber]
                          OR i.[WarningThresholdPercent] <> d.[WarningThresholdPercent]
                          OR i.[ExceededThresholdPercent] <> d.[ExceededThresholdPercent]
                          OR i.[TotalPlannedAmount] <> d.[TotalPlannedAmount]
                          OR (i.[ContentSha256] <> d.[ContentSha256] OR (i.[ContentSha256] IS NULL AND d.[ContentSha256] IS NOT NULL) OR (i.[ContentSha256] IS NOT NULL AND d.[ContentSha256] IS NULL))
                          OR (i.[Notes] <> d.[Notes] OR (i.[Notes] IS NULL AND d.[Notes] IS NOT NULL) OR (i.[Notes] IS NOT NULL AND d.[Notes] IS NULL))
                          OR (i.[WorkflowApprovalRequestId] <> d.[WorkflowApprovalRequestId] OR (i.[WorkflowApprovalRequestId] IS NULL AND d.[WorkflowApprovalRequestId] IS NOT NULL) OR (i.[WorkflowApprovalRequestId] IS NOT NULL AND d.[WorkflowApprovalRequestId] IS NULL))
                          OR i.[CommandId] <> d.[CommandId]
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[ApprovedByUserId] <> d.[ApprovedByUserId] OR (i.[ApprovedByUserId] IS NULL AND d.[ApprovedByUserId] IS NOT NULL) OR (i.[ApprovedByUserId] IS NOT NULL AND d.[ApprovedByUserId] IS NULL))
                          OR (i.[ApprovedAtUtc] <> d.[ApprovedAtUtc] OR (i.[ApprovedAtUtc] IS NULL AND d.[ApprovedAtUtc] IS NOT NULL) OR (i.[ApprovedAtUtc] IS NOT NULL AND d.[ApprovedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51033, 'acct.BudgetVersion approved, locked, or superseded records are immutable except for governed Approved-to-Locked or Superseded status transitions.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BudgetLine_ImmutableApproved]
            ON [acct].[BudgetLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[BudgetVersion] AS bv
                        ON bv.[CompanyId] = d.[CompanyId]
                       AND bv.[Id] = d.[BudgetVersionId]
                    WHERE bv.[Status] IN (2, 3, 4)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[BudgetVersion] AS bv
                        ON bv.[CompanyId] = i.[CompanyId]
                       AND bv.[Id] = i.[BudgetVersionId]
                    WHERE bv.[Status] IN (2, 3, 4)
                )
                BEGIN
                    THROW 51034, 'acct.BudgetLine records belonging to an approved, locked, or superseded budget version are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BudgetRevision_ImmutableApproved]
            ON [acct].[BudgetRevision]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = 2)
                BEGIN
                    THROW 51035, 'acct.BudgetRevision approved records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BudgetRevisionLine_ImmutableApproved]
            ON [acct].[BudgetRevisionLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[BudgetRevision] AS br
                        ON br.[CompanyId] = d.[CompanyId]
                       AND br.[Id] = d.[BudgetRevisionId]
                    WHERE br.[Status] = 2
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[BudgetRevision] AS br
                        ON br.[CompanyId] = i.[CompanyId]
                       AND br.[Id] = i.[BudgetRevisionId]
                    WHERE br.[Status] = 2
                )
                BEGIN
                    THROW 51036, 'acct.BudgetRevisionLine records belonging to an approved budget revision are immutable and cannot be inserted, modified, or deleted.', 1;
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
            DROP TRIGGER IF EXISTS [acct].[TR_BudgetRevisionLine_ImmutableApproved];
            DROP TRIGGER IF EXISTS [acct].[TR_BudgetRevision_ImmutableApproved];
            DROP TRIGGER IF EXISTS [acct].[TR_BudgetLine_ImmutableApproved];
            DROP TRIGGER IF EXISTS [acct].[TR_BudgetVersion_ImmutableApproved];
            """);

        migrationBuilder.DropTable(
            name: "BudgetLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BudgetRevisionLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BudgetRevision",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BudgetVersion",
            schema: "acct");
    }
}
