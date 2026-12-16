using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

public partial class AddIntegrationPersistenceFoundation : Migration
{
    private static readonly string[] CompanyIdentityColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyCorrelationColumns = ["CompanyId", "CorrelationId"];
    private static readonly string[] InboxStatusColumns = ["CompanyId", "Status", "ReceivedAtUtc"];
    private static readonly string[] InboxIdentityColumns = ["CompanyId", "SystemKey", "IdentityKeySha256"];
    private static readonly string[] OutboxStatusColumns = ["CompanyId", "Status", "NextAttemptAtUtc"];
    private static readonly string[] OutboxIdempotencyColumns = ["CompanyId", "SystemKey", "IdempotencyKeySha256"];
    private static readonly string[] OutboxRemoteReferenceColumns = ["CompanyId", "SystemKey", "RemoteExternalId"];
    private static readonly string[] AttemptIdentityColumns = ["CompanyId", "OutboxMessageId", "AttemptNumber"];
    private static readonly string[] AttemptStatusColumns = ["CompanyId", "Outcome", "StartedAtUtc"];
    private static readonly string[] AuditActorColumns = ["CompanyId", "ActorUserId"];
    private static readonly string[] AuditCorrelationColumns = ["CompanyId", "CorrelationId", "OccurredAtUtc"];
    private static readonly string[] AuditEventColumns = ["CompanyId", "SystemKey", "EventType", "OccurredAtUtc"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "integration");

