using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPrivacyOperationalAssurance : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAndCreatedByColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndAssessedByColumns = ["CompanyId", "AssessedByUserId"];
    private static readonly string[] CompanyIdAndUpdatedByColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdAndClosedByColumns = ["CompanyId", "ClosedByUserId"];
    private static readonly string[] IncidentKeyColumns = ["CompanyId", "IncidentKey"];
    private static readonly string[] IncidentStatusColumns = ["CompanyId", "Status", "DiscoveredAtUtc"];
    private static readonly string[] SubjectDueColumns = ["CompanyId", "SubjectNotificationDueAtUtc"];
    private static readonly string[] AuthorityDueColumns = ["CompanyId", "AuthorityNotificationDueAtUtc"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CompletionArtifactHashSha256",
            schema: "privacy",
            table: "SubjectRequest",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true,
            collation: "Latin1_General_100_BIN2");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionState",
            schema: "privacy",
            table: "SubjectRequest");
        migrationBuilder.AddCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionHash",
            schema: "privacy",
            table: "SubjectRequest",
            sql: "[CompletionArtifactHashSha256] IS NULL OR LEN([CompletionArtifactHashSha256]) = 64");
        migrationBuilder.AddCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionState",
            schema: "privacy",
            table: "SubjectRequest",
            sql: "([Status] = 6 AND [CompletedByUserId] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL AND [CompletionReference] IS NOT NULL AND (([RequestKind] IN (1, 3) AND [CompletionArtifactHashSha256] IS NOT NULL) OR [RequestKind] NOT IN (1, 3))) OR ([Status] <> 6 AND [CompletedByUserId] IS NULL AND [CompletedAtUtc] IS NULL AND [CompletionReference] IS NULL AND [CompletionArtifactHashSha256] IS NULL)");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PrivacyProcessingActivity_HighRiskDpia",
            schema: "privacy",
            table: "ProcessingActivity");
        migrationBuilder.AddCheckConstraint(
            name: "CK_PrivacyProcessingActivity_DpiaTrigger",
            schema: "privacy",
            table: "ProcessingActivity",
            sql: "([RiskLevel] <> 3 AND [Classification] < 3 AND [CrossBorderTransfer] = 0) OR [DpiaStatus] <> 0");

        migrationBuilder.CreateTable(
            name: "Incident",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                IncidentKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                Summary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                DiscoveredAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Severity = table.Column<byte>(type: "tinyint", nullable: true),
                SeriousHarmLikely = table.Column<bool>(type: "bit", nullable: true),
                AffectedSubjectCount = table.Column<int>(type: "int", nullable: true),
                AffectedDataSummary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                MitigationSummary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                SubjectNotificationDueAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                AuthorityNotificationDueAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                SubjectsNotifiedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                SubjectNotificationReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                AuthorityNotifiedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                AuthorityNotificationReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                AssessedByUserId = table.Column<long>(type: "bigint", nullable: true),
                AssessedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                ClosedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ClosedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                ClosureReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Incident", x => x.Id);
                table.UniqueConstraint("AK_Incident_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacyIncident_AffectedCount", "[AffectedSubjectCount] IS NULL OR [AffectedSubjectCount] >= 0");
                table.CheckConstraint("CK_PrivacyIncident_AssessmentState", "([Status] = 1 AND [Severity] IS NULL AND [SeriousHarmLikely] IS NULL AND [AssessedByUserId] IS NULL AND [AssessedAtUtc] IS NULL) OR ([Status] <> 1 AND [Severity] IS NOT NULL AND [SeriousHarmLikely] IS NOT NULL AND [AssessedByUserId] IS NOT NULL AND [AssessedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyIncident_AuthorityNotificationPair", "([AuthorityNotifiedAtUtc] IS NULL AND [AuthorityNotificationReference] IS NULL) OR ([AuthorityNotifiedAtUtc] IS NOT NULL AND [AuthorityNotificationReference] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyIncident_CloseState", "([Status] = 4 AND [ClosedByUserId] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL AND [ClosureReference] IS NOT NULL) OR ([Status] <> 4 AND [ClosedByUserId] IS NULL AND [ClosedAtUtc] IS NULL AND [ClosureReference] IS NULL)");
                table.CheckConstraint("CK_PrivacyIncident_NotificationDueState", "[SeriousHarmLikely] IS NULL OR ([SeriousHarmLikely] = 0 AND [SubjectNotificationDueAtUtc] IS NULL AND [AuthorityNotificationDueAtUtc] IS NULL) OR ([SeriousHarmLikely] = 1 AND [SubjectNotificationDueAtUtc] IS NOT NULL AND [AuthorityNotificationDueAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyIncident_NotificationTimeline", "([SubjectsNotifiedAtUtc] IS NULL OR [SubjectsNotifiedAtUtc] >= [DiscoveredAtUtc]) AND ([AuthorityNotifiedAtUtc] IS NULL OR [AuthorityNotifiedAtUtc] >= [DiscoveredAtUtc])");
                table.CheckConstraint("CK_PrivacyIncident_SeriousCloseEvidence", "[Status] <> 4 OR [SeriousHarmLikely] <> 1 OR ([SubjectsNotifiedAtUtc] IS NOT NULL AND [AuthorityNotifiedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacyIncident_Severity", "[Severity] IS NULL OR [Severity] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_PrivacyIncident_Status", "[Status] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_PrivacyIncident_SubjectNotificationPair", "([SubjectsNotifiedAtUtc] IS NULL AND [SubjectNotificationReference] IS NULL) OR ([SubjectsNotifiedAtUtc] IS NOT NULL AND [SubjectNotificationReference] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_Incident_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_Incident_User_CompanyId_AssessedByUserId",
                    columns: x => new { x.CompanyId, x.AssessedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Incident_User_CompanyId_ClosedByUserId",
                    columns: x => new { x.CompanyId, x.ClosedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Incident_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_Incident_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_AssessedByUserId",
            schema: "privacy",
            table: "Incident",
            columns: CompanyIdAndAssessedByColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_AuthorityNotificationDueAtUtc",
            schema: "privacy",
            table: "Incident",
            columns: AuthorityDueColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_ClosedByUserId",
            schema: "privacy",
            table: "Incident",
            columns: CompanyIdAndClosedByColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_CreatedByUserId",
            schema: "privacy",
            table: "Incident",
            columns: CompanyIdAndCreatedByColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_IncidentKey",
            schema: "privacy",
            table: "Incident",
            columns: IncidentKeyColumns,
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_Status_DiscoveredAtUtc",
            schema: "privacy",
            table: "Incident",
            columns: IncidentStatusColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_SubjectNotificationDueAtUtc",
            schema: "privacy",
            table: "Incident",
            columns: SubjectDueColumns);
        migrationBuilder.CreateIndex(
            name: "IX_Incident_CompanyId_UpdatedByUserId",
            schema: "privacy",
            table: "Incident",
            columns: CompanyIdAndUpdatedByColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Incident", schema: "privacy");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PrivacyProcessingActivity_DpiaTrigger",
            schema: "privacy",
            table: "ProcessingActivity");
        migrationBuilder.AddCheckConstraint(
            name: "CK_PrivacyProcessingActivity_HighRiskDpia",
            schema: "privacy",
            table: "ProcessingActivity",
            sql: "[RiskLevel] <> 3 OR [DpiaStatus] <> 0");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionHash",
            schema: "privacy",
            table: "SubjectRequest");
        migrationBuilder.DropCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionState",
            schema: "privacy",
            table: "SubjectRequest");
        migrationBuilder.AddCheckConstraint(
            name: "CK_PrivacySubjectRequest_CompletionState",
            schema: "privacy",
            table: "SubjectRequest",
            sql: "([Status] = 6 AND [CompletedByUserId] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL AND [CompletionReference] IS NOT NULL) OR ([Status] <> 6 AND [CompletedByUserId] IS NULL AND [CompletedAtUtc] IS NULL AND [CompletionReference] IS NULL)");

        migrationBuilder.DropColumn(
            name: "CompletionArtifactHashSha256",
            schema: "privacy",
            table: "SubjectRequest");
    }
}
