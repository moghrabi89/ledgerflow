using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddDocumentEvidencePersistence : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAndCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndGovernedRecordIdColumns = ["CompanyId", "PrivacyGovernedRecordId"];
    private static readonly string[] EvidenceLookupColumns = ["CompanyId", "PrivacyGovernedRecordId", "DocumentType"];
    private static readonly string[] CompanyIdAndDocumentEvidenceIdColumns = ["CompanyId", "DocumentEvidenceId"];
    private static readonly string[] EvidenceVersionNaturalKeyColumns = ["CompanyId", "DocumentEvidenceId", "VersionNumber"];
    private static readonly string[] CompanyIdAndStorageKeyColumns = ["CompanyId", "StorageKey"];
    private static readonly string[] CompanyIdAndUploadedByUserIdColumns = ["CompanyId", "UploadedByUserId"];
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "docs");

        migrationBuilder.CreateTable(
            name: "Evidence",
            schema: "docs",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PrivacyGovernedRecordId = table.Column<long>(type: "bigint", nullable: false),
                DocumentType = table.Column<string>(
                    type: "nvarchar(100)",
                    maxLength: 100,
                    nullable: false,
                    collation: "Latin1_General_100_BIN2"),
                Classification = table.Column<byte>(type: "tinyint", nullable: false),
                RetentionUntil = table.Column<DateOnly>(type: "date", nullable: false),
                CurrentVersionNumber = table.Column<int>(type: "int", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(
                    type: "datetime2(7)",
                    nullable: false,
                    defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(
                    type: "rowversion",
                    rowVersion: true,
                    nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Evidence", x => x.Id);
                table.UniqueConstraint(
                    "AK_Evidence_CompanyId_Id",
                    x => new { x.CompanyId, x.Id });
                table.CheckConstraint(
                    "CK_DocumentEvidence_Classification",
                    "[Classification] BETWEEN 0 AND 4");
                table.CheckConstraint(
                    "CK_DocumentEvidence_CurrentVersion",
                    "[CurrentVersionNumber] > 0");
                table.ForeignKey(
                    name: "FK_Evidence_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Evidence_GovernedRecord_CompanyId_PrivacyGovernedRecordId",
                    columns: x => new { x.CompanyId, x.PrivacyGovernedRecordId },
                    principalSchema: "privacy",
                    principalTable: "GovernedRecord",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Evidence_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "EvidenceVersion",
            schema: "docs",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                DocumentEvidenceId = table.Column<long>(type: "bigint", nullable: false),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                FileName = table.Column<string>(
                    type: "nvarchar(255)",
                    maxLength: 255,
                    nullable: false),
                ContentType = table.Column<string>(
                    type: "nvarchar(200)",
                    maxLength: 200,
                    nullable: false),
                ContentLengthBytes = table.Column<long>(type: "bigint", nullable: false),
                ContentHashSha256 = table.Column<string>(
                    type: "nvarchar(64)",
                    maxLength: 64,
                    nullable: false,
                    collation: "Latin1_General_100_BIN2"),
                StorageKey = table.Column<string>(
                    type: "nvarchar(200)",
                    maxLength: 200,
                    nullable: false,
                    collation: "Latin1_General_100_BIN2"),
                UploadedByUserId = table.Column<long>(type: "bigint", nullable: false),
                UploadedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EvidenceVersion", x => x.Id);
                table.CheckConstraint(
                    "CK_DocumentEvidenceVersion_Hash",
                    "LEN([ContentHashSha256]) = 64");
                table.CheckConstraint(
                    "CK_DocumentEvidenceVersion_Length",
                    "[ContentLengthBytes] > 0");
                table.CheckConstraint(
                    "CK_DocumentEvidenceVersion_Number",
                    "[VersionNumber] > 0");
                table.ForeignKey(
                    name: "FK_EvidenceVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_EvidenceVersion_Evidence_CompanyId_DocumentEvidenceId",
                    columns: x => new { x.CompanyId, x.DocumentEvidenceId },
                    principalSchema: "docs",
                    principalTable: "Evidence",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_EvidenceVersion_User_CompanyId_UploadedByUserId",
                    columns: x => new { x.CompanyId, x.UploadedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Evidence_CompanyId_CreatedByUserId",
            schema: "docs",
            table: "Evidence",
            columns: CompanyIdAndCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Evidence_CompanyId_PrivacyGovernedRecordId",
            schema: "docs",
            table: "Evidence",
            columns: CompanyIdAndGovernedRecordIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Evidence_CompanyId_PrivacyGovernedRecordId_DocumentType",
            schema: "docs",
            table: "Evidence",
            columns: EvidenceLookupColumns);

        migrationBuilder.CreateIndex(
            name: "IX_EvidenceVersion_CompanyId_DocumentEvidenceId",
            schema: "docs",
            table: "EvidenceVersion",
            columns: CompanyIdAndDocumentEvidenceIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_EvidenceVersion_CompanyId_DocumentEvidenceId_VersionNumber",
            schema: "docs",
            table: "EvidenceVersion",
            columns: EvidenceVersionNaturalKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EvidenceVersion_CompanyId_StorageKey",
            schema: "docs",
            table: "EvidenceVersion",
            columns: CompanyIdAndStorageKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EvidenceVersion_CompanyId_UploadedByUserId",
            schema: "docs",
            table: "EvidenceVersion",
            columns: CompanyIdAndUploadedByUserIdColumns);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EvidenceVersion",
            schema: "docs");

        migrationBuilder.DropTable(
            name: "Evidence",
            schema: "docs");
    }
}