        migrationBuilder.CreateTable(
            name: "InboxMessage",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SystemKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                ExternalId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false, collation: "Latin1_General_100_BIN2"),
                IdentityKeySha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ContractMajor = table.Column<int>(type: "int", nullable: false),
                ContractMinor = table.Column<int>(type: "int", nullable: false),
                Payload = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                PayloadHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                FailureCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                ReceivedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                ProcessedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InboxMessage", x => x.Id);
                table.ForeignKey(
                    name: "FK_InboxMessage_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "OutboxMessage",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                SystemKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Operation = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                IdempotencyKeySha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ContractMajor = table.Column<int>(type: "int", nullable: false),
                ContractMinor = table.Column<int>(type: "int", nullable: false),
                Payload = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                PayloadHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                AttemptCount = table.Column<int>(type: "int", nullable: false),
                MaxAttempts = table.Column<int>(type: "int", nullable: false),
                NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RemoteAcknowledged = table.Column<bool>(type: "bit", nullable: false),
                RemoteExternalId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true, collation: "Latin1_General_100_BIN2"),
                LastFailureKind = table.Column<byte>(type: "tinyint", nullable: true),
                LastFailureCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                CompletedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                DeadLetteredAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxMessage", x => x.Id);
                table.UniqueConstraint(
                    "AK_OutboxMessage_CompanyId_Id",
                    x => new { x.CompanyId, x.Id });
                table.ForeignKey(
                    name: "FK_OutboxMessage_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "AuditRecord",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SystemKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                EventType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SubjectId = table.Column<long>(type: "bigint", nullable: true),
                DetailHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                ActorUserId = table.Column<long>(type: "bigint", nullable: true),
                OccurredAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditRecord", x => x.Id);
                table.ForeignKey(
                    name: "FK_AuditRecord_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AuditRecord_User_CompanyId_ActorUserId",
                    columns: x => new { x.CompanyId, x.ActorUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.CreateTable(
            name: "DeliveryAttempt",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                OutboxMessageId = table.Column<long>(type: "bigint", nullable: false),
                AttemptNumber = table.Column<int>(type: "int", nullable: false),
                StartedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                CompletedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                FailureKind = table.Column<byte>(type: "tinyint", nullable: true),
                FailureCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                RemoteAcknowledged = table.Column<bool>(type: "bit", nullable: false),
                ResponseHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                RemoteExternalId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true, collation: "Latin1_General_100_BIN2")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeliveryAttempt", x => x.Id);
                table.ForeignKey(
                    name: "FK_DeliveryAttempt_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_DeliveryAttempt_OutboxMessage_CompanyId_OutboxMessageId",
                    columns: x => new { x.CompanyId, x.OutboxMessageId },
                    principalSchema: "integration",
                    principalTable: "OutboxMessage",
                    principalColumns: CompanyIdentityColumns);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_ContractVersion",
            schema: "integration",
            table: "InboxMessage",
            sql: "[ContractMajor] >= 0 AND [ContractMinor] >= 0");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_IdentityHash",
            schema: "integration",
            table: "InboxMessage",
            sql: "LEN([IdentityKeySha256]) = 64");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_Payload",
            schema: "integration",
            table: "InboxMessage",
            sql: "DATALENGTH([Payload]) > 0 AND LEN([PayloadHashSha256]) = 64");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_Status",
            schema: "integration",
            table: "InboxMessage",
            sql: "[Status] BETWEEN 0 AND 4");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_ProcessingState",
            schema: "integration",
            table: "InboxMessage",
            sql: "([Status] IN (0, 1) AND [ProcessedAtUtc] IS NULL) OR ([Status] IN (2, 3, 4) AND [ProcessedAtUtc] IS NOT NULL)");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationInboxMessage_FailureState",
            schema: "integration",
            table: "InboxMessage",
            sql: "([Status] IN (0, 1, 2) AND [FailureCode] IS NULL) OR ([Status] IN (3, 4) AND [FailureCode] IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_ContractVersion",
            schema: "integration",
            table: "OutboxMessage",
            sql: "[ContractMajor] >= 0 AND [ContractMinor] >= 0");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_IdempotencyHash",
            schema: "integration",
            table: "OutboxMessage",
            sql: "LEN([IdempotencyKeySha256]) = 64");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_Payload",
            schema: "integration",
            table: "OutboxMessage",
            sql: "DATALENGTH([Payload]) > 0 AND LEN([PayloadHashSha256]) = 64");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_Status",
            schema: "integration",
            table: "OutboxMessage",
            sql: "[Status] BETWEEN 0 AND 3");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_Attempts",
            schema: "integration",
            table: "OutboxMessage",
            sql: "[MaxAttempts] BETWEEN 1 AND 10 AND [AttemptCount] BETWEEN 0 AND [MaxAttempts]");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationOutboxMessage_State",
            schema: "integration",
            table: "OutboxMessage",
            sql: "([Status] IN (0, 1) AND [CompletedAtUtc] IS NULL AND [DeadLetteredAtUtc] IS NULL) OR ([Status] = 2 AND [CompletedAtUtc] IS NOT NULL AND [DeadLetteredAtUtc] IS NULL AND [RemoteAcknowledged] = 1) OR ([Status] = 3 AND [CompletedAtUtc] IS NULL AND [DeadLetteredAtUtc] IS NOT NULL AND [LastFailureKind] IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationDeliveryAttempt_Number",
            schema: "integration",
            table: "DeliveryAttempt",
            sql: "[AttemptNumber] > 0");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationDeliveryAttempt_Outcome",
            schema: "integration",
            table: "DeliveryAttempt",
            sql: "[Outcome] BETWEEN 0 AND 3");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationDeliveryAttempt_Timeline",
            schema: "integration",
            table: "DeliveryAttempt",
            sql: "[CompletedAtUtc] IS NULL OR [CompletedAtUtc] >= [StartedAtUtc]");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationDeliveryAttempt_State",
            schema: "integration",
            table: "DeliveryAttempt",
            sql: "([Outcome] = 0 AND [CompletedAtUtc] IS NULL AND [FailureKind] IS NULL AND [FailureCode] IS NULL AND [RemoteAcknowledged] = 0) OR ([Outcome] = 1 AND [CompletedAtUtc] IS NOT NULL AND [FailureKind] IS NULL AND [FailureCode] IS NULL AND [RemoteAcknowledged] = 1) OR ([Outcome] IN (2, 3) AND [CompletedAtUtc] IS NOT NULL AND [FailureKind] IS NOT NULL AND [RemoteAcknowledged] = 0)");
        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationDeliveryAttempt_ResponseHash",
            schema: "integration",
            table: "DeliveryAttempt",
            sql: "[ResponseHashSha256] IS NULL OR LEN([ResponseHashSha256]) = 64");

        migrationBuilder.AddCheckConstraint(
            name: "CK_IntegrationAuditRecord_DetailHash",
            schema: "integration",
            table: "AuditRecord",
            sql: "[DetailHashSha256] IS NULL OR LEN([DetailHashSha256]) = 64");

        migrationBuilder.CreateIndex(
            name: "IX_InboxMessage_CompanyId_CorrelationId",
            schema: "integration",
            table: "InboxMessage",
            columns: CompanyCorrelationColumns);
        migrationBuilder.CreateIndex(
            name: "IX_InboxMessage_CompanyId_Status_ReceivedAtUtc",
            schema: "integration",
            table: "InboxMessage",
            columns: InboxStatusColumns);
        migrationBuilder.CreateIndex(
            name: "IX_InboxMessage_CompanyId_SystemKey_IdentityKeySha256",
            schema: "integration",
            table: "InboxMessage",
            columns: InboxIdentityColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_CompanyId_CorrelationId",
            schema: "integration",
            table: "OutboxMessage",
            columns: CompanyCorrelationColumns);
        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_CompanyId_Status_NextAttemptAtUtc",
            schema: "integration",
            table: "OutboxMessage",
            columns: OutboxStatusColumns);
        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_CompanyId_SystemKey_IdempotencyKeySha256",
            schema: "integration",
            table: "OutboxMessage",
            columns: OutboxIdempotencyColumns,
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_CompanyId_SystemKey_RemoteExternalId",
            schema: "integration",
            table: "OutboxMessage",
            columns: OutboxRemoteReferenceColumns);

        migrationBuilder.CreateIndex(
            name: "IX_DeliveryAttempt_CompanyId_OutboxMessageId_AttemptNumber",
            schema: "integration",
            table: "DeliveryAttempt",
            columns: AttemptIdentityColumns,
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_DeliveryAttempt_CompanyId_Outcome_StartedAtUtc",
            schema: "integration",
            table: "DeliveryAttempt",
            columns: AttemptStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AuditRecord_CompanyId_ActorUserId",
            schema: "integration",
            table: "AuditRecord",
            columns: AuditActorColumns);
        migrationBuilder.CreateIndex(
            name: "IX_AuditRecord_CompanyId_CorrelationId_OccurredAtUtc",
            schema: "integration",
            table: "AuditRecord",
            columns: AuditCorrelationColumns);
        migrationBuilder.CreateIndex(
            name: "IX_AuditRecord_CompanyId_SystemKey_EventType_OccurredAtUtc",
            schema: "integration",
            table: "AuditRecord",
            columns: AuditEventColumns);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "DeliveryAttempt", schema: "integration");
        migrationBuilder.DropTable(name: "AuditRecord", schema: "integration");
        migrationBuilder.DropTable(name: "InboxMessage", schema: "integration");
        migrationBuilder.DropTable(name: "OutboxMessage", schema: "integration");
    }
}
