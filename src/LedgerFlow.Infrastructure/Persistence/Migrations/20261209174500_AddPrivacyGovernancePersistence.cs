using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPrivacyGovernancePersistence : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] PolicyEffectiveColumns = ["CompanyId", "PolicyKey", "EffectiveFrom"];
    private static readonly string[] PolicyClassificationColumns = ["CompanyId", "MinimumClassification", "IsActive"];
    private static readonly string[] RecordKeyColumns = ["CompanyId", "RecordType", "RecordId"];
    private static readonly string[] RecordRetentionColumns = ["CompanyId", "Classification", "RetentionUntil"];
    private static readonly string[] CompanyIdAndCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndUpdatedByUserIdColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdAndRetentionPolicyIdColumns = ["CompanyId", "RetentionPolicyId"];
    private static readonly string[] CompanyIdAndHoldKeyColumns = ["CompanyId", "HoldKey"];
    private static readonly string[] CompanyIdAndGovernedRecordIdColumns = ["CompanyId", "PrivacyGovernedRecordId"];
    private static readonly string[] CompanyIdAndPlacedByUserIdColumns = ["CompanyId", "PlacedByUserId"];
    private static readonly string[] CompanyIdAndReleasedByUserIdColumns = ["CompanyId", "ReleasedByUserId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "privacy");

        migrationBuilder.CreateTable(
            name: "RetentionPolicy",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PolicyKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                MinimumClassification = table.Column<byte>(type: "tinyint", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                RetentionDays = table.Column<int>(type: "int", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RetentionPolicy", x => x.Id);
                table.UniqueConstraint("AK_RetentionPolicy_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacyRetentionPolicy_Classification", "[MinimumClassification] BETWEEN 0 AND 4");
                table.CheckConstraint("CK_PrivacyRetentionPolicy_Days", "[RetentionDays] BETWEEN 1 AND 36500");
                table.CheckConstraint("CK_PrivacyRetentionPolicy_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_RetentionPolicy_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_RetentionPolicy_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_RetentionPolicy_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "GovernedRecord",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RecordType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                RecordId = table.Column<long>(type: "bigint", nullable: false),
                Classification = table.Column<byte>(type: "tinyint", nullable: false),
                RetentionPolicyId = table.Column<long>(type: "bigint", nullable: false),
                RecordDate = table.Column<DateOnly>(type: "date", nullable: false),
                RetentionUntil = table.Column<DateOnly>(type: "date", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GovernedRecord", x => x.Id);
                table.UniqueConstraint("AK_GovernedRecord_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacyGovernedRecord_Classification", "[Classification] BETWEEN 0 AND 4");
                table.CheckConstraint("CK_PrivacyGovernedRecord_RecordId", "[RecordId] > 0");
                table.CheckConstraint("CK_PrivacyGovernedRecord_RetentionWindow", "[RetentionUntil] >= [RecordDate]");
                table.ForeignKey(
                    name: "FK_GovernedRecord_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_GovernedRecord_RetentionPolicy_CompanyId_RetentionPolicyId",
                    columns: x => new { x.CompanyId, x.RetentionPolicyId },
                    principalSchema: "privacy",
                    principalTable: "RetentionPolicy",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_GovernedRecord_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_GovernedRecord_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "LegalHold",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PrivacyGovernedRecordId = table.Column<long>(type: "bigint", nullable: false),
                HoldKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                PlacedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                PlacedByUserId = table.Column<long>(type: "bigint", nullable: false),
                ReleasedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                ReleasedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReleaseReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LegalHold", x => x.Id);
                table.UniqueConstraint("AK_LegalHold_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint(
                    "CK_PrivacyLegalHold_ReleaseState",
                    "([ReleasedAtUtc] IS NULL AND [ReleasedByUserId] IS NULL AND [ReleaseReason] IS NULL) OR ([ReleasedAtUtc] IS NOT NULL AND [ReleasedByUserId] IS NOT NULL AND [ReleaseReason] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyLegalHold_Timeline", "[ReleasedAtUtc] IS NULL OR [ReleasedAtUtc] >= [PlacedAtUtc]");
                table.ForeignKey(
                    name: "FK_LegalHold_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_LegalHold_GovernedRecord_CompanyId_PrivacyGovernedRecordId",
                    columns: x => new { x.CompanyId, x.PrivacyGovernedRecordId },
                    principalSchema: "privacy",
                    principalTable: "GovernedRecord",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_LegalHold_User_CompanyId_PlacedByUserId",
                    columns: x => new { x.CompanyId, x.PlacedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_LegalHold_User_CompanyId_ReleasedByUserId",
                    columns: x => new { x.CompanyId, x.ReleasedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RetentionPolicy_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "RetentionPolicy",
            columns: CompanyIdAndCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_RetentionPolicy_CompanyId_MinimumClassification_IsActive",
            schema: "privacy",
            table: "RetentionPolicy",
            columns: PolicyClassificationColumns);

        migrationBuilder.CreateIndex(
            name: "IX_RetentionPolicy_CompanyId_PolicyKey_EffectiveFrom",
            schema: "privacy",
            table: "RetentionPolicy",
            columns: PolicyEffectiveColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RetentionPolicy_CompanyId_UpdatedByUserId",
            schema: "privacy",
            table: "RetentionPolicy",
            columns: CompanyIdAndUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_GovernedRecord_CompanyId_Classification_RetentionUntil",
            schema: "privacy",
            table: "GovernedRecord",
            columns: RecordRetentionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_GovernedRecord_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "GovernedRecord",
            columns: CompanyIdAndCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_GovernedRecord_CompanyId_RecordType_RecordId",
            schema: "privacy",
            table: "GovernedRecord",
            columns: RecordKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_GovernedRecord_CompanyId_RetentionPolicyId",
            schema: "privacy",
            table: "GovernedRecord",
            columns: CompanyIdAndRetentionPolicyIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_GovernedRecord_CompanyId_UpdatedByUserId",
            schema: "privacy",
            table: "GovernedRecord",
            columns: CompanyIdAndUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_LegalHold_CompanyId_HoldKey",
            schema: "privacy",
            table: "LegalHold",
            columns: CompanyIdAndHoldKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LegalHold_CompanyId_PlacedByUserId",
            schema: "privacy",
            table: "LegalHold",
            columns: CompanyIdAndPlacedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_LegalHold_CompanyId_PrivacyGovernedRecordId",
            schema: "privacy",
            table: "LegalHold",
            columns: CompanyIdAndGovernedRecordIdColumns,
            unique: true,
            filter: "[ReleasedAtUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_LegalHold_CompanyId_ReleasedByUserId",
            schema: "privacy",
            table: "LegalHold",
            columns: CompanyIdAndReleasedByUserIdColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LegalHold",
            schema: "privacy");

        migrationBuilder.DropTable(
            name: "GovernedRecord",
            schema: "privacy");

        migrationBuilder.DropTable(
            name: "RetentionPolicy",
            schema: "privacy");
    }
}
