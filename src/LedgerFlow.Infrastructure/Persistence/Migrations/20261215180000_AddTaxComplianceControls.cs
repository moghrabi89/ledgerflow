using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddTaxComplianceControls : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] ReversalOfTaxFactColumns = ["CompanyId", "ReversalOfTaxFactId"];
    private static readonly string[] TaxPeriodStartColumns = ["CompanyId", "StartDate"];
    private static readonly string[] TaxPeriodEndColumns = ["CompanyId", "EndDate"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_JournalLineTaxFact_CompanyId_ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact",
            columns: ReversalOfTaxFactColumns,
            unique: true,
            filter: "[ReversalOfTaxFactId] IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "FK_JournalLineTaxFact_JournalLineTaxFact_CompanyId_ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact",
            columns: ReversalOfTaxFactColumns,
            principalSchema: "acct",
            principalTable: "JournalLineTaxFact",
            principalColumns: CompanyIdentityColumns);

        migrationBuilder.CreateTable(
            name: "TaxPeriod", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                StatusChangedByUserId = table.Column<long>(type: "bigint", nullable: true),
                StatusChangedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                StatusReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaxPeriod", x => x.Id);
                table.UniqueConstraint("AK_TaxPeriod_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_TaxPeriod_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(name: "CK_TaxPeriod_Interval", schema: "acct", table: "TaxPeriod", sql: "[EndDate] >= [StartDate]");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxPeriod_Status", schema: "acct", table: "TaxPeriod", sql: "[Status] IN (1,2,3)");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxPeriod_StatusChange", schema: "acct", table: "TaxPeriod", sql: "([StatusChangedByUserId] IS NULL AND [StatusChangedAtUtc] IS NULL) OR ([StatusChangedByUserId] IS NOT NULL AND [StatusChangedAtUtc] IS NOT NULL)");
        migrationBuilder.CreateIndex("IX_TaxPeriod_CompanyId_EndDate", "TaxPeriod", TaxPeriodEndColumns, schema: "acct");
        migrationBuilder.CreateIndex("IX_TaxPeriod_CompanyId_StartDate", "TaxPeriod", TaxPeriodStartColumns, schema: "acct", unique: true);

        migrationBuilder.CreateTable(
            name: "TaxRegimeActivation", schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AuthorityVerifiedOn = table.Column<DateOnly>(type: "date", nullable: false),
                ProfessionalReviewReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ReviewValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TaxRegimeActivation", x => x.Id);
                table.ForeignKey(
                    name: "FK_TaxRegimeActivation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(name: "CK_TaxRegimeActivation_AuthorityReference", schema: "acct", table: "TaxRegimeActivation", sql: "LEN(LTRIM(RTRIM([AuthorityReference]))) > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRegimeActivation_ReviewReference", schema: "acct", table: "TaxRegimeActivation", sql: "LEN(LTRIM(RTRIM([ProfessionalReviewReference]))) > 0");
        migrationBuilder.AddCheckConstraint(name: "CK_TaxRegimeActivation_Validity", schema: "acct", table: "TaxRegimeActivation", sql: "[ReviewValidUntil] >= [AuthorityVerifiedOn] AND DATEDIFF(day, [AuthorityVerifiedOn], [ReviewValidUntil]) <= 366");
        migrationBuilder.CreateIndex("IX_TaxRegimeActivation_CompanyId", "TaxRegimeActivation", "CompanyId", schema: "acct", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "TaxRegimeActivation", schema: "acct");
        migrationBuilder.DropTable(name: "TaxPeriod", schema: "acct");

        migrationBuilder.DropForeignKey(
            name: "FK_JournalLineTaxFact_JournalLineTaxFact_CompanyId_ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact");

        migrationBuilder.DropIndex(
            name: "IX_JournalLineTaxFact_CompanyId_ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact");

        migrationBuilder.DropColumn(
            name: "ReversalOfTaxFactId",
            schema: "acct",
            table: "JournalLineTaxFact");
    }
}
