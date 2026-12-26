using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddCashAndTreasuryPersistence : Migration
{
    private static readonly string[] BankReconciliationLookupColumns = ["CompanyId", "TreasuryAccountId", "StatementDate"];
    private static readonly string[] BankReconciliationMatchUniqueColumns = ["CompanyId", "JournalEntryLineId"];
    private static readonly string[] BankStatementImportUniqueColumns = ["CompanyId", "TreasuryAccountId", "FingerprintSha256"];
    private static readonly string[] BankStatementLineUniqueColumns = ["CompanyId", "BankStatementImportId", "LineNumber"];
    private static readonly string[] ChequeRegisterUniqueColumns = ["CompanyId", "TreasuryAccountId", "Direction", "ChequeNumber"];
    private static readonly string[] TreasuryAccountCodeUniqueColumns = ["CompanyId", "Code"];
    private static readonly string[] TreasuryAccountGlAccountUniqueColumns = ["CompanyId", "GlAccountId"];
    private static readonly string[] TreasuryAdjustmentUniqueColumns = ["CompanyId", "AdjustmentNumber"];
    private static readonly string[] TreasuryTransferUniqueColumns = ["CompanyId", "TransferNumber"];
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
            name: "TreasuryAccount",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                GlAccountId = table.Column<long>(type: "bigint", nullable: false),
                CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                BankName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                AccountNumberOrIban = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                SwiftBic = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                OverdraftLimit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ImprestLimit = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CustodianUserId = table.Column<long>(type: "bigint", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TreasuryAccount", x => x.Id);
                table.ForeignKey(
                    name: "FK_TreasuryAccount_Account_GlAccountId",
                    column: x => x.GlAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TreasuryAccount_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BankStatementImport",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                InboxMessageId = table.Column<long>(type: "bigint", nullable: true),
                StatementReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                FingerprintSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                StatementStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                StatementEndDate = table.Column<DateOnly>(type: "date", nullable: false),
                OpeningBalance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ClosingBalance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                LineCount = table.Column<int>(type: "int", nullable: false),
                ImportedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ImportedByUserId = table.Column<long>(type: "bigint", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BankStatementImport", x => x.Id);
                table.ForeignKey(
                    name: "FK_BankStatementImport_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankStatementImport_TreasuryAccount_TreasuryAccountId",
                    column: x => x.TreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ChequeRegister",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                Direction = table.Column<int>(type: "int", nullable: false),
                ChequeNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                PartyId = table.Column<long>(type: "bigint", nullable: true),
                VoucherId = table.Column<long>(type: "bigint", nullable: true),
                ClearingJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                IssueDate = table.Column<DateOnly>(type: "date", nullable: false),
                MaturityDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<int>(type: "int", nullable: false),
                BounceReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                ReplacementChequeId = table.Column<long>(type: "bigint", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ChequeRegister", x => x.Id);
                table.CheckConstraint("CK_ChequeRegister_Dates", "[MaturityDate] >= [IssueDate]");
                table.ForeignKey(
                    name: "FK_ChequeRegister_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ChequeRegister_TreasuryAccount_TreasuryAccountId",
                    column: x => x.TreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TreasuryAdjustment",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                AdjustmentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                TreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                OffsetAccountId = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                AdjustmentDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExchangeRate = table.Column<decimal>(type: "decimal(19,12)", precision: 19, scale: 12, nullable: false),
                BaseAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TreasuryAdjustment", x => x.Id);
                table.ForeignKey(
                    name: "FK_TreasuryAdjustment_Account_OffsetAccountId",
                    column: x => x.OffsetAccountId,
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TreasuryAdjustment_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TreasuryAdjustment_TreasuryAccount_TreasuryAccountId",
                    column: x => x.TreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TreasuryTransfer",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TransferNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceTreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                DestinationTreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                SourceAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                SourceCurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExchangeRate = table.Column<decimal>(type: "decimal(19,12)", precision: 19, scale: 12, nullable: false),
                BaseAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TreasuryTransfer", x => x.Id);
                table.CheckConstraint("CK_TreasuryTransfer_DistinctAccounts", "[SourceTreasuryAccountId] <> [DestinationTreasuryAccountId]");
                table.ForeignKey(
                    name: "FK_TreasuryTransfer_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TreasuryTransfer_TreasuryAccount_DestinationTreasuryAccountId",
                    column: x => x.DestinationTreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TreasuryTransfer_TreasuryAccount_SourceTreasuryAccountId",
                    column: x => x.SourceTreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BankReconciliation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TreasuryAccountId = table.Column<long>(type: "bigint", nullable: false),
                BankStatementImportId = table.Column<long>(type: "bigint", nullable: false),
                StatementDate = table.Column<DateOnly>(type: "date", nullable: false),
                BookBalance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                StatementClosingBalance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                OutstandingDepositsTotal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                UnpresentedChequesTotal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                Difference = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                FinalizedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                FinalizedByUserId = table.Column<long>(type: "bigint", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BankReconciliation", x => x.Id);
                table.CheckConstraint("CK_BankReconciliation_FinalizedBalanced", "[Status] <> 2 OR ([Difference] = 0 AND [FinalizedAtUtc] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_BankReconciliation_BankStatementImport_BankStatementImportId",
                    column: x => x.BankStatementImportId,
                    principalSchema: "acct",
                    principalTable: "BankStatementImport",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankReconciliation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankReconciliation_TreasuryAccount_TreasuryAccountId",
                    column: x => x.TreasuryAccountId,
                    principalSchema: "acct",
                    principalTable: "TreasuryAccount",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BankStatementLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BankStatementImportId = table.Column<long>(type: "bigint", nullable: false),
                LineNumber = table.Column<int>(type: "int", nullable: false),
                BookingDate = table.Column<DateOnly>(type: "date", nullable: false),
                ValueDate = table.Column<DateOnly>(type: "date", nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                DebitAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                CreditAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                SignedAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                RunningBalance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                Status = table.Column<int>(type: "int", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BankStatementLine", x => x.Id);
                table.ForeignKey(
                    name: "FK_BankStatementLine_BankStatementImport_BankStatementImportId",
                    column: x => x.BankStatementImportId,
                    principalSchema: "acct",
                    principalTable: "BankStatementImport",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankStatementLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BankReconciliationMatch",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BankReconciliationId = table.Column<long>(type: "bigint", nullable: false),
                BankStatementLineId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryLineId = table.Column<long>(type: "bigint", nullable: false),
                MatchedAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                MatchEvidence = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BankReconciliationMatch", x => x.Id);
                table.ForeignKey(
                    name: "FK_BankReconciliationMatch_BankReconciliation_BankReconciliationId",
                    column: x => x.BankReconciliationId,
                    principalSchema: "acct",
                    principalTable: "BankReconciliation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankReconciliationMatch_BankStatementLine_BankStatementLineId",
                    column: x => x.BankStatementLineId,
                    principalSchema: "acct",
                    principalTable: "BankStatementLine",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankReconciliationMatch_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BankReconciliationMatch_JournalEntryLine_JournalEntryLineId",
                    column: x => x.JournalEntryLineId,
                    principalSchema: "acct",
                    principalTable: "JournalEntryLine",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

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

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliation_BankStatementImportId",
            schema: "acct",
            table: "BankReconciliation",
            column: "BankStatementImportId");

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliation_CompanyId_TreasuryAccountId_StatementDate",
            schema: "acct",
            table: "BankReconciliation",
            columns: BankReconciliationLookupColumns);

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliation_TreasuryAccountId",
            schema: "acct",
            table: "BankReconciliation",
            column: "TreasuryAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliationMatch_BankReconciliationId",
            schema: "acct",
            table: "BankReconciliationMatch",
            column: "BankReconciliationId");

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliationMatch_BankStatementLineId",
            schema: "acct",
            table: "BankReconciliationMatch",
            column: "BankStatementLineId");

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliationMatch_CompanyId_JournalEntryLineId",
            schema: "acct",
            table: "BankReconciliationMatch",
            columns: BankReconciliationMatchUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BankReconciliationMatch_JournalEntryLineId",
            schema: "acct",
            table: "BankReconciliationMatch",
            column: "JournalEntryLineId");

        migrationBuilder.CreateIndex(
            name: "IX_BankStatementImport_CompanyId_TreasuryAccountId_FingerprintSha256",
            schema: "acct",
            table: "BankStatementImport",
            columns: BankStatementImportUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BankStatementImport_TreasuryAccountId",
            schema: "acct",
            table: "BankStatementImport",
            column: "TreasuryAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_BankStatementLine_BankStatementImportId",
            schema: "acct",
            table: "BankStatementLine",
            column: "BankStatementImportId");

        migrationBuilder.CreateIndex(
            name: "IX_BankStatementLine_CompanyId_BankStatementImportId_LineNumber",
            schema: "acct",
            table: "BankStatementLine",
            columns: BankStatementLineUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ChequeRegister_CompanyId_TreasuryAccountId_Direction_ChequeNumber",
            schema: "acct",
            table: "ChequeRegister",
            columns: ChequeRegisterUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ChequeRegister_TreasuryAccountId",
            schema: "acct",
            table: "ChequeRegister",
            column: "TreasuryAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAccount_CompanyId_Code",
            schema: "acct",
            table: "TreasuryAccount",
            columns: TreasuryAccountCodeUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAccount_CompanyId_GlAccountId",
            schema: "acct",
            table: "TreasuryAccount",
            columns: TreasuryAccountGlAccountUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAccount_GlAccountId",
            schema: "acct",
            table: "TreasuryAccount",
            column: "GlAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAdjustment_CompanyId_AdjustmentNumber",
            schema: "acct",
            table: "TreasuryAdjustment",
            columns: TreasuryAdjustmentUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAdjustment_OffsetAccountId",
            schema: "acct",
            table: "TreasuryAdjustment",
            column: "OffsetAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryAdjustment_TreasuryAccountId",
            schema: "acct",
            table: "TreasuryAdjustment",
            column: "TreasuryAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryTransfer_CompanyId_TransferNumber",
            schema: "acct",
            table: "TreasuryTransfer",
            columns: TreasuryTransferUniqueColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryTransfer_DestinationTreasuryAccountId",
            schema: "acct",
            table: "TreasuryTransfer",
            column: "DestinationTreasuryAccountId");

        migrationBuilder.CreateIndex(
            name: "IX_TreasuryTransfer_SourceTreasuryAccountId",
            schema: "acct",
            table: "TreasuryTransfer",
            column: "SourceTreasuryAccountId");

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliation_ImmutableFinalized]
            ON [acct].[BankReconciliation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = 2)
                    BEGIN
                        THROW 51013, 'acct.BankReconciliation finalized records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                      AND (
                          i.[Status] <> 3
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[TreasuryAccountId] <> d.[TreasuryAccountId]
                          OR i.[BankStatementImportId] <> d.[BankStatementImportId]
                          OR i.[StatementDate] <> d.[StatementDate]
                          OR i.[BookBalance] <> d.[BookBalance]
                          OR i.[StatementClosingBalance] <> d.[StatementClosingBalance]
                          OR i.[OutstandingDepositsTotal] <> d.[OutstandingDepositsTotal]
                          OR i.[UnpresentedChequesTotal] <> d.[UnpresentedChequesTotal]
                          OR i.[Difference] <> d.[Difference]
                          OR (i.[FinalizedAtUtc] <> d.[FinalizedAtUtc] OR (i.[FinalizedAtUtc] IS NULL AND d.[FinalizedAtUtc] IS NOT NULL) OR (i.[FinalizedAtUtc] IS NOT NULL AND d.[FinalizedAtUtc] IS NULL))
                          OR (i.[FinalizedByUserId] <> d.[FinalizedByUserId] OR (i.[FinalizedByUserId] IS NULL AND d.[FinalizedByUserId] IS NOT NULL) OR (i.[FinalizedByUserId] IS NOT NULL AND d.[FinalizedByUserId] IS NULL))
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51013, 'acct.BankReconciliation finalized records are immutable except for governed Finalized-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliationMatch_ImmutableFinalized]
            ON [acct].[BankReconciliationMatch]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = d.[CompanyId]
                       AND br.[Id] = d.[BankReconciliationId]
                    WHERE br.[Status] = 2
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = i.[CompanyId]
                       AND br.[Id] = i.[BankReconciliationId]
                    WHERE br.[Status] = 2
                )
                BEGIN
                    THROW 51014, 'acct.BankReconciliationMatch records belonging to a finalized bank reconciliation are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_BankReconciliationMatch_ImmutableFinalized];
            DROP TRIGGER IF EXISTS [acct].[TR_BankReconciliation_ImmutableFinalized];
            """);

        migrationBuilder.DropTable(
            name: "BankReconciliationMatch",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ChequeRegister",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "TreasuryAdjustment",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "TreasuryTransfer",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BankReconciliation",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BankStatementLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "BankStatementImport",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "TreasuryAccount",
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
            sql: "[JournalType] IN (1,2,3,4,5,6,7)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6,7)");
    }
}
