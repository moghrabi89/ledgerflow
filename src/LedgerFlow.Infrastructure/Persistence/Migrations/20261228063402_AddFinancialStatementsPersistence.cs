using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFinancialStatementsPersistence : Migration
{
    private static readonly string[] CompanyIdIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdComparativeFiscalYearIdColumns = ["CompanyId", "ComparativeFiscalYearId"];
    private static readonly string[] CompanyIdFiscalYearIdColumns = ["CompanyId", "FiscalYearId"];
    private static readonly string[] CompanyIdReportMappingVersionIdColumns = ["CompanyId", "ReportMappingVersionId"];
    private static readonly string[] CompanyIdPackageCodeVersionNumberColumns = ["CompanyId", "PackageCode", "VersionNumber"];
    private static readonly string[] CompanyIdPackageIdStatementKindLineCodeColumns = ["CompanyId", "FinancialStatementPackageId", "StatementKind", "LineCode"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FinancialStatementPackage",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                PackageCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                VersionNumber = table.Column<int>(type: "int", nullable: false),
                FiscalYearId = table.Column<long>(type: "bigint", nullable: false),
                ComparativeFiscalYearId = table.Column<long>(type: "bigint", nullable: true),
                FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                ToDate = table.Column<DateOnly>(type: "date", nullable: false),
                ComparativeFromDate = table.Column<DateOnly>(type: "date", nullable: true),
                ComparativeToDate = table.Column<DateOnly>(type: "date", nullable: true),
                ReportMappingVersionId = table.Column<long>(type: "bigint", nullable: false),
                MappingCompletenessSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                EntityProfile = table.Column<byte>(type: "tinyint", nullable: false),
                DimensionKind = table.Column<byte>(type: "tinyint", nullable: false),
                DimensionId = table.Column<long>(type: "bigint", nullable: true),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                IsYearClosed = table.Column<bool>(type: "bit", nullable: false),
                TotalAssets = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                TotalLiabilities = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                TotalEquity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                NetIncome = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ClosingCash = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ContentSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                LegalClaimDisclaimer = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                WorkflowApprovalRequestId = table.Column<long>(type: "bigint", nullable: true),
                CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PublishedByUserId = table.Column<long>(type: "bigint", nullable: false),
                PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SupersededAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FinancialStatementPackage", x => x.Id);
                table.UniqueConstraint("AK_FinancialStatementPackage_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_FinancialStatementPackage_ComparativeDateRange", "([ComparativeToDate] IS NULL OR [ComparativeFromDate] IS NULL OR [ComparativeToDate] >= [ComparativeFromDate])");
                table.CheckConstraint("CK_FinancialStatementPackage_DateRange", "[ToDate] >= [FromDate]");
                table.CheckConstraint("CK_FinancialStatementPackage_DimensionKind", "[DimensionKind] BETWEEN 0 AND 5");
                table.CheckConstraint("CK_FinancialStatementPackage_EntityProfile", "[EntityProfile] BETWEEN 1 AND 4");
                table.CheckConstraint("CK_FinancialStatementPackage_Status", "[Status] IN (1, 2, 3)");
                table.CheckConstraint("CK_FinancialStatementPackage_VersionNumber", "[VersionNumber] >= 1");
                table.ForeignKey(
                    name: "FK_FinancialStatementPackage_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialStatementPackage_FiscalYear_CompanyId_ComparativeFiscalYearId",
                    columns: x => new { x.CompanyId, x.ComparativeFiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialStatementPackage_FiscalYear_CompanyId_FiscalYearId",
                    columns: x => new { x.CompanyId, x.FiscalYearId },
                    principalSchema: "acct",
                    principalTable: "FiscalYear",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialStatementPackage_ReportMappingVersion_CompanyId_ReportMappingVersionId",
                    columns: x => new { x.CompanyId, x.ReportMappingVersionId },
                    principalSchema: "acct",
                    principalTable: "ReportMappingVersion",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FinancialStatementPackageLine",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                FinancialStatementPackageId = table.Column<long>(type: "bigint", nullable: false),
                StatementKind = table.Column<byte>(type: "tinyint", nullable: false),
                SectionCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                LineCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                DisplayOrder = table.Column<int>(type: "int", nullable: false),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                LinkedPolicyCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                CurrentAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                ComparativeAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                VarianceAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                VariancePercent = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                IsComputedTotal = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FinancialStatementPackageLine", x => x.Id);
                table.CheckConstraint("CK_FinancialStatementPackageLine_DisplayOrder", "[DisplayOrder] >= 1");
                table.CheckConstraint("CK_FinancialStatementPackageLine_StatementKind", "[StatementKind] BETWEEN 1 AND 4");
                table.ForeignKey(
                    name: "FK_FinancialStatementPackageLine_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FinancialStatementPackageLine_FinancialStatementPackage_CompanyId_FinancialStatementPackageId",
                    columns: x => new { x.CompanyId, x.FinancialStatementPackageId },
                    principalSchema: "acct",
                    principalTable: "FinancialStatementPackage",
                    principalColumns: CompanyIdIdColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FinancialStatementPackage_CompanyId_ComparativeFiscalYearId",
            schema: "acct",
            table: "FinancialStatementPackage",
            columns: CompanyIdComparativeFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialStatementPackage_CompanyId_FiscalYearId",
            schema: "acct",
            table: "FinancialStatementPackage",
            columns: CompanyIdFiscalYearIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialStatementPackage_CompanyId_ReportMappingVersionId",
            schema: "acct",
            table: "FinancialStatementPackage",
            columns: CompanyIdReportMappingVersionIdColumns);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialStatementPackage_Company_Code_Version",
            schema: "acct",
            table: "FinancialStatementPackage",
            columns: CompanyIdPackageCodeVersionNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialStatementPackageLine_Company_Package_Stmt_Line",
            schema: "acct",
            table: "FinancialStatementPackageLine",
            columns: CompanyIdPackageIdStatementKindLineCodeColumns,
            unique: true);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FinancialStatementPackage_ImmutablePublished]
            ON [acct].[FinancialStatementPackage]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (2, 3))
                    BEGIN
                        THROW 51025, 'acct.FinancialStatementPackage published or superseded records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (2, 3)
                      AND (
                          d.[Status] <> 2
                          OR i.[Status] <> 3
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[PackageCode] <> d.[PackageCode]
                          OR i.[VersionNumber] <> d.[VersionNumber]
                          OR i.[FiscalYearId] <> d.[FiscalYearId]
                          OR (i.[ComparativeFiscalYearId] <> d.[ComparativeFiscalYearId] OR (i.[ComparativeFiscalYearId] IS NULL AND d.[ComparativeFiscalYearId] IS NOT NULL) OR (i.[ComparativeFiscalYearId] IS NOT NULL AND d.[ComparativeFiscalYearId] IS NULL))
                          OR i.[FromDate] <> d.[FromDate]
                          OR i.[ToDate] <> d.[ToDate]
                          OR (i.[ComparativeFromDate] <> d.[ComparativeFromDate] OR (i.[ComparativeFromDate] IS NULL AND d.[ComparativeFromDate] IS NOT NULL) OR (i.[ComparativeFromDate] IS NOT NULL AND d.[ComparativeFromDate] IS NULL))
                          OR (i.[ComparativeToDate] <> d.[ComparativeToDate] OR (i.[ComparativeToDate] IS NULL AND d.[ComparativeToDate] IS NOT NULL) OR (i.[ComparativeToDate] IS NOT NULL AND d.[ComparativeToDate] IS NULL))
                          OR i.[ReportMappingVersionId] <> d.[ReportMappingVersionId]
                          OR i.[MappingCompletenessSha256] <> d.[MappingCompletenessSha256]
                          OR i.[EntityProfile] <> d.[EntityProfile]
                          OR i.[DimensionKind] <> d.[DimensionKind]
                          OR (i.[DimensionId] <> d.[DimensionId] OR (i.[DimensionId] IS NULL AND d.[DimensionId] IS NOT NULL) OR (i.[DimensionId] IS NOT NULL AND d.[DimensionId] IS NULL))
                          OR i.[IsYearClosed] <> d.[IsYearClosed]
                          OR i.[TotalAssets] <> d.[TotalAssets]
                          OR i.[TotalLiabilities] <> d.[TotalLiabilities]
                          OR i.[TotalEquity] <> d.[TotalEquity]
                          OR i.[NetIncome] <> d.[NetIncome]
                          OR i.[ClosingCash] <> d.[ClosingCash]
                          OR i.[ContentSha256] <> d.[ContentSha256]
                          OR i.[PayloadJson] <> d.[PayloadJson]
                          OR i.[LegalClaimDisclaimer] <> d.[LegalClaimDisclaimer]
                          OR (i.[WorkflowApprovalRequestId] <> d.[WorkflowApprovalRequestId] OR (i.[WorkflowApprovalRequestId] IS NULL AND d.[WorkflowApprovalRequestId] IS NOT NULL) OR (i.[WorkflowApprovalRequestId] IS NOT NULL AND d.[WorkflowApprovalRequestId] IS NULL))
                          OR i.[CommandId] <> d.[CommandId]
                          OR i.[PublishedByUserId] <> d.[PublishedByUserId]
                          OR i.[PublishedAtUtc] <> d.[PublishedAtUtc]
                      )
                )
                BEGIN
                    THROW 51025, 'acct.FinancialStatementPackage published or superseded records are immutable except for governed Published-to-Superseded status transitions.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FinancialStatementPackageLine_AppendOnly]
            ON [acct].[FinancialStatementPackageLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51026, 'acct.FinancialStatementPackageLine records are append-only and cannot be modified or deleted.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_FinancialStatementPackageLine_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_FinancialStatementPackage_ImmutablePublished];
            """);

        migrationBuilder.DropTable(
            name: "FinancialStatementPackageLine",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "FinancialStatementPackage",
            schema: "acct");
    }
}
