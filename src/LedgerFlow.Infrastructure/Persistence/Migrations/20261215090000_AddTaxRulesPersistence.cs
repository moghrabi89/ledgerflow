using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddTaxRulesPersistence : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] CurrencyIdentityColumns = ["CompanyId", "Code"];
    private static readonly string[] TaxRateVersionIdentityColumns = ["CompanyId", "TaxCodeId", "Id"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TaxCode", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Direction = table.Column<byte>(type: "tinyint", nullable: false),
                Treatment = table.Column<byte>(type: "tinyint", nullable: false),
                SupplyLocation = table.Column<byte>(type: "tinyint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaxCode", x => x.Id);
                table.UniqueConstraint("AK_TaxCode_CompanyId_Code", x => new { x.CompanyId, x.Code });
                table.UniqueConstraint("AK_TaxCode_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_TaxCode_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(name: "CK_TaxCode_Code", schema: "acct", table: "TaxCode", sql: "LEN([Code]) BETWEEN 1 AND 20 AND REPLACE([Code], '-', '') COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^A-Z0-9_]%'");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxCode_Direction", schema: "acct", table: "TaxCode", sql: "[Direction] IN (1,2)");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxCode_SupplyLocation", schema: "acct", table: "TaxCode", sql: "[SupplyLocation] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxCode_Treatment", schema: "acct", table: "TaxCode", sql: "[Treatment] IN (1,2,3,4,5)");

        migrationBuilder.CreateTable(
            name: "TaxRateVersion", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                RatePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                RecoverablePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaxRateVersion", x => x.Id);
                table.UniqueConstraint("AK_TaxRateVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.UniqueConstraint("AK_TaxRateVersion_CompanyId_TaxCodeId_Id", x => new { x.CompanyId, x.TaxCodeId, x.Id });
                table.ForeignKey(
                    name: "FK_TaxRateVersion_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_EffectiveInterval", schema: "acct", table: "TaxRateVersion", sql: "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_RatePercent", schema: "acct", table: "TaxRateVersion", sql: "[RatePercent] BETWEEN 0 AND 100");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_RecoverablePercent", schema: "acct", table: "TaxRateVersion", sql: "[RecoverablePercent] BETWEEN 0 AND 100");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_Source", schema: "acct", table: "TaxRateVersion", sql: "LEN(LTRIM(RTRIM([Source]))) > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_Status", schema: "acct", table: "TaxRateVersion", sql: "[Status] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRateVersion_Version", schema: "acct", table: "TaxRateVersion", sql: "[Version] > 0");
        migrationBuilder.CreateIndex(
            name: "IX_TaxRateVersion_CompanyId_TaxCodeId_Version",
            schema: "acct",
            table: "TaxRateVersion",
            columns: ["CompanyId", "TaxCodeId", "Version"],
            unique: true);

        migrationBuilder.CreateTable(
            name: "JournalLineTaxFact", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                JournalEntryLineId = table.Column<long>(type: "bigint", nullable: false),
                TaxCodeId = table.Column<long>(type: "bigint", nullable: false),
                TaxRateVersionId = table.Column<long>(type: "bigint", nullable: false),
                AdjustmentKind = table.Column<byte>(type: "tinyint", nullable: false),
                PricingBasis = table.Column<byte>(type: "tinyint", nullable: false),
                TaxPointDate = table.Column<DateOnly>(type: "date", nullable: false),
                RateDate = table.Column<DateOnly>(type: "date", nullable: false),
                CurrencyCode = table.Column<string>(type: "char(3)", nullable: false, collation: "Latin1_General_100_BIN2"),
                NetAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                TaxAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                RecoverableTaxAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                NonRecoverableTaxAmount = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JournalLineTaxFact", x => x.Id);
                table.UniqueConstraint("AK_JournalLineTaxFact_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_JournalLineTaxFact_Currency_CompanyId_CurrencyCode",
                    columns: x => new { x.CompanyId, x.CurrencyCode },
                    principalSchema: "acct",
                    principalTable: "Currency",
                    principalColumns: CurrencyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineTaxFact_JournalEntryLine_CompanyId_JournalEntryLineId",
                    columns: x => new { x.CompanyId, x.JournalEntryLineId },
                    principalSchema: "acct",
                    principalTable: "JournalEntryLine",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineTaxFact_TaxCode_CompanyId_TaxCodeId",
                    columns: x => new { x.CompanyId, x.TaxCodeId },
                    principalSchema: "acct",
                    principalTable: "TaxCode",
                    principalColumns: CompanyIdentityColumns);
                table.ForeignKey(
                    name: "FK_JournalLineTaxFact_TaxRateVersion_CompanyId_TaxCodeId_TaxRateVersionId",
                    columns: x => new { x.CompanyId, x.TaxCodeId, x.TaxRateVersionId },
                    principalSchema: "acct",
                    principalTable: "TaxRateVersion",
                    principalColumns: TaxRateVersionIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineTaxFact_AdjustmentKind", schema: "acct", table: "JournalLineTaxFact", sql: "[AdjustmentKind] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineTaxFact_Amounts", schema: "acct", table: "JournalLineTaxFact", sql: "[NetAmount] > 0 AND [TaxAmount] >= 0 AND [RecoverableTaxAmount] >= 0 AND [NonRecoverableTaxAmount] >= 0 AND [RecoverableTaxAmount] + [NonRecoverableTaxAmount] = [TaxAmount]");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineTaxFact_Dates", schema: "acct", table: "JournalLineTaxFact", sql: "[RateDate] <= [TaxPointDate]");
        migrationBuilder.AddCheckConstraint(name: "CK_JournalLineTaxFact_PricingBasis", schema: "acct", table: "JournalLineTaxFact", sql: "[PricingBasis] IN (1,2)");
        migrationBuilder.CreateIndex("IX_JournalLineTaxFact_CompanyId_CurrencyCode", "JournalLineTaxFact", ["CompanyId", "CurrencyCode"], schema: "acct");
        migrationBuilder.CreateIndex(
            name: "IX_JournalLineTaxFact_CompanyId_JournalEntryLineId",
            schema: "acct",
            table: "JournalLineTaxFact",
            columns: ["CompanyId", "JournalEntryLineId"],
            unique: true);
        migrationBuilder.CreateIndex("IX_JournalLineTaxFact_CompanyId_TaxCodeId_TaxRateVersionId", "JournalLineTaxFact", ["CompanyId", "TaxCodeId", "TaxRateVersionId"], schema: "acct");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "JournalLineTaxFact", schema: "acct");
        migrationBuilder.DropTable(name: "TaxRateVersion", schema: "acct");
        migrationBuilder.DropTable(name: "TaxCode", schema: "acct");
    }
}
