using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddCurrencyPersistenceFoundation : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] CurrencyIdentityColumns = ["CompanyId", "Code"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Currency", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Scale = table.Column<byte>(type: "tinyint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Currency", x => x.Id);
                table.UniqueConstraint("AK_Currency_CompanyId_Code", x => new { x.CompanyId, x.Code });
                table.UniqueConstraint("AK_Currency_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_Currency_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(name: "CK_Currency_Code", schema: "acct", table: "Currency", sql: "DATALENGTH([Code]) = 3 AND [Code] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z]%'");
        migrationBuilder.AddCheckConstraint(name: "CK_Currency_Scale", schema: "acct", table: "Currency", sql: "[Scale] BETWEEN 0 AND 6");
        migrationBuilder.AddCheckConstraint(name: "CK_Currency_JodScale", schema: "acct", table: "Currency", sql: "[Code] <> 'JOD' OR [Scale] = 3");

        migrationBuilder.Sql(
            """
            INSERT INTO [acct].[Currency] ([CompanyId], [Code], [Scale], [IsActive], [CreatedAtUtc])
            SELECT [Id], [BaseCurrencyCode], [CurrencyScale], 1, SYSUTCDATETIME()
            FROM [core].[Company] AS [company]
            WHERE NOT EXISTS
            (
                SELECT 1 FROM [acct].[Currency] AS [currency]
                WHERE [currency].[CompanyId] = [company].[Id]
                  AND [currency].[Code] = [company].[BaseCurrencyCode] COLLATE Latin1_General_100_BIN2
            );
            """);

        migrationBuilder.CreateTable(
            name: "ExchangeRate", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TransactionCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                BaseCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Rate = table.Column<decimal>(type: "decimal(28,12)", precision: 28, scale: 12, nullable: false),
                EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ExchangeRate", x => x.Id);
                table.UniqueConstraint("AK_ExchangeRate_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_ExchangeRate_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_ExchangeRate_Currency_CompanyId_BaseCurrencyCode",
                    columns: x => new { x.CompanyId, x.BaseCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_ExchangeRate_Currency_CompanyId_TransactionCurrencyCode",
                    columns: x => new { x.CompanyId, x.TransactionCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_ExchangeRate_CurrencyPair", schema: "acct", table: "ExchangeRate", sql: "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
        migrationBuilder.AddCheckConstraint(name: "CK_ExchangeRate_Rate", schema: "acct", table: "ExchangeRate", sql: "[Rate] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_ExchangeRate_Source", schema: "acct", table: "ExchangeRate", sql: "LEN(LTRIM(RTRIM([Source]))) > 0");
        migrationBuilder.CreateIndex("IX_ExchangeRate_CompanyId_BaseCurrencyCode", "ExchangeRate", ["CompanyId", "BaseCurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex("IX_ExchangeRate_CompanyId_TransactionCurrencyCode", "ExchangeRate", ["CompanyId", "TransactionCurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex(
            name: "IX_ExchangeRate_CompanyId_TransactionCurrencyCode_BaseCurrencyCode_EffectiveDate_Source_SourceReference",
            schema: "acct",
            table: "ExchangeRate",
            columns: ["CompanyId", "TransactionCurrencyCode", "BaseCurrencyCode", "EffectiveDate", "Source", "SourceReference"],
            unique: true,
            filter: "[SourceReference] IS NOT NULL");

        migrationBuilder.CreateTable(
            name: "JournalLineCurrencyFact", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryLineId = table.Column<long>(type: "bigint", nullable: false),
                TransactionCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                TransactionAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                BaseCurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Rate = table.Column<decimal>(type: "decimal(28,12)", precision: 28, scale: 12, nullable: false),
                RateEffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                RateSource = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                RateSourceReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                ExchangeRateRecordId = table.Column<long>(type: "bigint", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JournalLineCurrencyFact", x => x.Id);
                table.UniqueConstraint("AK_JournalLineCurrencyFact_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_JournalLineCurrencyFact_Currency_CompanyId_BaseCurrencyCode",
                    columns: x => new { x.CompanyId, x.BaseCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineCurrencyFact_Currency_CompanyId_TransactionCurrencyCode",
                    columns: x => new { x.CompanyId, x.TransactionCurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineCurrencyFact_ExchangeRate_CompanyId_ExchangeRateRecordId",
                    columns: x => new { x.CompanyId, x.ExchangeRateRecordId },
                    principalSchema: "acct",
                    principalTable: "ExchangeRate",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineCurrencyFact_JournalEntryLine_CompanyId_JournalEntryLineId",
                    columns: x => new { x.CompanyId, x.JournalEntryLineId },
                    principalSchema: "acct",
                    principalTable: "JournalEntryLine",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineCurrencyFact_CurrencyPair", schema: "acct", table: "JournalLineCurrencyFact", sql: "[TransactionCurrencyCode] <> [BaseCurrencyCode]");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineCurrencyFact_TransactionAmount", schema: "acct", table: "JournalLineCurrencyFact", sql: "[TransactionAmount] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineCurrencyFact_Rate", schema: "acct", table: "JournalLineCurrencyFact", sql: "[Rate] > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineCurrencyFact_Source", schema: "acct", table: "JournalLineCurrencyFact", sql: "LEN(LTRIM(RTRIM([RateSource]))) > 0");
        migrationBuilder.CreateIndex("IX_JournalLineCurrencyFact_CompanyId_BaseCurrencyCode", "JournalLineCurrencyFact", ["CompanyId", "BaseCurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex("IX_JournalLineCurrencyFact_CompanyId_ExchangeRateRecordId", "JournalLineCurrencyFact", ["CompanyId", "ExchangeRateRecordId"], schema: "acct");
        migrationBuilder.CreateIndex("IX_JournalLineCurrencyFact_CompanyId_JournalEntryLineId", "JournalLineCurrencyFact", ["CompanyId", "JournalEntryLineId"], schema: "acct", unique: true);
        migrationBuilder.CreateIndex("IX_JournalLineCurrencyFact_CompanyId_TransactionCurrencyCode", "JournalLineCurrencyFact", ["CompanyId", "TransactionCurrencyCode"], schema: "acct");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("JournalLineCurrencyFact", "acct");
        migrationBuilder.DropTable("ExchangeRate", "acct");
        migrationBuilder.DropTable("Currency", "acct");
    }
}
