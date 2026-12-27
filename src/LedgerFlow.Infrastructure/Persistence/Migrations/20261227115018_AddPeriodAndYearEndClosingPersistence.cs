using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPeriodAndYearEndClosingPersistence : Migration
{
    private static readonly string[] CompanyIdAccountIdColumns = ["CompanyId", "AccountId"];
    private static readonly string[] CompanyIdAccountingPeriodIdColumns = ["CompanyId", "AccountingPeriodId"];
    private static readonly string[] CompanyIdClosingJournalEntryIdColumns = ["CompanyId", "ClosingJournalEntryId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdFiscalYearIdAccountCodeColumns = ["CompanyId", "FiscalYearId", "AccountCode"];
    private static readonly string[] CompanyIdFiscalYearIdAccountingPeriodIdInitiatedAtUtcColumns = ["CompanyId", "FiscalYearId", "AccountingPeriodId", "InitiatedAtUtc"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdPeriodCloseRunIdCapturedAtUtcColumns = ["CompanyId", "PeriodCloseRunId", "CapturedAtUtc"];
    private static readonly string[] CompanyIdPeriodCloseRunIdCodeColumns = ["CompanyId", "PeriodCloseRunId", "Code"];
    private static readonly string[] CompanyIdRetainedEarningsAccountIdColumns = ["CompanyId", "RetainedEarningsAccountId"];
    private static readonly string[] CompanyIdReversalJournalEntryIdColumns = ["CompanyId", "ReversalJournalEntryId"];
    private static readonly string[] CompanyIdYearEndCloseRunIdAccountIdColumns = ["CompanyId", "YearEndCloseRunId", "AccountId"];
    private static readonly string[] CompanyIdYearEndCloseRunIdCapturedAtUtcColumns = ["CompanyId", "YearEndCloseRunId", "CapturedAtUtc"];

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
            name: "PeriodCloseRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: false),
                Mode = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BlockingCount = table.Column<int>(type: "int", nullable: false),
                WarningCount = table.Column<int>(type: "int", nullable: false),
                InitiatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                InitiatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CompletedByUserId = table.Column<long>(type: "bigint", nullable: true),
                CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReopenedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReopenedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReopenReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ReopenWorkflowRequestId = table.Column<long>(type: "bigint", nullable: true),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PeriodCloseRun", x => x.Id);
                table.UniqueConstraint("AK_PeriodCloseRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PeriodCloseRun_Counts", "[BlockingCount] >= 0 AND [WarningCount] >= 0");
                table.CheckConstraint("CK_PeriodCloseRun_Mode", "[Mode] IN (1, 2)");
                table.CheckConstraint("CK_PeriodCloseRun_Status", "[Status] IN (1, 2, 3, 4)");
                table.ForeignKey(
                    name: "FK_PeriodCloseRun_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PeriodCloseRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PeriodCloseRun_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "YearEndCloseRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                RetainedEarningsAccountId = table.Column<long>(type: "bigint", nullable: false),
                ClosingJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                NetIncome = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                TotalDebit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                TotalCredit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                SnapshotSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ClosedByUserId = table.Column<long>(type: "bigint", nullable: false),
                ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ReversalReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_YearEndCloseRun", x => x.Id);
                table.UniqueConstraint("AK_YearEndCloseRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_YearEndCloseRun_Status", "[Status] IN (1, 2)");
                table.CheckConstraint("CK_YearEndCloseRun_Totals", "[TotalDebit] >= 0 AND [TotalCredit] >= 0 AND [TotalDebit] = [TotalCredit]");
                table.ForeignKey(
                    name: "FK_YearEndCloseRun_Account_CompanyId_RetainedEarningsAccountId",
                    columns: x => new { x.CompanyId, x.RetainedEarningsAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_YearEndCloseRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_YearEndCloseRun_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_YearEndCloseRun_JournalEntry_CompanyId_ClosingJournalEntryId",
                    columns: x => new { x.CompanyId, x.ClosingJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_YearEndCloseRun_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PeriodCloseChecklistItem",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PeriodCloseRunId = table.Column<long>(type: "bigint", nullable: false),
                Category = table.Column<byte>(type: "tinyint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                IsMandatoryBlocker = table.Column<bool>(type: "bit", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                VarianceAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                OpenExceptionCount = table.Column<int>(type: "int", nullable: false),
                IsCompleted = table.Column<bool>(type: "bit", nullable: false),
                Summary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                EvaluatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PeriodCloseChecklistItem", x => x.Id);
                table.CheckConstraint("CK_PeriodCloseChecklistItem_Category", "[Category] BETWEEN 1 AND 10");
                table.CheckConstraint("CK_PeriodCloseChecklistItem_Exceptions", "[OpenExceptionCount] >= 0");
                table.CheckConstraint("CK_PeriodCloseChecklistItem_Status", "[Status] IN (1, 2, 3, 4, 5)");
                table.ForeignKey(
                    name: "FK_PeriodCloseChecklistItem_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PeriodCloseChecklistItem_PeriodCloseRun_CompanyId_PeriodCloseRunId",
                    columns: x => new { x.CompanyId, x.PeriodCloseRunId },
                    principalSchema: "acct",
                    principalTable: "PeriodCloseRun",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FiscalYearOpeningBalanceSnapshot",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                YearEndCloseRunId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                AccountCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                AccountName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AccountClass = table.Column<byte>(type: "tinyint", nullable: false),
                OpeningDebit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                OpeningCredit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FiscalYearOpeningBalanceSnapshot", x => x.Id);
                table.CheckConstraint("CK_FiscalYearOpeningBalanceSnapshot_AccountClass", "[AccountClass] IN (1, 2, 3)");
                table.CheckConstraint("CK_FiscalYearOpeningBalanceSnapshot_Side", "[OpeningDebit] >= 0 AND [OpeningCredit] >= 0 AND ([OpeningDebit] = 0 OR [OpeningCredit] = 0) AND ([OpeningDebit] > 0 OR [OpeningCredit] > 0)");
                table.ForeignKey(
                    name: "FK_FiscalYearOpeningBalanceSnapshot_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FiscalYearOpeningBalanceSnapshot_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FiscalYearOpeningBalanceSnapshot_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FiscalYearOpeningBalanceSnapshot_YearEndCloseRun_CompanyId_YearEndCloseRunId",
                    columns: x => new { x.CompanyId, x.YearEndCloseRunId },
                    principalSchema: "acct",
                    principalTable: "YearEndCloseRun",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PeriodCloseAuditEvidence",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PeriodCloseRunId = table.Column<long>(type: "bigint", nullable: true),
                YearEndCloseRunId = table.Column<long>(type: "bigint", nullable: true),
                EvidenceType = table.Column<byte>(type: "tinyint", nullable: false),
                Summary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CapturedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CapturedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PeriodCloseAuditEvidence", x => x.Id);
                table.CheckConstraint("CK_PeriodCloseAuditEvidence_Owner", "([PeriodCloseRunId] IS NOT NULL OR [YearEndCloseRunId] IS NOT NULL)");
                table.CheckConstraint("CK_PeriodCloseAuditEvidence_Type", "[EvidenceType] IN (1, 2, 3, 4, 5)");
                table.ForeignKey(
                    name: "FK_PeriodCloseAuditEvidence_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PeriodCloseAuditEvidence_PeriodCloseRun_CompanyId_PeriodCloseRunId",
                    columns: x => new { x.CompanyId, x.PeriodCloseRunId },
                    principalSchema: "acct",
                    principalTable: "PeriodCloseRun",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PeriodCloseAuditEvidence_YearEndCloseRun_CompanyId_YearEndCloseRunId",
                    columns: x => new { x.CompanyId, x.YearEndCloseRunId },
                    principalSchema: "acct",
                    principalTable: "YearEndCloseRun",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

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

        migrationBuilder.CreateIndex(
            name: "IX_FiscalYearOpeningBalanceSnapshot_CompanyId_AccountId",
            schema: "acct",
            table: "FiscalYearOpeningBalanceSnapshot",
            columns: CompanyIdAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FiscalYearOpeningBalanceSnapshot_CompanyId_FiscalYearId_AccountCode",
            schema: "acct",
            table: "FiscalYearOpeningBalanceSnapshot",
            columns: CompanyIdFiscalYearIdAccountCodeColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FiscalYearOpeningBalanceSnapshot_CompanyId_YearEndCloseRunId_AccountId",
            schema: "acct",
            table: "FiscalYearOpeningBalanceSnapshot",
            columns: CompanyIdYearEndCloseRunIdAccountIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseAuditEvidence_CompanyId_PeriodCloseRunId_CapturedAtUtc",
            schema: "acct",
            table: "PeriodCloseAuditEvidence",
            columns: CompanyIdPeriodCloseRunIdCapturedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseAuditEvidence_CompanyId_YearEndCloseRunId_CapturedAtUtc",
            schema: "acct",
            table: "PeriodCloseAuditEvidence",
            columns: CompanyIdYearEndCloseRunIdCapturedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseChecklistItem_CompanyId_PeriodCloseRunId_Code",
            schema: "acct",
            table: "PeriodCloseChecklistItem",
            columns: CompanyIdPeriodCloseRunIdCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseRun_CompanyId_AccountingPeriodId",
            schema: "acct",
            table: "PeriodCloseRun",
            columns: CompanyIdAccountingPeriodIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseRun_CompanyId_CommandId",
            schema: "acct",
            table: "PeriodCloseRun",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PeriodCloseRun_CompanyId_FiscalYearId_AccountingPeriodId_InitiatedAtUtc",
            schema: "acct",
            table: "PeriodCloseRun",
            columns: CompanyIdFiscalYearIdAccountingPeriodIdInitiatedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_YearEndCloseRun_CompanyId_ClosingJournalEntryId",
            schema: "acct",
            table: "YearEndCloseRun",
            columns: CompanyIdClosingJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_YearEndCloseRun_CompanyId_CommandId",
            schema: "acct",
            table: "YearEndCloseRun",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_YearEndCloseRun_CompanyId_RetainedEarningsAccountId",
            schema: "acct",
            table: "YearEndCloseRun",
            columns: CompanyIdRetainedEarningsAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_YearEndCloseRun_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "YearEndCloseRun",
            columns: CompanyIdReversalJournalEntryIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_YearEndCloseRun_Company_FiscalYear_Active",
            schema: "acct",
            table: "YearEndCloseRun",
            columns: CompanyIdFiscalYearIdColumns,
            unique: true,
            filter: "[Status] = 1");

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_YearEndCloseRun_ImmutableFinalized]
            ON [acct].[YearEndCloseRun]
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
                        THROW 51020, 'acct.YearEndCloseRun completed or reversed records are immutable and cannot be deleted.', 1;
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
                          OR i.[FiscalYearId] <> d.[FiscalYearId]
                          OR i.[RetainedEarningsAccountId] <> d.[RetainedEarningsAccountId]
                          OR (i.[ClosingJournalEntryId] <> d.[ClosingJournalEntryId] OR (i.[ClosingJournalEntryId] IS NULL AND d.[ClosingJournalEntryId] IS NOT NULL) OR (i.[ClosingJournalEntryId] IS NOT NULL AND d.[ClosingJournalEntryId] IS NULL))
                          OR i.[NetIncome] <> d.[NetIncome]
                          OR i.[TotalDebit] <> d.[TotalDebit]
                          OR i.[TotalCredit] <> d.[TotalCredit]
                          OR i.[SnapshotSha256] <> d.[SnapshotSha256]
                          OR i.[CommandId] <> d.[CommandId]
                          OR i.[ClosedByUserId] <> d.[ClosedByUserId]
                          OR i.[ClosedAtUtc] <> d.[ClosedAtUtc]
                      )
                )
                BEGIN
                    THROW 51020, 'acct.YearEndCloseRun completed or reversed records are immutable except for governed Completed-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FiscalYearOpeningBalanceSnapshot_AppendOnly]
            ON [acct].[FiscalYearOpeningBalanceSnapshot]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51021, 'acct.FiscalYearOpeningBalanceSnapshot records are append-only and cannot be modified or deleted.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_FiscalYearOpeningBalanceSnapshot_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_YearEndCloseRun_ImmutableFinalized];
            """);

        migrationBuilder.DropTable(
            name: "FiscalYearOpeningBalanceSnapshot",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PeriodCloseAuditEvidence",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PeriodCloseChecklistItem",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "YearEndCloseRun",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "PeriodCloseRun",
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
            sql: "[JournalType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18)");
    }
}
