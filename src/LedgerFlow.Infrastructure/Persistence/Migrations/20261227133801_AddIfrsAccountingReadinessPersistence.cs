using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddIfrsAccountingReadinessPersistence : Migration
{
    private static readonly string[] CompanyIdAccountIdColumns = ["CompanyId", "AccountId"];
    private static readonly string[] CompanyIdAuthorityCodeVerifiedAtUtcColumns = ["CompanyId", "AuthorityCode", "VerifiedAtUtc"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdMappingCodeVersionNumberColumns = ["CompanyId", "MappingCode", "VersionNumber"];
    private static readonly string[] CompanyIdPolicyCodeEntityProfileVersionNumberColumns = ["CompanyId", "PolicyCode", "EntityProfile", "VersionNumber"];
    private static readonly string[] CompanyIdReportMappingLineIdColumns = ["CompanyId", "ReportMappingLineId"];
    private static readonly string[] CompanyIdReportMappingVersionIdAccountIdColumns = ["CompanyId", "ReportMappingVersionId", "AccountId"];
    private static readonly string[] CompanyIdReportMappingVersionIdLineCodeColumns = ["CompanyId", "ReportMappingVersionId", "LineCode"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountingPolicyVersion",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PolicyCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Scope = table.Column<byte>(type: "tinyint", nullable: false),
                EntityProfile = table.Column<byte>(type: "tinyint", nullable: false),
                StandardReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                StandardVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                ApprovedTreatment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                ReportMappingImpact = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                ReviewerReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                WorkflowApprovalRequestId = table.Column<long>(type: "bigint", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ActivatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ActivatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                SupersededAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountingPolicyVersion", x => x.Id);
                table.UniqueConstraint("AK_AccountingPolicyVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AccountingPolicyVersion_EffectiveRange", "([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
                table.CheckConstraint("CK_AccountingPolicyVersion_EntityProfile", "[EntityProfile] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_AccountingPolicyVersion_Scope", "[Scope] BETWEEN 1 AND 8");
                table.CheckConstraint("CK_AccountingPolicyVersion_Status", "[Status] IN (1, 2, 3, 4)");
                table.CheckConstraint("CK_AccountingPolicyVersion_VersionNumber", "[VersionNumber] >= 1");
                table.ForeignKey(
                    name: "FK_AccountingPolicyVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Ifrs18ReadinessAssessment",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                EntityProfile = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                PresentationStructureReviewed = table.Column<bool>(type: "bit", nullable: false),
                MpmInventoryReviewed = table.Column<bool>(type: "bit", nullable: false),
                MappingDeltaReviewed = table.Column<bool>(type: "bit", nullable: false),
                ComparativeImpactReviewed = table.Column<bool>(type: "bit", nullable: false),
                TransitionPlanReviewed = table.Column<bool>(type: "bit", nullable: false),
                ReviewerReference = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                AssessedByUserId = table.Column<long>(type: "bigint", nullable: false),
                AssessedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Ifrs18ReadinessAssessment", x => x.Id);
                table.CheckConstraint("CK_Ifrs18ReadinessAssessment_EntityProfile", "[EntityProfile] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_Ifrs18ReadinessAssessment_Status", "[Status] IN (1, 2, 3, 4)");
                table.ForeignKey(
                    name: "FK_Ifrs18ReadinessAssessment_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Ifrs18ReadinessAssessment_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IfrsAuthorityVerification",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                AuthorityCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceTitle = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                SourceReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                VerifiedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                NextReviewDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                HasConflict = table.Column<bool>(type: "bit", nullable: false),
                EvidenceReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                PrIfrsApproved = table.Column<bool>(type: "bit", nullable: false),
                PrIfrsReviewerReference = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                RecordedByUserId = table.Column<long>(type: "bigint", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IfrsAuthorityVerification", x => x.Id);
                table.ForeignKey(
                    name: "FK_IfrsAuthorityVerification_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReportMappingVersion",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                MappingCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EntityProfile = table.Column<byte>(type: "tinyint", nullable: false),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                CompletenessSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                ReviewerReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                WorkflowApprovalRequestId = table.Column<long>(type: "bigint", nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ActivatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ActivatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportMappingVersion", x => x.Id);
                table.UniqueConstraint("AK_ReportMappingVersion_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_ReportMappingVersion_EffectiveRange", "([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
                table.CheckConstraint("CK_ReportMappingVersion_EntityProfile", "[EntityProfile] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_ReportMappingVersion_Status", "[Status] IN (1, 2, 3, 4)");
                table.CheckConstraint("CK_ReportMappingVersion_VersionNumber", "[VersionNumber] >= 1");
                table.ForeignKey(
                    name: "FK_ReportMappingVersion_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReportMappingLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ReportMappingVersionId = table.Column<long>(type: "bigint", nullable: false),
                LineCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                StatementKind = table.Column<byte>(type: "tinyint", nullable: false),
                SectionCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                DisplayOrder = table.Column<int>(type: "int", nullable: false),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ExpectedAccountClass = table.Column<byte>(type: "tinyint", nullable: false),
                IsContraAllowed = table.Column<bool>(type: "bit", nullable: false),
                LinkedPolicyCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportMappingLine", x => x.Id);
                table.UniqueConstraint("AK_ReportMappingLine_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_ReportMappingLine_DisplayOrder", "[DisplayOrder] >= 1");
                table.CheckConstraint("CK_ReportMappingLine_ExpectedAccountClass", "[ExpectedAccountClass] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_ReportMappingLine_StatementKind", "[StatementKind] BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_ReportMappingLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportMappingLine_ReportMappingVersion_CompanyId_ReportMappingVersionId",
                    columns: x => new { x.CompanyId, x.ReportMappingVersionId },
                    principalSchema: "acct",
                    principalTable: "ReportMappingVersion",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReportAccountMapping",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ReportMappingVersionId = table.Column<long>(type: "bigint", nullable: false),
                ReportMappingLineId = table.Column<long>(type: "bigint", nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: false),
                MappedByUserId = table.Column<long>(type: "bigint", nullable: false),
                MappedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportAccountMapping", x => x.Id);
                table.ForeignKey(
                    name: "FK_ReportAccountMapping_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportAccountMapping_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportAccountMapping_ReportMappingLine_CompanyId_ReportMappingLineId",
                    columns: x => new { x.CompanyId, x.ReportMappingLineId },
                    principalSchema: "acct",
                    principalTable: "ReportMappingLine",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReportAccountMapping_ReportMappingVersion_CompanyId_ReportMappingVersionId",
                    columns: x => new { x.CompanyId, x.ReportMappingVersionId },
                    principalSchema: "acct",
                    principalTable: "ReportMappingVersion",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccountingPolicyVersion_CompanyId_PolicyCode_EntityProfile_VersionNumber",
            schema: "acct",
            table: "AccountingPolicyVersion",
            columns: CompanyIdPolicyCodeEntityProfileVersionNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Ifrs18ReadinessAssessment_CompanyId_FiscalYearId",
            schema: "acct",
            table: "Ifrs18ReadinessAssessment",
            columns: CompanyIdFiscalYearIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IfrsAuthorityVerification_CompanyId_AuthorityCode_VerifiedAtUtc",
            schema: "acct",
            table: "IfrsAuthorityVerification",
            columns: CompanyIdAuthorityCodeVerifiedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ReportAccountMapping_CompanyId_AccountId",
            schema: "acct",
            table: "ReportAccountMapping",
            columns: CompanyIdAccountIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ReportAccountMapping_CompanyId_ReportMappingLineId",
            schema: "acct",
            table: "ReportAccountMapping",
            columns: CompanyIdReportMappingLineIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_ReportAccountMapping_Company_Version_Account",
            schema: "acct",
            table: "ReportAccountMapping",
            columns: CompanyIdReportMappingVersionIdAccountIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReportMappingLine_CompanyId_ReportMappingVersionId_LineCode",
            schema: "acct",
            table: "ReportMappingLine",
            columns: CompanyIdReportMappingVersionIdLineCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReportMappingVersion_CompanyId_MappingCode_VersionNumber",
            schema: "acct",
            table: "ReportMappingVersion",
            columns: CompanyIdMappingCodeVersionNumberColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_AccountingPolicyVersion_ImmutableApproved]
            ON [acct].[AccountingPolicyVersion]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (2, 3, 4))
                    BEGIN
                        THROW 51022, 'acct.AccountingPolicyVersion active, superseded, or retired records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (2, 3, 4)
                      AND (
                          d.[Status] <> 2
                          OR i.[Status] NOT IN (3, 4)
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[PolicyCode] <> d.[PolicyCode]
                          OR i.[Title] <> d.[Title]
                          OR i.[Scope] <> d.[Scope]
                          OR i.[EntityProfile] <> d.[EntityProfile]
                          OR i.[StandardReference] <> d.[StandardReference]
                          OR i.[StandardVersion] <> d.[StandardVersion]
                          OR i.[VersionNumber] <> d.[VersionNumber]
                          OR i.[EffectiveFrom] <> d.[EffectiveFrom]
                          OR i.[ApprovedTreatment] <> d.[ApprovedTreatment]
                          OR i.[ReportMappingImpact] <> d.[ReportMappingImpact]
                          OR (i.[ReviewerReference] <> d.[ReviewerReference] OR (i.[ReviewerReference] IS NULL AND d.[ReviewerReference] IS NOT NULL) OR (i.[ReviewerReference] IS NOT NULL AND d.[ReviewerReference] IS NULL))
                          OR (i.[WorkflowApprovalRequestId] <> d.[WorkflowApprovalRequestId] OR (i.[WorkflowApprovalRequestId] IS NULL AND d.[WorkflowApprovalRequestId] IS NOT NULL) OR (i.[WorkflowApprovalRequestId] IS NOT NULL AND d.[WorkflowApprovalRequestId] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[ActivatedByUserId] <> d.[ActivatedByUserId] OR (i.[ActivatedByUserId] IS NULL AND d.[ActivatedByUserId] IS NOT NULL) OR (i.[ActivatedByUserId] IS NOT NULL AND d.[ActivatedByUserId] IS NULL))
                          OR (i.[ActivatedAtUtc] <> d.[ActivatedAtUtc] OR (i.[ActivatedAtUtc] IS NULL AND d.[ActivatedAtUtc] IS NOT NULL) OR (i.[ActivatedAtUtc] IS NOT NULL AND d.[ActivatedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51022, 'acct.AccountingPolicyVersion active, superseded, or retired records are immutable except for governed Active-to-Superseded/Retired status transitions.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_ReportMappingVersion_ImmutableApproved]
            ON [acct].[ReportMappingVersion]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (2, 3, 4))
                    BEGIN
                        THROW 51023, 'acct.ReportMappingVersion active, superseded, or retired records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (2, 3, 4)
                      AND (
                          d.[Status] <> 2
                          OR i.[Status] NOT IN (3, 4)
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[MappingCode] <> d.[MappingCode]
                          OR i.[NameEn] <> d.[NameEn]
                          OR i.[NameAr] <> d.[NameAr]
                          OR i.[EntityProfile] <> d.[EntityProfile]
                          OR i.[VersionNumber] <> d.[VersionNumber]
                          OR i.[EffectiveFrom] <> d.[EffectiveFrom]
                          OR (i.[CompletenessSha256] <> d.[CompletenessSha256] OR (i.[CompletenessSha256] IS NULL AND d.[CompletenessSha256] IS NOT NULL) OR (i.[CompletenessSha256] IS NOT NULL AND d.[CompletenessSha256] IS NULL))
                          OR (i.[ReviewerReference] <> d.[ReviewerReference] OR (i.[ReviewerReference] IS NULL AND d.[ReviewerReference] IS NOT NULL) OR (i.[ReviewerReference] IS NOT NULL AND d.[ReviewerReference] IS NULL))
                          OR (i.[WorkflowApprovalRequestId] <> d.[WorkflowApprovalRequestId] OR (i.[WorkflowApprovalRequestId] IS NULL AND d.[WorkflowApprovalRequestId] IS NOT NULL) OR (i.[WorkflowApprovalRequestId] IS NOT NULL AND d.[WorkflowApprovalRequestId] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[ActivatedByUserId] <> d.[ActivatedByUserId] OR (i.[ActivatedByUserId] IS NULL AND d.[ActivatedByUserId] IS NOT NULL) OR (i.[ActivatedByUserId] IS NOT NULL AND d.[ActivatedByUserId] IS NULL))
                          OR (i.[ActivatedAtUtc] <> d.[ActivatedAtUtc] OR (i.[ActivatedAtUtc] IS NULL AND d.[ActivatedAtUtc] IS NOT NULL) OR (i.[ActivatedAtUtc] IS NOT NULL AND d.[ActivatedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51023, 'acct.ReportMappingVersion active, superseded, or retired records are immutable except for governed Active-to-Superseded/Retired status transitions.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_IfrsAuthorityVerification_AppendOnly]
            ON [acct].[IfrsAuthorityVerification]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51024, 'acct.IfrsAuthorityVerification records are append-only and cannot be modified or deleted.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_IfrsAuthorityVerification_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_ReportMappingVersion_ImmutableApproved];
            DROP TRIGGER IF EXISTS [acct].[TR_AccountingPolicyVersion_ImmutableApproved];
            """);

        migrationBuilder.DropTable(
            name: "AccountingPolicyVersion",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "Ifrs18ReadinessAssessment",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "IfrsAuthorityVerification",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ReportAccountMapping",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ReportMappingLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ReportMappingVersion",
            schema: "acct");
    }
}
