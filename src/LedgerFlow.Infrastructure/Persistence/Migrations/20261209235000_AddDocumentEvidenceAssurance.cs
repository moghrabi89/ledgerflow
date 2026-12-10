using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddDocumentEvidenceAssurance : Migration
{
    private static readonly string[] CompanyIdAndDeletionRequestedByUserIdColumns =
        ["CompanyId", "DeletionRequestedByUserId"];
    private static readonly string[] CompanyIdAndIdColumns =
        ["CompanyId", "Id"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "DeletedAtUtc",
            schema: "docs",
            table: "Evidence",
            type: "datetime2(7)",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DeletionReason",
            schema: "docs",
            table: "Evidence",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "DeletionRequestedAtUtc",
            schema: "docs",
            table: "Evidence",
            type: "datetime2(7)",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MalwareScanEngine",
            schema: "docs",
            table: "EvidenceVersion",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MalwareScanSignatureVersion",
            schema: "docs",
            table: "EvidenceVersion",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<byte>(
            name: "MalwareScanStatus",
            schema: "docs",
            table: "EvidenceVersion",
            type: "tinyint",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "MalwareScannedAtUtc",
            schema: "docs",
            table: "EvidenceVersion",
            type: "datetime2(7)",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentEvidence_DeletionState",
            schema: "docs",
            table: "Evidence",
            sql: "([DeletionRequestedAtUtc] IS NULL AND [DeletionRequestedByUserId] IS NULL AND [DeletionReason] IS NULL AND [DeletedAtUtc] IS NULL) OR ([DeletionRequestedAtUtc] IS NOT NULL AND [DeletionRequestedByUserId] IS NOT NULL AND [DeletionReason] IS NOT NULL AND ([DeletedAtUtc] IS NULL OR [DeletedAtUtc] >= [DeletionRequestedAtUtc]))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_DocumentEvidenceVersion_MalwareScan",
            schema: "docs",
            table: "EvidenceVersion",
            sql: "([MalwareScanStatus] IS NULL AND [MalwareScanEngine] IS NULL AND [MalwareScanSignatureVersion] IS NULL AND [MalwareScannedAtUtc] IS NULL) OR ([MalwareScanStatus] = 0 AND [MalwareScanEngine] IS NOT NULL AND [MalwareScannedAtUtc] IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_Evidence_CompanyId_DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence",
            columns: CompanyIdAndDeletionRequestedByUserIdColumns);

        migrationBuilder.AddForeignKey(
            name: "FK_Evidence_User_CompanyId_DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence",
            columns: CompanyIdAndDeletionRequestedByUserIdColumns,
            principalSchema: "sec",
            principalTable: "User",
            principalColumns: CompanyIdAndIdColumns,
            onDelete: ReferentialAction.NoAction);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Evidence_User_CompanyId_DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropIndex(
            name: "IX_Evidence_CompanyId_DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentEvidence_DeletionState",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropCheckConstraint(
            name: "CK_DocumentEvidenceVersion_MalwareScan",
            schema: "docs",
            table: "EvidenceVersion");

        migrationBuilder.DropColumn(
            name: "DeletedAtUtc",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropColumn(
            name: "DeletionReason",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropColumn(
            name: "DeletionRequestedAtUtc",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropColumn(
            name: "DeletionRequestedByUserId",
            schema: "docs",
            table: "Evidence");

        migrationBuilder.DropColumn(
            name: "MalwareScanEngine",
            schema: "docs",
            table: "EvidenceVersion");

        migrationBuilder.DropColumn(
            name: "MalwareScanSignatureVersion",
            schema: "docs",
            table: "EvidenceVersion");

        migrationBuilder.DropColumn(
            name: "MalwareScanStatus",
            schema: "docs",
            table: "EvidenceVersion");

        migrationBuilder.DropColumn(
            name: "MalwareScannedAtUtc",
            schema: "docs",
            table: "EvidenceVersion");
    }
}
