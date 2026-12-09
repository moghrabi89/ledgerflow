using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPrivacySubjectRequestWorkflow : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAndCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdAndReviewedByUserIdColumns = ["CompanyId", "ReviewedByUserId"];
    private static readonly string[] CompanyIdAndCompletedByUserIdColumns = ["CompanyId", "CompletedByUserId"];
    private static readonly string[] CompanyIdAndRequestKeyColumns = ["CompanyId", "RequestKey"];
    private static readonly string[] SubjectLookupColumns = ["CompanyId", "SubjectType", "SubjectId", "ReceivedAtUtc"];
    private static readonly string[] StatusDueColumns = ["CompanyId", "Status", "DueAtUtc"];
    private static readonly string[] RequestTargetKeyColumns = ["CompanyId", "PrivacySubjectRequestId", "PrivacyGovernedRecordId"];
    private static readonly string[] GovernedRecordTargetColumns = ["CompanyId", "PrivacyGovernedRecordId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "privacy");

        migrationBuilder.CreateTable(
            name: "SubjectRequest",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RequestKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                RequestKind = table.Column<byte>(type: "tinyint", nullable: false),
                SubjectType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectId = table.Column<long>(type: "bigint", nullable: false),
                RequestScope = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                DueAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ReviewedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ReviewedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                CompletedByUserId = table.Column<long>(type: "bigint", nullable: true),
                CompletedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                CompletionReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SubjectRequest", x => x.Id);
                table.UniqueConstraint("AK_SubjectRequest_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrivacySubjectRequest_CompletionState", "([Status] = 6 AND [CompletedByUserId] IS NOT NULL AND [CompletedAtUtc] IS NOT NULL AND [CompletionReference] IS NOT NULL) OR ([Status] <> 6 AND [CompletedByUserId] IS NULL AND [CompletedAtUtc] IS NULL AND [CompletionReference] IS NULL)");
                table.CheckConstraint("CK_PrivacySubjectRequest_DueDate", "[DueAtUtc] > [ReceivedAtUtc]");
                table.CheckConstraint("CK_PrivacySubjectRequest_Kind", "[RequestKind] BETWEEN 1 AND 7");
                table.CheckConstraint("CK_PrivacySubjectRequest_ReviewState", "([ReviewedByUserId] IS NULL AND [ReviewedAtUtc] IS NULL) OR ([ReviewedByUserId] IS NOT NULL AND [ReviewedAtUtc] IS NOT NULL)");
                table.CheckConstraint("CK_PrivacySubjectRequest_Status", "[Status] BETWEEN 1 AND 6");
                table.CheckConstraint("CK_PrivacySubjectRequest_SubjectId", "[SubjectId] > 0");
                table.ForeignKey(name: "FK_SubjectRequest_Company_CompanyId",
                    column: x => x.CompanyId, principalSchema: "core",
                    principalTable: "Company", principalColumn: "Id");
                table.ForeignKey(name: "FK_SubjectRequest_User_CompanyId_CompletedByUserId",
                    columns: x => new { x.CompanyId, x.CompletedByUserId }, principalSchema: "sec",
                    principalTable: "User", principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(name: "FK_SubjectRequest_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId }, principalSchema: "sec",
                    principalTable: "User", principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(name: "FK_SubjectRequest_User_CompanyId_ReviewedByUserId",
                    columns: x => new { x.CompanyId, x.ReviewedByUserId }, principalSchema: "sec",
                    principalTable: "User", principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "SubjectRequestTarget",
            schema: "privacy",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PrivacySubjectRequestId = table.Column<long>(type: "bigint", nullable: false),
                PrivacyGovernedRecordId = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SubjectRequestTarget", x => x.Id);
                table.ForeignKey(name: "FK_SubjectRequestTarget_GovernedRecord_CompanyId_PrivacyGovernedRecordId",
                    columns: x => new { x.CompanyId, x.PrivacyGovernedRecordId },
                    principalSchema: "privacy", principalTable: "GovernedRecord",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(name: "FK_SubjectRequestTarget_SubjectRequest_CompanyId_PrivacySubjectRequestId",
                    columns: x => new { x.CompanyId, x.PrivacySubjectRequestId },
                    principalSchema: "privacy", principalTable: "SubjectRequest",
                    principalColumns: CompanyIdAndIdColumns);
            });

        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_CompletedByUserId",
            schema: "privacy", table: "SubjectRequest", columns: CompanyIdAndCompletedByUserIdColumns);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_CreatedByUserId",
            schema: "privacy", table: "SubjectRequest", columns: CompanyIdAndCreatedByUserIdColumns);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_RequestKey",
            schema: "privacy", table: "SubjectRequest", columns: CompanyIdAndRequestKeyColumns, unique: true);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_ReviewedByUserId",
            schema: "privacy", table: "SubjectRequest", columns: CompanyIdAndReviewedByUserIdColumns);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_Status_DueAtUtc",
            schema: "privacy", table: "SubjectRequest", columns: StatusDueColumns);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequest_CompanyId_SubjectType_SubjectId_ReceivedAtUtc",
            schema: "privacy", table: "SubjectRequest", columns: SubjectLookupColumns);
        migrationBuilder.CreateIndex(name: "IX_SubjectRequestTarget_CompanyId_PrivacyGovernedRecordId",
            schema: "privacy", table: "SubjectRequestTarget", columns: GovernedRecordTargetColumns);
        migrationBuilder.CreateIndex(
            name: "IX_SubjectRequestTarget_CompanyId_PrivacySubjectRequestId_PrivacyGovernedRecordId",
            schema: "privacy", table: "SubjectRequestTarget", columns: RequestTargetKeyColumns, unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "SubjectRequestTarget", schema: "privacy");
        migrationBuilder.DropTable(name: "SubjectRequest", schema: "privacy");
    }
}
