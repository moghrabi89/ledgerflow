using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAdvancedAuditAndCompliancePersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdSealedByUserIdColumns = ["CompanyId", "SealedByUserId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdSequenceNoColumns = ["CompanyId", "SequenceNo"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdGeneratedByUserIdColumns = ["CompanyId", "GeneratedByUserId"];
    private static readonly string[] CompanyIdPackCodeColumns = ["CompanyId", "PackCode"];
    private static readonly string[] CompanyIdCheckpointKeyStatusColumns = ["CompanyId", "CheckpointKey", "Status"];
    private static readonly string[] CompanyIdRecordedByUserIdColumns = ["CompanyId", "RecordedByUserId"];
    private static readonly string[] CompanyIdRevokedByUserIdColumns = ["CompanyId", "RevokedByUserId"];
    private static readonly string[] CompanyIdAttestationCodeColumns = ["CompanyId", "AttestationCode"];
    private static readonly string[] CompanyIdAcknowledgedByUserIdColumns = ["CompanyId", "AcknowledgedByUserId"];
    private static readonly string[] CompanyIdDetectedByUserIdColumns = ["CompanyId", "DetectedByUserId"];
    private static readonly string[] CompanyIdFingerprintSha256Columns = ["CompanyId", "FingerprintSha256"];
    private static readonly string[] CompanyIdResolvedByUserIdColumns = ["CompanyId", "ResolvedByUserId"];
    private static readonly string[] CompanyIdStatusSeverityColumns = ["CompanyId", "Status", "Severity"];
    private static readonly string[] CompanyIdFindingCodeColumns = ["CompanyId", "FindingCode"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "AuditChainSeal",
            schema: "audit",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SequenceNo = table.Column<long>(type: "bigint", nullable: false),
                FromAuditEventId = table.Column<long>(type: "bigint", nullable: false),
                ToAuditEventId = table.Column<long>(type: "bigint", nullable: false),
                EventCount = table.Column<int>(type: "int", nullable: false),
                PreviousSealHashSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                ChainRootSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                SealHashSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                SealedByUserId = table.Column<long>(type: "bigint", nullable: false),
                SealedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditChainSeal", x => x.Id);
                table.UniqueConstraint("AK_AuditChainSeal_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AuditChainSeal_Range", "[SequenceNo] >= 1 AND [FromAuditEventId] >= 1 AND [ToAuditEventId] >= [FromAuditEventId] AND [EventCount] >= 1");
                table.ForeignKey(
                    name: "FK_AuditChainSeal_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AuditChainSeal_User_CompanyId_SealedByUserId",
                    columns: x => new { x.CompanyId, x.SealedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "AuditEvidencePack",
            schema: "audit",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PackCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: true),
                FromUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ToUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                AuditEventCount = table.Column<int>(type: "int", nullable: false),
                SealCount = table.Column<int>(type: "int", nullable: false),
                FindingCount = table.Column<int>(type: "int", nullable: false),
                DocumentEvidenceCount = table.Column<int>(type: "int", nullable: false),
                ManifestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ManifestSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                GeneratedByUserId = table.Column<long>(type: "bigint", nullable: false),
                GeneratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEvidencePack", x => x.Id);
                table.UniqueConstraint("AK_AuditEvidencePack_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AuditEvidencePack_Window", "[ToUtc] >= [FromUtc] AND [AuditEventCount] >= 0 AND [SealCount] >= 0 AND [FindingCount] >= 0 AND [DocumentEvidenceCount] >= 0");
                table.ForeignKey(
                    name: "FK_AuditEvidencePack_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AuditEvidencePack_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AuditEvidencePack_User_CompanyId_GeneratedByUserId",
                    columns: x => new { x.CompanyId, x.GeneratedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ComplianceAttestation",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                AttestationCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CheckpointKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                ScopeDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                AuthorityReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AttestedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                AttestedOn = table.Column<DateOnly>(type: "date", nullable: false),
                ValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                IsExternalProfessionalSignOff = table.Column<bool>(type: "bit", nullable: false),
                ResidualRisks = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RecordedByUserId = table.Column<long>(type: "bigint", nullable: false),
                RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                RevokedByUserId = table.Column<long>(type: "bigint", nullable: true),
                RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                RevocationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplianceAttestation", x => x.Id);
                table.UniqueConstraint("AK_ComplianceAttestation_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_ComplianceAttestation_Status", "[Status] IN (1,2)");
                table.CheckConstraint("CK_ComplianceAttestation_Validity", "[ValidUntil] >= [AttestedOn]");
                table.ForeignKey(
                    name: "FK_ComplianceAttestation_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_ComplianceAttestation_User_CompanyId_RecordedByUserId",
                    columns: x => new { x.CompanyId, x.RecordedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_ComplianceAttestation_User_CompanyId_RevokedByUserId",
                    columns: x => new { x.CompanyId, x.RevokedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "ComplianceFinding",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FindingCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Category = table.Column<byte>(type: "tinyint", nullable: false),
                Severity = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                SubjectType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectId = table.Column<long>(type: "bigint", nullable: true),
                Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Details = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                FingerprintSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                DetectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                DetectedByUserId = table.Column<long>(type: "bigint", nullable: false),
                AcknowledgedByUserId = table.Column<long>(type: "bigint", nullable: true),
                AcknowledgedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                ResolutionNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                ResolvedByUserId = table.Column<long>(type: "bigint", nullable: true),
                ResolvedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComplianceFinding", x => x.Id);
                table.UniqueConstraint("AK_ComplianceFinding_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_ComplianceFinding_Category", "[Category] IN (1,2,3,4,5,6)");
                table.CheckConstraint("CK_ComplianceFinding_Severity", "[Severity] IN (1,2,3,4)");
                table.CheckConstraint("CK_ComplianceFinding_Status", "[Status] IN (1,2,3)");
                table.ForeignKey(
                    name: "FK_ComplianceFinding_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_ComplianceFinding_User_CompanyId_AcknowledgedByUserId",
                    columns: x => new { x.CompanyId, x.AcknowledgedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_ComplianceFinding_User_CompanyId_DetectedByUserId",
                    columns: x => new { x.CompanyId, x.DetectedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_ComplianceFinding_User_CompanyId_ResolvedByUserId",
                    columns: x => new { x.CompanyId, x.ResolvedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditChainSeal_CompanyId_SealedByUserId",
            schema: "audit",
            table: "AuditChainSeal",
            columns: CompanyIdSealedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AuditChainSeal_Company_CommandId",
            schema: "audit",
            table: "AuditChainSeal",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_AuditChainSeal_Company_SequenceNo",
            schema: "audit",
            table: "AuditChainSeal",
            columns: CompanyIdSequenceNoColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvidencePack_CompanyId_FiscalYearId",
            schema: "audit",
            table: "AuditEvidencePack",
            columns: CompanyIdFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvidencePack_CompanyId_GeneratedByUserId",
            schema: "audit",
            table: "AuditEvidencePack",
            columns: CompanyIdGeneratedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AuditEvidencePack_Company_CommandId",
            schema: "audit",
            table: "AuditEvidencePack",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_AuditEvidencePack_Company_PackCode",
            schema: "audit",
            table: "AuditEvidencePack",
            columns: CompanyIdPackCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceAttestation_CompanyId_CheckpointKey_Status",
            schema: "acct",
            table: "ComplianceAttestation",
            columns: CompanyIdCheckpointKeyStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceAttestation_CompanyId_RecordedByUserId",
            schema: "acct",
            table: "ComplianceAttestation",
            columns: CompanyIdRecordedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceAttestation_CompanyId_RevokedByUserId",
            schema: "acct",
            table: "ComplianceAttestation",
            columns: CompanyIdRevokedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_ComplianceAttestation_Company_AttestationCode",
            schema: "acct",
            table: "ComplianceAttestation",
            columns: CompanyIdAttestationCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceFinding_CompanyId_AcknowledgedByUserId",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdAcknowledgedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceFinding_CompanyId_DetectedByUserId",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdDetectedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceFinding_CompanyId_FingerprintSha256",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdFingerprintSha256Columns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceFinding_CompanyId_ResolvedByUserId",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdResolvedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_ComplianceFinding_CompanyId_Status_Severity",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdStatusSeverityColumns);

        migrationBuilder.CreateIndex(
            name: "UX_ComplianceFinding_Company_FindingCode",
            schema: "acct",
            table: "ComplianceFinding",
            columns: CompanyIdFindingCodeColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_app') IS NOT NULL
            BEGIN
                DENY UPDATE, DELETE ON OBJECT::[audit].[AuditChainSeal] TO [ledgerflow_app];
                DENY UPDATE, DELETE ON OBJECT::[audit].[AuditEvidencePack] TO [ledgerflow_app];
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [audit].[TR_AuditChainSeal_AppendOnly]
            ON [audit].[AuditChainSeal]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51042, 'audit.AuditChainSeal is append-only.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [audit].[TR_AuditEvidencePack_AppendOnly]
            ON [audit].[AuditEvidencePack]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51043, 'audit.AuditEvidencePack is append-only.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_ComplianceFinding_ImmutableResolved]
            ON [acct].[ComplianceFinding]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51044, 'acct.ComplianceFinding records are immutable governance evidence and cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 3
                )
                BEGIN
                    THROW 51044, 'acct.ComplianceFinding resolved records are immutable and cannot be modified.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_ComplianceAttestation_ImmutableRevoked]
            ON [acct].[ComplianceAttestation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51045, 'acct.ComplianceAttestation records are immutable governance evidence and cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                       OR (
                           d.[Status] = 1
                           AND (
                               NOT (d.[Status] = 1 AND i.[Status] = 2)
                               OR i.[CompanyId] <> d.[CompanyId]
                               OR i.[AttestationCode] <> d.[AttestationCode]
                               OR i.[CheckpointKey] <> d.[CheckpointKey]
                               OR i.[ScopeDescription] <> d.[ScopeDescription]
                               OR i.[AuthorityReference] <> d.[AuthorityReference]
                               OR i.[AttestedBy] <> d.[AttestedBy]
                               OR i.[AttestedOn] <> d.[AttestedOn]
                               OR i.[ValidUntil] <> d.[ValidUntil]
                               OR i.[IsExternalProfessionalSignOff] <> d.[IsExternalProfessionalSignOff]
                               OR i.[RecordedByUserId] <> d.[RecordedByUserId]
                               OR i.[RecordedAtUtc] <> d.[RecordedAtUtc]
                           )
                       )
                )
                BEGIN
                    THROW 51045, 'acct.ComplianceAttestation active or revoked records are immutable except for governed Active-to-Revoked transition.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_ComplianceAttestation_ImmutableRevoked];
            DROP TRIGGER IF EXISTS [acct].[TR_ComplianceFinding_ImmutableResolved];
            DROP TRIGGER IF EXISTS [audit].[TR_AuditEvidencePack_AppendOnly];
            DROP TRIGGER IF EXISTS [audit].[TR_AuditChainSeal_AppendOnly];
            """);

        migrationBuilder.DropTable(
            name: "AuditChainSeal",
            schema: "audit");

        migrationBuilder.DropTable(
            name: "AuditEvidencePack",
            schema: "audit");

        migrationBuilder.DropTable(
            name: "ComplianceAttestation",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ComplianceFinding",
            schema: "acct");
    }
}
