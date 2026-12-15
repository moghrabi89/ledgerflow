using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddTaxDocumentPosting : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] TaxAccountColumns = ["CompanyId", "TaxAccountId"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ReplaceDocumentTypeConstraints(migrationBuilder, includeTaxDocument: true);

        migrationBuilder.AddColumn<long>(
            name: "TaxAccountId",
            schema: "acct",
            table: "TaxCode",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateIndex("IX_TaxCode_CompanyId_TaxAccountId", "TaxCode", TaxAccountColumns, schema: "acct");

        migrationBuilder.AddForeignKey(
            name: "FK_TaxCode_Account_CompanyId_TaxAccountId",
            schema: "acct",
            table: "TaxCode",
            columns: TaxAccountColumns,
            principalSchema: "acct",
            principalTable: "Account",
            principalColumns: CompanyIdentityColumns);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_TaxCode_Account_CompanyId_TaxAccountId",
            schema: "acct",
            table: "TaxCode");

        migrationBuilder.DropIndex(
            name: "IX_TaxCode_CompanyId_TaxAccountId",
            schema: "acct",
            table: "TaxCode");

        migrationBuilder.DropColumn(
            name: "TaxAccountId",
            schema: "acct",
            table: "TaxCode");

        ReplaceDocumentTypeConstraints(migrationBuilder, includeTaxDocument: false);
    }

    private static void ReplaceDocumentTypeConstraints(MigrationBuilder migrationBuilder, bool includeTaxDocument)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry");
        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_Type",
            schema: "acct",
            table: "JournalEntry",
            sql: includeTaxDocument ? "[JournalType] IN (1,2,3,4,5,6,7)" : "[JournalType] IN (1,2,3,4,5,6)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentSequence_Type",
            schema: "acct",
            table: "DocumentSequence",
            sql: includeTaxDocument ? "[DocumentType] IN (1,2,3,4,5,6,7)" : "[DocumentType] IN (1,2,3,4,5,6)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy");
        migrationBuilder.AddCheckConstraint(
            name: "CK_DimensionPolicy_DocumentType",
            schema: "acct",
            table: "DimensionPolicy",
            sql: includeTaxDocument ? "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 7" : "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 6");
    }
}
