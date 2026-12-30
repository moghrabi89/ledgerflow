using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddReportingAndBusinessIntelligencePersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdCreatedByUserIdColumns = ["CompanyId", "CreatedByUserId"];
    private static readonly string[] CompanyIdUpdatedByUserIdColumns = ["CompanyId", "UpdatedByUserId"];
    private static readonly string[] CompanyIdFiscalYearIdKpiCodeColumns = ["CompanyId", "FiscalYearId", "KpiCode"];
    private static readonly string[] CompanyIdAccountingPeriodIdColumns = ["CompanyId", "AccountingPeriodId"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdGeneratedByUserIdColumns = ["CompanyId", "GeneratedByUserId"];
    private static readonly string[] CompanyIdCommandIdColumns = ["CompanyId", "CommandId"];
    private static readonly string[] CompanyIdPackCodeColumns = ["CompanyId", "PackCode"];
    private static readonly string[] CompanyIdKindStatusColumns = ["CompanyId", "Kind", "Status"];
    private static readonly string[] CompanyIdReportCodeColumns = ["CompanyId", "ReportCode"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.CreateTable(
            name: "AnalyticsKpiTarget",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: true),
                KpiCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                Direction = table.Column<byte>(type: "tinyint", nullable: false),
                TargetValue = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                WarningThreshold = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                CriticalThreshold = table.Column<decimal>(type: "decimal(19,3)", precision: 19, scale: 3, nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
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
                table.PrimaryKey("PK_AnalyticsKpiTarget", x => x.Id);
                table.UniqueConstraint("AK_AnalyticsKpiTarget_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AnalyticsKpiTarget_Direction", "[Direction] IN (1,2)");
                table.CheckConstraint("CK_AnalyticsKpiTarget_Status", "[Status] IN (1,2)");
                table.ForeignKey(
                    name: "FK_AnalyticsKpiTarget_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AnalyticsKpiTarget_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AnalyticsKpiTarget_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AnalyticsKpiTarget_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "AnalyticsManagementPack",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PackCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                AccountingPeriodId = table.Column<long>(type: "bigint", nullable: true),
                AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                TitleEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TitleAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                KpiCount = table.Column<int>(type: "int", nullable: false),
                WarningCount = table.Column<int>(type: "int", nullable: false),
                CriticalCount = table.Column<int>(type: "int", nullable: false),
                ManifestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ManifestSha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                GeneratedByUserId = table.Column<long>(type: "bigint", nullable: false),
                GeneratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AnalyticsManagementPack", x => x.Id);
                table.UniqueConstraint("AK_AnalyticsManagementPack_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AnalyticsManagementPack_Counts", "[KpiCount] >= 0 AND [WarningCount] >= 0 AND [CriticalCount] >= 0");
                table.ForeignKey(
                    name: "FK_AnalyticsManagementPack_AccountingPeriod_CompanyId_AccountingPeriodId",
                    columns: x => new { x.CompanyId, x.AccountingPeriodId },
                    principalSchema: "acct",
                    principalTable: "AccountingPeriod",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AnalyticsManagementPack_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AnalyticsManagementPack_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AnalyticsManagementPack_User_CompanyId_GeneratedByUserId",
                    columns: x => new { x.CompanyId, x.GeneratedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateTable(
            name: "AnalyticsSavedReport",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                ReportCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                IsShared = table.Column<bool>(type: "bit", nullable: false),
                Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AnalyticsSavedReport", x => x.Id);
                table.UniqueConstraint("AK_AnalyticsSavedReport_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_AnalyticsSavedReport_Kind", "[Kind] IN (1,2,3,4)");
                table.CheckConstraint("CK_AnalyticsSavedReport_Status", "[Status] IN (1,2)");
                table.ForeignKey(
                    name: "FK_AnalyticsSavedReport_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_AnalyticsSavedReport_User_CompanyId_CreatedByUserId",
                    columns: x => new { x.CompanyId, x.CreatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
                table.ForeignKey(
                    name: "FK_AnalyticsSavedReport_User_CompanyId_UpdatedByUserId",
                    columns: x => new { x.CompanyId, x.UpdatedByUserId },
                    principalSchema: "sec",
                    principalTable: "User",
                    principalColumns: CompanyIdIdColumns);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsKpiTarget_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "AnalyticsKpiTarget",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsKpiTarget_CompanyId_UpdatedByUserId",
            schema: "acct",
            table: "AnalyticsKpiTarget",
            columns: CompanyIdUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AnalyticsKpiTarget_Company_FY_Kpi_Active",
            schema: "acct",
            table: "AnalyticsKpiTarget",
            columns: CompanyIdFiscalYearIdKpiCodeColumns,
            unique: true,
            filter: "[Status] = 1");

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsManagementPack_CompanyId_AccountingPeriodId",
            schema: "acct",
            table: "AnalyticsManagementPack",
            columns: CompanyIdAccountingPeriodIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsManagementPack_CompanyId_FiscalYearId",
            schema: "acct",
            table: "AnalyticsManagementPack",
            columns: CompanyIdFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsManagementPack_CompanyId_GeneratedByUserId",
            schema: "acct",
            table: "AnalyticsManagementPack",
            columns: CompanyIdGeneratedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AnalyticsManagementPack_Company_CommandId",
            schema: "acct",
            table: "AnalyticsManagementPack",
            columns: CompanyIdCommandIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_AnalyticsManagementPack_Company_PackCode",
            schema: "acct",
            table: "AnalyticsManagementPack",
            columns: CompanyIdPackCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsSavedReport_CompanyId_CreatedByUserId",
            schema: "acct",
            table: "AnalyticsSavedReport",
            columns: CompanyIdCreatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsSavedReport_CompanyId_Kind_Status",
            schema: "acct",
            table: "AnalyticsSavedReport",
            columns: CompanyIdKindStatusColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AnalyticsSavedReport_CompanyId_UpdatedByUserId",
            schema: "acct",
            table: "AnalyticsSavedReport",
            columns: CompanyIdUpdatedByUserIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AnalyticsSavedReport_Company_ReportCode",
            schema: "acct",
            table: "AnalyticsSavedReport",
            columns: CompanyIdReportCodeColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_AnalyticsKpiTarget_ImmutableArchived]
            ON [acct].[AnalyticsKpiTarget]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51046, 'acct.AnalyticsKpiTarget records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                )
                BEGIN
                    THROW 51046, 'acct.AnalyticsKpiTarget archived records are immutable and cannot be modified.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_AnalyticsSavedReport_ImmutableLocked]
            ON [acct].[AnalyticsSavedReport]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51047, 'acct.AnalyticsSavedReport records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                )
                BEGIN
                    THROW 51047, 'acct.AnalyticsSavedReport locked records are immutable and cannot be modified.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_AnalyticsManagementPack_AppendOnly]
            ON [acct].[AnalyticsManagementPack]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51048, 'acct.AnalyticsManagementPack is append-only.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_AnalyticsManagementPack_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_AnalyticsSavedReport_ImmutableLocked];
            DROP TRIGGER IF EXISTS [acct].[TR_AnalyticsKpiTarget_ImmutableArchived];
            """);

        migrationBuilder.DropTable(
            name: "AnalyticsKpiTarget",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "AnalyticsManagementPack",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "AnalyticsSavedReport",
            schema: "acct");
    }
}
