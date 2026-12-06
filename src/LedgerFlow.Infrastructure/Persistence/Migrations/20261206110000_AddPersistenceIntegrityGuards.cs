using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LedgerFlowDbContext))]
[Migration("20261206110000_AddPersistenceIntegrityGuards")]
public sealed class AddPersistenceIntegrityGuards : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_app') IS NULL
                EXEC(N'CREATE ROLE [ledgerflow_app] AUTHORIZATION [dbo];');

            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_migration') IS NULL
                EXEC(N'CREATE ROLE [ledgerflow_migration] AUTHORIZATION [dbo];');

            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_readonly') IS NULL
                EXEC(N'CREATE ROLE [ledgerflow_readonly] AUTHORIZATION [dbo];');

            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[core] TO [ledgerflow_app];
            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[acct] TO [ledgerflow_app];
            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[sec] TO [ledgerflow_app];
            GRANT SELECT, INSERT ON SCHEMA::[audit] TO [ledgerflow_app];
            DENY UPDATE, DELETE ON OBJECT::[audit].[AuditEvent] TO [ledgerflow_app];

            GRANT CREATE TABLE, CREATE VIEW, CREATE PROCEDURE, CREATE FUNCTION TO [ledgerflow_migration];
            GRANT VIEW DEFINITION TO [ledgerflow_migration];
            GRANT CONTROL ON SCHEMA::[core] TO [ledgerflow_migration];
            GRANT CONTROL ON SCHEMA::[acct] TO [ledgerflow_migration];
            GRANT CONTROL ON SCHEMA::[sec] TO [ledgerflow_migration];
            GRANT CONTROL ON SCHEMA::[audit] TO [ledgerflow_migration];
            GRANT SELECT, INSERT, UPDATE, DELETE ON OBJECT::[dbo].[__EFMigrationsHistory] TO [ledgerflow_migration];

            GRANT SELECT ON SCHEMA::[core] TO [ledgerflow_readonly];
            GRANT SELECT ON SCHEMA::[acct] TO [ledgerflow_readonly];
            GRANT SELECT ON SCHEMA::[sec] TO [ledgerflow_readonly];
            GRANT SELECT ON SCHEMA::[audit] TO [ledgerflow_readonly];
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [audit].[TR_AuditEvent_AppendOnly]
            ON [audit].[AuditEvent]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51001, 'audit.AuditEvent is append-only.', 1;
            END;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            IF OBJECT_ID(N'[audit].[TR_AuditEvent_AppendOnly]', N'TR') IS NOT NULL
                DROP TRIGGER [audit].[TR_AuditEvent_AppendOnly];

            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_readonly') IS NOT NULL
                DROP ROLE [ledgerflow_readonly];

            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_app') IS NOT NULL
                DROP ROLE [ledgerflow_app];

            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_migration') IS NOT NULL
                DROP ROLE [ledgerflow_migration];
            """);
    }
}
