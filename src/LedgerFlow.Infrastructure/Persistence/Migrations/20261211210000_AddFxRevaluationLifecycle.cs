using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddFxRevaluationLifecycle : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] CurrencyIdentityColumns = ["CompanyId", "Code"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");
        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5,6)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5,6)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy",
            sql: "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 6");

        migrationBuilder.CreateTable(
            name: "FxRevaluationRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RunKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                RevaluationDate = table.Column<DateOnly>(type: "date", nullable: false),
                PostingDate = table.Column<DateOnly>(type: "date", nullable: false),
                TransactionCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                BaseCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Rate = table.Column<decimal>(type: "decimal(28,12)", precision: 28, scale: 12, nullable: false),
                RateEffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                RateSource = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                RateSourceReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                ExchangeRateRecordId = table.Column<long>(type: "bigint", nullable: true),
                UnrealizedGainAccountId = table.Column<long>(type: "bigint", nullable: false),
                UnrealizedLossAccountId = table.Column<long>(type: "bigint", nullable: false),
                RequestHash = table.Column<byte[]>(type: "binary(32)", maxLength: 32, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                JournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                ReversalJournalEntryId = table.Column<long>(type: "bigint", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ReversedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReversedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FxRevaluationRun", x => x.Id);
                table.UniqueConstraint("AK_FxRevaluationRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_Currency_CompanyId_BaseCurrencyCode",
                    columns: x => new { x.CompanyId, x.BaseCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_Currency_CompanyId_TransactionCurrencyCode",
                    columns: x => new { x.CompanyId, x.TransactionCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_ExchangeRate_CompanyId_ExchangeRateRecordId",
                    columns: x => new { x.CompanyId, x.ExchangeRateRecordId },
                    principalSchema: "acct",
                    principalTable: "ExchangeRate",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_Account_CompanyId_UnrealizedGainAccountId",
                    columns: x => new { x.CompanyId, x.UnrealizedGainAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_Account_CompanyId_UnrealizedLossAccountId",
                    columns: x => new { x.CompanyId, x.UnrealizedLossAccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_JournalEntry_CompanyId_JournalEntryId",
                    columns: x => new { x.CompanyId, x.JournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationRun_JournalEntry_CompanyId_ReversalJournalEntryId",
                    columns: x => new { x.CompanyId, x.ReversalJournalEntryId },
                    principalSchema: "acct",
                    principalTable: "JournalEntry",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_CurrencyPair", schema: "acct", table: "FxRevaluationRun", sql: "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_Rate", schema: "acct", table: "FxRevaluationRun", sql: "[Rate] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_RequestHash", schema: "acct", table: "FxRevaluationRun", sql: "DATALENGTH([RequestHash]) = 32");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_Accounts", schema: "acct", table: "FxRevaluationRun", sql: "[UnrealizedGainAccountId] <> [UnrealizedLossAccountId]");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_Dates", schema: "acct", table: "FxRevaluationRun", sql: "[PostingDate] = [RevaluationDate] AND [RateEffectiveDate] <= [RevaluationDate]");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationRun_Status", schema: "acct", table: "FxRevaluationRun", sql: "[Status] IN (0,1,2)");
        migrationBuilder.AddCheckConstraint(
            name: "CK_FxRevaluationRun_Lifecycle",
            schema: "acct",
            table: "FxRevaluationRun",
            sql: "([Status] = 0 AND [JournalEntryId] IS NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                 "([Status] = 1 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NULL AND [ReversedByUserId] IS NULL AND [ReversedAtUtc] IS NULL) OR " +
                 "([Status] = 2 AND [JournalEntryId] IS NOT NULL AND [ReversalJournalEntryId] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND [ReversedAtUtc] IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationRun_CompanyId_RunKey",
            schema: "acct",
            table: "FxRevaluationRun",
            columns: ["CompanyId", "RunKey"],
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationRun_CompanyId_JournalEntryId",
            schema: "acct",
            table: "FxRevaluationRun",
            columns: ["CompanyId", "JournalEntryId"],
            unique: true,
            filter: "[JournalEntryId] IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationRun_CompanyId_ReversalJournalEntryId",
            schema: "acct",
            table: "FxRevaluationRun",
            columns: ["CompanyId", "ReversalJournalEntryId"],
            unique: true,
            filter: "[ReversalJournalEntryId] IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationRun_CompanyId_RevaluationDate_TransactionCurrencyCode",
            schema: "acct",
            table: "FxRevaluationRun",
            columns: ["CompanyId", "RevaluationDate", "TransactionCurrencyCode"]);
        migrationBuilder.CreateIndex("IX_FxRevaluationRun_CompanyId_BaseCurrencyCode", "FxRevaluationRun", ["CompanyId", "BaseCurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex("IX_FxRevaluationRun_CompanyId_TransactionCurrencyCode", "FxRevaluationRun", ["CompanyId", "TransactionCurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex("IX_FxRevaluationRun_CompanyId_ExchangeRateRecordId", "FxRevaluationRun", ["CompanyId", "ExchangeRateRecordId"], schema: "acct");
        migrationBuilder.CreateIndex("IX_FxRevaluationRun_CompanyId_UnrealizedGainAccountId", "FxRevaluationRun", ["CompanyId", "UnrealizedGainAccountId"], schema: "acct");
        migrationBuilder.CreateIndex("IX_FxRevaluationRun_CompanyId_UnrealizedLossAccountId", "FxRevaluationRun", ["CompanyId", "UnrealizedLossAccountId"], schema: "acct");

        migrationBuilder.CreateTable(
            name: "FxRevaluationLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FxRevaluationRunId = table.Column<long>(type: "bigint", nullable: false),
                SourceJournalLineCurrencyFactId = table.Column<long>(type: "bigint", nullable: false),
                ExposureKind = table.Column<byte>(type: "tinyint", nullable: false),
                OpenTransactionAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                PriorBaseCarryingAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                RevaluedBaseAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                SignedGainLossAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                IsActiveEffect = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FxRevaluationLine", x => x.Id);
                table.UniqueConstraint("AK_FxRevaluationLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_FxRevaluationLine_FxRevaluationRun_CompanyId_FxRevaluationRunId",
                    columns: x => new { x.CompanyId, x.FxRevaluationRunId },
                    principalSchema: "acct",
                    principalTable: "FxRevaluationRun",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_FxRevaluationLine_JournalLineCurrencyFact_CompanyId_SourceJournalLineCurrencyFactId",
                    columns: x => new { x.CompanyId, x.SourceJournalLineCurrencyFactId },
                    principalSchema: "acct",
                    principalTable: "JournalLineCurrencyFact",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationLine_ExposureKind", schema: "acct", table: "FxRevaluationLine", sql: "[ExposureKind] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationLine_OpenAmount", schema: "acct", table: "FxRevaluationLine", sql: "[OpenTransactionAmount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationLine_CarryingAmount", schema: "acct", table: "FxRevaluationLine", sql: "[PriorBaseCarryingAmount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationLine_RevaluedAmount", schema: "acct", table: "FxRevaluationLine", sql: "[RevaluedBaseAmount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_FxRevaluationLine_ActiveEffect", schema: "acct", table: "FxRevaluationLine", sql: "[IsActiveEffect] = 0 OR [SignedGainLossAmount] <> 0");

        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationLine_CompanyId_FxRevaluationRunId_SourceJournalLineCurrencyFactId",
            schema: "acct",
            table: "FxRevaluationLine",
            columns: ["CompanyId", "FxRevaluationRunId", "SourceJournalLineCurrencyFactId"],
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_FxRevaluationLine_CompanyId_SourceJournalLineCurrencyFactId",
            schema: "acct",
            table: "FxRevaluationLine",
            columns: ["CompanyId", "SourceJournalLineCurrencyFactId"],
            unique: true,
            filter: "[IsActiveEffect] = 1");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FxRevaluationLine",
            schema: "acct");
        migrationBuilder.DropTable(
            name: "FxRevaluationRun",
            schema: "acct");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy",
            sql: "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 5");

        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");
        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: "[JournalType] IN (1,2,3,4,5)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: "[DocumentType] IN (1,2,3,4,5)");
    }
}
