using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPrivacyProcessingGovernanceRegistry : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAndCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndWithdrawnByUserIdColumns = ["CompanyId", "WithdrawnByUserId"];
    private static readonly string[] NoticeNaturalKeyColumns = ["CompanyId", "NoticeKey", "Version"];
    private static readonly string[] NoticeEffectiveColumns = ["CompanyId", "EffectiveFrom", "EffectiveTo"];
    private static readonly string[] ActivityNaturalKeyColumns = ["CompanyId", "ActivityKey", "EffectiveFrom"];
    private static readonly string[] ActivityClassRiskColumns = ["CompanyId", "Classification", "RiskLevel"];
    private static readonly string[] CompanyRetentionColumns = ["CompanyId", "RetentionPolicyId"];
    private static readonly string[] CompanyNoticeColumns = ["CompanyId", "PrivacyNoticeVersionId"];
    private static readonly string[] ConsentActiveColumns = ["CompanyId", "SubjectType", "SubjectId", "ProcessingActivityId"];
    private static readonly string[] CompanyActivityColumns = ["CompanyId", "ProcessingActivityId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "privacy");

        migrationBuilder.CreateTable(
            name: "NoticeVersion",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                NoticeKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                Version = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                ContentHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                PublishedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NoticeVersion", x => x.Id);
                table.UniqueConstraint("AK_NoticeVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacyNoticeVersion_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_PrivacyNoticeVersion_Hash", "LEN([ContentHashSha256]) = 64");
                table.ForeignKey(
                    name: "FK_NoticeVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_NoticeVersion_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ProcessingActivity",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ActivityKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                ActivityName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Purpose = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                LegalBasisKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                DataCategorySummary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                DataSubjectCategorySummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                RecipientSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CrossBorderTransfer = table.Column<bool>(type: "bit", nullable: false),
                TransferDestinationSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                SecurityMeasureSummary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Classification = table.Column<byte>(type: "tinyint", nullable: false),
                RetentionPolicyId = table.Column<long>(type: "bigint", nullable: false),
                PrivacyNoticeVersionId = table.Column<long>(type: "bigint", nullable: false),
                ConsentRequired = table.Column<bool>(type: "bit", nullable: false),
                ControllerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ControllerContactReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                ProcessorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ProcessorContactReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                DpoName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                DpoContactReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RiskLevel = table.Column<byte>(type: "tinyint", nullable: false),
                DpiaStatus = table.Column<byte>(type: "tinyint", nullable: false),
                DpiaReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProcessingActivity", x => x.Id);
                table.UniqueConstraint("AK_ProcessingActivity_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacyProcessingActivity_Classification", "[Classification] BETWEEN 0 AND 4");
                table.CheckConstraint("CK_PrivacyProcessingActivity_DpiaCompletion", "[DpiaStatus] <> 3 OR [DpiaReference] IS NOT NULL");
                table.CheckConstraint("CK_PrivacyProcessingActivity_DpiaStatus", "[DpiaStatus] BETWEEN 0 AND 3");
                table.CheckConstraint("CK_PrivacyProcessingActivity_DpoPair", "([DpoName] IS NULL AND [DpoContactReference] IS NULL) OR ([DpoName] IS NOT NULL AND [DpoContactReference] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyProcessingActivity_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_PrivacyProcessingActivity_HighRiskDpia", "[RiskLevel] <> 3 OR [DpiaStatus] <> 0");
                table.CheckConstraint("CK_PrivacyProcessingActivity_ProcessorPair", "([ProcessorName] IS NULL AND [ProcessorContactReference] IS NULL) OR ([ProcessorName] IS NOT NULL AND [ProcessorContactReference] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyProcessingActivity_RiskLevel", "[RiskLevel] BETWEEN 1 AND 3");
                table.CheckConstraint("CK_PrivacyProcessingActivity_TransferState", "[CrossBorderTransfer] = 0 OR [TransferDestinationSummary] IS NOT NULL");
                table.ForeignKey(
                    name: "FK_ProcessingActivity_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_ProcessingActivity_NoticeVersion_CompanyId_PrivacyNoticeVersionId",
                    columns: x => new { x.CompanyId, x.PrivacyNoticeVersionId },
                    principalSchema: "privacy",
                    principalTable: "NoticeVersion",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_ProcessingActivity_RetentionPolicy_CompanyId_RetentionPolicyId",
                    columns: x => new { x.CompanyId, x.RetentionPolicyId },
                    principalSchema: "privacy",
                    principalTable: "RetentionPolicy",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_ProcessingActivity_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ConsentRecord",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ProcessingActivityId = table.Column<long>(type: "bigint", nullable: false),
                PrivacyNoticeVersionId = table.Column<long>(type: "bigint", nullable: false),
                SubjectType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectId = table.Column<long>(type: "bigint", nullable: false),
                EvidenceReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                GrantedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                WithdrawnAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                WithdrawnByUserId = table.Column<long>(type: "bigint", nullable: true),
                WithdrawalReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConsentRecord", x => x.Id);
                table.CheckConstraint("CK_PrivacyConsentRecord_SubjectId", "[SubjectId] > 0");
                table.CheckConstraint("CK_PrivacyConsentRecord_WithdrawalState", "([WithdrawnAtUtc] IS NULL AND [WithdrawnByUserId] IS NULL AND [WithdrawalReason] IS NULL) OR ([WithdrawnAtUtc] IS NOT NULL AND [WithdrawnByUserId] IS NOT NULL AND [WithdrawalReason] IS NOT NULL AND [WithdrawnAtUtc] >= [GrantedAtUtc])");
                table.ForeignKey(
                    name: "FK_ConsentRecord_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_ConsentRecord_NoticeVersion_CompanyId_PrivacyNoticeVersionId",
                    columns: x => new { x.CompanyId, x.PrivacyNoticeVersionId },
                    principalSchema: "privacy",
                    principalTable: "NoticeVersion",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_ConsentRecord_ProcessingActivity_CompanyId_ProcessingActivityId",
                    columns: x => new { x.CompanyId, x.ProcessingActivityId },
                    principalSchema: "privacy",
                    principalTable: "ProcessingActivity",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_ConsentRecord_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_ConsentRecord_User_CompanyId_WithdrawnByUserId",
                    columns: x => new { x.CompanyId, x.WithdrawnByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_NoticeVersion_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "NoticeVersion",
            columns: CompanyIdAndCreatedByUserIdColumns);
        migrationBuilder.CreateIndex(
            name: "IX_NoticeVersion_CompanyId_EffectiveFrom_EffectiveTo",
            schema: "privacy",
            table: "NoticeVersion",
            columns: NoticeEffectiveColumns);
        migrationBuilder.CreateIndex(
            name: "IX_NoticeVersion_CompanyId_NoticeKey_Version",
            schema: "privacy",
            table: "NoticeVersion",
            columns: NoticeNaturalKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProcessingActivity_CompanyId_ActivityKey_EffectiveFrom",
            schema: "privacy",
            table: "ProcessingActivity",
            columns: ActivityNaturalKeyColumns,
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_ProcessingActivity_CompanyId_Classification_RiskLevel",
            schema: "privacy",
            table: "ProcessingActivity",
            columns: ActivityClassRiskColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ProcessingActivity_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "ProcessingActivity",
            columns: CompanyIdAndCreatedByUserIdColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ProcessingActivity_CompanyId_PrivacyNoticeVersionId",
            schema: "privacy",
            table: "ProcessingActivity",
            columns: CompanyNoticeColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ProcessingActivity_CompanyId_RetentionPolicyId",
            schema: "privacy",
            table: "ProcessingActivity",
            columns: CompanyRetentionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ConsentRecord_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "ConsentRecord",
            columns: CompanyIdAndCreatedByUserIdColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ConsentRecord_CompanyId_PrivacyNoticeVersionId",
            schema: "privacy",
            table: "ConsentRecord",
            columns: CompanyNoticeColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ConsentRecord_CompanyId_ProcessingActivityId",
            schema: "privacy",
            table: "ConsentRecord",
            columns: CompanyActivityColumns);
        migrationBuilder.CreateIndex(
            name: "IX_ConsentRecord_CompanyId_SubjectType_SubjectId_ProcessingActivityId",
            schema: "privacy",
            table: "ConsentRecord",
            columns: ConsentActiveColumns,
            unique: true,
            filter: "[WithdrawnAtUtc] IS NULL");
        migrationBuilder.CreateIndex(
            name: "IX_ConsentRecord_CompanyId_WithdrawnByUserId",
            schema: "privacy",
            table: "ConsentRecord",
            columns: CompanyIdAndWithdrawnByUserIdColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ConsentRecord", schema: "privacy");
        migrationBuilder.DropTable(name: "ProcessingActivity", schema: "privacy");
        migrationBuilder.DropTable(name: "NoticeVersion", schema: "privacy");
    }
}
