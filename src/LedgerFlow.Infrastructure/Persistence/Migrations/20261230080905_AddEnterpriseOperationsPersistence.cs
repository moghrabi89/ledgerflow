using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddEnterpriseOperationsPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdGeneratedAtUtcColumns = ["CompanyId", "GeneratedAtUtc"];
    private static readonly string[] CompanyIdGeneratedByUserIdColumns = ["CompanyId", "GeneratedByUserId"];
    private static readonly string[] CompanyIdBundleCodeColumns = ["CompanyId", "BundleCode"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdRecordedAtUtcColumns = ["CompanyId", "RecordedAtUtc"];
    private static readonly string[] CompanyIdRecordedByUserIdColumns = ["CompanyId", "RecordedByUserId"];
    private static readonly string[] CompanyIdRunCodeColumns = ["CompanyId", "RunCode"];
    private static readonly string[] CompanyIdCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdUpdatedByUserIdColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdPolicyCodeColumns = ["CompanyId", "PolicyCode"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "OperationalDiagnosticsBundle",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                BundleCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                ApplicationVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                SchemaVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                GitCommitSha = table.Column<string>(type: "char(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_BIN2"),
                ComplianceStatus = table.Column<byte>(type: "tinyint", nullable: false),
                ManifestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ManifestSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                GeneratedByUserId = table.Column<long>(type: "bigint", nullable: false),
                GeneratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperationalDiagnosticsBundle", x => x.Id);
                table.UniqueConstraint("AK_OperationalDiagnosticsBundle_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_OperationalDiagnosticsBundle_ComplianceStatus", "[ComplianceStatus] IN (1,2,3,4)");
                table.ForeignKey(
                    name: "FK_OperationalDiagnosticsBundle_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_OperationalDiagnosticsBundle_User_CompanyId_GeneratedByUserId",
                    columns: x => new { x.CompanyId, x.GeneratedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "OperationalRehearsalRun",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                RunCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                ApplicationVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                SchemaVersion = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                GitCommitSha = table.Column<string>(type: "char(40)", maxLength: 40, nullable: false, collation: "Latin1_General_100_BIN2"),
                ArtifactSha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                MeasuredRpoSeconds = table.Column<int>(type: "int", nullable: false),
                MeasuredRtoSeconds = table.Column<int>(type: "int", nullable: false),
                IntegrityIssueCount = table.Column<int>(type: "int", nullable: false),
                TrialBalanceDiff = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                ArReconciliationDiff = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                ApReconciliationDiff = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                DocumentRecoveryPassed = table.Column<bool>(type: "bit", nullable: false),
                PrivacyReconciliationPassed = table.Column<bool>(type: "bit", nullable: false),
                EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                EvidenceSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RecordedByUserId = table.Column<long>(type: "bigint", nullable: false),
                RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperationalRehearsalRun", x => x.Id);
                table.UniqueConstraint("AK_OperationalRehearsalRun_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_OperationalRehearsalRun_Kind", "[Kind] IN (1,2,3,4)");
                table.CheckConstraint("CK_OperationalRehearsalRun_Metrics", "[MeasuredRpoSeconds] >= 0 AND [MeasuredRtoSeconds] >= 0 AND [IntegrityIssueCount] >= 0");
                table.CheckConstraint("CK_OperationalRehearsalRun_Outcome", "[Outcome] IN (1,2)");
                table.ForeignKey(
                    name: "FK_OperationalRehearsalRun_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_OperationalRehearsalRun_User_CompanyId_RecordedByUserId",
                    columns: x => new { x.CompanyId, x.RecordedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "OperationalSlaPolicy",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PolicyCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                TargetRpoSeconds = table.Column<int>(type: "int", nullable: false),
                TargetRtoSeconds = table.Column<int>(type: "int", nullable: false),
                MaxBackupAgeHours = table.Column<int>(type: "int", nullable: false),
                RehearsalCadenceDays = table.Column<int>(type: "int", nullable: false),
                MaxDatabaseSizeMb = table.Column<int>(type: "int", nullable: false),
                MaxOutboxBacklogCount = table.Column<int>(type: "int", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperationalSlaPolicy", x => x.Id);
                table.UniqueConstraint("AK_OperationalSlaPolicy_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_OperationalSlaPolicy_Bounds", "[TargetRpoSeconds] >= 60 AND [TargetRtoSeconds] >= 60 AND [MaxBackupAgeHours] >= 1 AND [RehearsalCadenceDays] >= 1 AND [MaxDatabaseSizeMb] >= 64 AND [MaxOutboxBacklogCount] >= 0");
                table.CheckConstraint("CK_OperationalSlaPolicy_Status", "[Status] IN (1,2)");
                table.ForeignKey(
                    name: "FK_OperationalSlaPolicy_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_OperationalSlaPolicy_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_OperationalSlaPolicy_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OperationalDiagnosticsBundle_CompanyId_GeneratedAtUtc",
            schema: "acct",
            table: "OperationalDiagnosticsBundle",
            columns: CompanyIdGeneratedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalDiagnosticsBundle_CompanyId_GeneratedByUserId",
            schema: "acct",
            table: "OperationalDiagnosticsBundle",
            columns: CompanyIdGeneratedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_OperationalDiagnosticsBundle_Company_BundleCode",
            schema: "acct",
            table: "OperationalDiagnosticsBundle",
            columns: CompanyIdBundleCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_OperationalDiagnosticsBundle_Company_CommandId",
            schema: "acct",
            table: "OperationalDiagnosticsBundle",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalRehearsalRun_CompanyId_RecordedAtUtc",
            schema: "acct",
            table: "OperationalRehearsalRun",
            columns: CompanyIdRecordedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalRehearsalRun_CompanyId_RecordedByUserId",
            schema: "acct",
            table: "OperationalRehearsalRun",
            columns: CompanyIdRecordedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_OperationalRehearsalRun_Company_CommandId",
            schema: "acct",
            table: "OperationalRehearsalRun",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_OperationalRehearsalRun_Company_RunCode",
            schema: "acct",
            table: "OperationalRehearsalRun",
            columns: CompanyIdRunCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalSlaPolicy_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "OperationalSlaPolicy",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_OperationalSlaPolicy_CompanyId_UpdatedByUserId",
            schema: "acct",
            table: "OperationalSlaPolicy",
            columns: CompanyIdUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_OperationalSlaPolicy_Company_Active",
            schema: "acct",
            table: "OperationalSlaPolicy",
            column: "CompanyId",
            unique: true,
            filter: "[Status] = 1");

        migrationBuilder.CreateIndex(
            name: "UX_OperationalSlaPolicy_Company_PolicyCode",
            schema: "acct",
            table: "OperationalSlaPolicy",
            columns: CompanyIdPolicyCodeColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_OperationalRehearsalRun_AppendOnly]
            ON [acct].[OperationalRehearsalRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51049, 'acct.OperationalRehearsalRun is append-only.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_OperationalSlaPolicy_ImmutableArchived]
            ON [acct].[OperationalSlaPolicy]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51050, 'acct.OperationalSlaPolicy records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                )
                BEGIN
                    THROW 51050, 'acct.OperationalSlaPolicy archived records are immutable and cannot be modified.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_OperationalDiagnosticsBundle_AppendOnly]
            ON [acct].[OperationalDiagnosticsBundle]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51051, 'acct.OperationalDiagnosticsBundle is append-only.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_OperationalDiagnosticsBundle_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_OperationalSlaPolicy_ImmutableArchived];
            DROP TRIGGER IF EXISTS [acct].[TR_OperationalRehearsalRun_AppendOnly];
            """);

        migrationBuilder.DropTable(
            name: "OperationalDiagnosticsBundle",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "OperationalRehearsalRun",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "OperationalSlaPolicy",
            schema: "acct");
    }
}
