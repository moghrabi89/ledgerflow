using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddTaxAndDocumentIndexHardening : Migration
{
    private static readonly string[] CompanyFingerprintColumns =
    [
        "CompanyId",
        "Fingerprint"
    ];

    private static readonly string[] SupplierNormalizedNumberColumns =
    [
        "CompanyId",
        "SupplierPartyId",
        "NormalizedNumber"
    ];

    private static readonly string[] CustomerNormalizedNumberColumns =
    [
        "CompanyId",
        "CustomerPartyId",
        "NormalizedNumber"
    ];

    private static readonly string[] CompanyFiscalYearColumns =
    [
        "CompanyId",
        "FiscalYearId"
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "IX_SupplierDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "SupplierDocument");

        migrationBuilder.DropIndex(
            name: "IX_SupplierDocument_CompanyId_SupplierPartyId_NormalizedNumber",
            schema: "acct",
            table: "SupplierDocument");

        migrationBuilder.DropIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_NormalizedNumber",
            schema: "acct",
            table: "CustomerDocument");

        migrationBuilder.DropIndex(
            name: "IX_CustomerDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "CustomerDocument");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "SupplierDocument",
            columns: CompanyFingerprintColumns,
            unique: true,
            filter: "[Status] <> 3");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierDocument_CompanyId_SupplierPartyId_NormalizedNumber",
            schema: "acct",
            table: "SupplierDocument",
            columns: SupplierNormalizedNumberColumns,
            unique: true,
            filter: "[Status] <> 3");

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_NormalizedNumber",
            schema: "acct",
            table: "CustomerDocument",
            columns: CustomerNormalizedNumberColumns,
            unique: true,
            filter: "[Status] <> 3");

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyFingerprintColumns,
            unique: true,
            filter: "[Status] <> 3");

        migrationBuilder.CreateIndex(
            name: "UX_CorporateTaxProvision_Company_FiscalYear_Active",
            schema: "acct",
            table: "CorporateTaxProvision",
            columns: CompanyFiscalYearColumns,
            unique: true,
            filter: "[Status] IN (1, 2, 4)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "IX_SupplierDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "SupplierDocument");

        migrationBuilder.DropIndex(
            name: "IX_SupplierDocument_CompanyId_SupplierPartyId_NormalizedNumber",
            schema: "acct",
            table: "SupplierDocument");

        migrationBuilder.DropIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_NormalizedNumber",
            schema: "acct",
            table: "CustomerDocument");

        migrationBuilder.DropIndex(
            name: "IX_CustomerDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "CustomerDocument");

        migrationBuilder.DropIndex(
            name: "UX_CorporateTaxProvision_Company_FiscalYear_Active",
            schema: "acct",
            table: "CorporateTaxProvision");

        migrationBuilder.CreateIndex(
            name: "IX_SupplierDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "SupplierDocument",
            columns: CompanyFingerprintColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_SupplierDocument_CompanyId_SupplierPartyId_NormalizedNumber",
            schema: "acct",
            table: "SupplierDocument",
            columns: SupplierNormalizedNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_CustomerPartyId_NormalizedNumber",
            schema: "acct",
            table: "CustomerDocument",
            columns: CustomerNormalizedNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CustomerDocument_CompanyId_Fingerprint",
            schema: "acct",
            table: "CustomerDocument",
            columns: CompanyFingerprintColumns,
            unique: true);
    }
}
