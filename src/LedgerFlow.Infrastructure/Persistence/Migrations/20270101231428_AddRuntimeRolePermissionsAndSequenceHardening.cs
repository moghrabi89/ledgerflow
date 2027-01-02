using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddRuntimeRolePermissionsAndSequenceHardening : Migration
{
    private static readonly string[] DocumentSequencePrefixColumns =
    [
        "CompanyId",
        "FiscalYearId",
        "DocumentType",
        "Prefix"
    ];

    private static readonly string[] DocumentSequenceLegacyColumns =
    [
        "CompanyId",
        "FiscalYearId",
        "DocumentType"
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropIndex(
            name: "IX_DocumentSequence_CompanyId_FiscalYearId_DocumentType",
            schema: "acct",
            table: "DocumentSequence");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentSequence_CompanyId_FiscalYearId_DocumentType_Prefix",
            schema: "acct",
            table: "DocumentSequence",
            columns: DocumentSequencePrefixColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_app') IS NOT NULL
            BEGIN
                IF SCHEMA_ID(N'wf') IS NOT NULL
                    GRANT SELECT, INSERT, UPDATE ON SCHEMA::[wf] TO [ledgerflow_app];

                IF SCHEMA_ID(N'privacy') IS NOT NULL
                    GRANT SELECT, INSERT, UPDATE ON SCHEMA::[privacy] TO [ledgerflow_app];

                IF SCHEMA_ID(N'docs') IS NOT NULL
                    GRANT SELECT, INSERT, UPDATE ON SCHEMA::[docs] TO [ledgerflow_app];

                IF SCHEMA_ID(N'integration') IS NOT NULL
                    GRANT SELECT, INSERT, UPDATE ON SCHEMA::[integration] TO [ledgerflow_app];

                IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
                    GRANT SELECT ON OBJECT::[dbo].[__EFMigrationsHistory] TO [ledgerflow_app];
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            IF DATABASE_PRINCIPAL_ID(N'ledgerflow_app') IS NOT NULL
            BEGIN
                IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
                    REVOKE SELECT ON OBJECT::[dbo].[__EFMigrationsHistory] FROM [ledgerflow_app];

                IF SCHEMA_ID(N'integration') IS NOT NULL
                    REVOKE SELECT, INSERT, UPDATE ON SCHEMA::[integration] FROM [ledgerflow_app];

                IF SCHEMA_ID(N'docs') IS NOT NULL
                    REVOKE SELECT, INSERT, UPDATE ON SCHEMA::[docs] FROM [ledgerflow_app];

                IF SCHEMA_ID(N'privacy') IS NOT NULL
                    REVOKE SELECT, INSERT, UPDATE ON SCHEMA::[privacy] FROM [ledgerflow_app];

                IF SCHEMA_ID(N'wf') IS NOT NULL
                    REVOKE SELECT, INSERT, UPDATE ON SCHEMA::[wf] FROM [ledgerflow_app];
            END;
            """);

        migrationBuilder.DropIndex(
            name: "IX_DocumentSequence_CompanyId_FiscalYearId_DocumentType_Prefix",
            schema: "acct",
            table: "DocumentSequence");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentSequence_CompanyId_FiscalYearId_DocumentType",
            schema: "acct",
            table: "DocumentSequence",
            columns: DocumentSequenceLegacyColumns,
            unique: true);
    }
}
