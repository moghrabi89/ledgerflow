using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddOrganizationalDimensions : Migration
{
    private static readonly string[] CompanyIdAndIdColumns = ["CompanyId", "Id"];
    private static readonly string[] CompanyIdAndBranchIdColumns = ["CompanyId", "BranchId"];
    private static readonly string[] CompanyIdAndCostCenterIdColumns = ["CompanyId", "CostCenterId"];
    private static readonly string[] CompanyIdAndDepartmentIdColumns = ["CompanyId", "DepartmentId"];
    private static readonly string[] CompanyIdAndProfitCenterIdColumns = ["CompanyId", "ProfitCenterId"];
    private static readonly string[] CompanyIdAndProjectIdColumns = ["CompanyId", "ProjectId"];
    private static readonly string[] CompanyIdAndCodeColumns = ["CompanyId", "Code"];
    private static readonly string[] AccountPolicyKeyColumns = ["CompanyId", "AccountId", "DimensionType", "EffectiveFrom"];
    private static readonly string[] DocumentPolicyKeyColumns = ["CompanyId", "DocumentType", "DimensionType", "EffectiveFrom"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "BranchId",
            schema: "acct",
            table: "JournalEntryLine",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "CostCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "DepartmentId",
            schema: "acct",
            table: "JournalEntryLine",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "ProjectId",
            schema: "acct",
            table: "JournalEntryLine",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Branch",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Branch", x => x.Id);
                table.UniqueConstraint("AK_Branch_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_Branch_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_Branch_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "CostCenter",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CostCenter", x => x.Id);
                table.UniqueConstraint("AK_CostCenter_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_CostCenter_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_CostCenter_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "Department",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Department", x => x.Id);
                table.UniqueConstraint("AK_Department_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_Department_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_Department_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "DimensionPolicy",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                TargetType = table.Column<byte>(type: "tinyint", nullable: false),
                AccountId = table.Column<long>(type: "bigint", nullable: true),
                DocumentType = table.Column<byte>(type: "tinyint", nullable: true),
                DimensionType = table.Column<byte>(type: "tinyint", nullable: false),
                Requirement = table.Column<byte>(type: "tinyint", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DimensionPolicy", x => x.Id);
                table.UniqueConstraint("AK_DimensionPolicy_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_DimensionPolicy_DimensionType", "[DimensionType] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_DimensionPolicy_DocumentType", "[DocumentType] IS NULL OR [DocumentType] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_DimensionPolicy_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.CheckConstraint("CK_DimensionPolicy_Requirement", "[Requirement] IN (1,2)");
                table.CheckConstraint("CK_DimensionPolicy_Target", "([TargetType] = 1 AND [AccountId] IS NOT NULL AND [DocumentType] IS NULL) OR ([TargetType] = 2 AND [AccountId] IS NULL AND [DocumentType] IS NOT NULL)");
                table.CheckConstraint("CK_DimensionPolicy_TargetType", "[TargetType] IN (1,2)");
                table.ForeignKey(
                    name: "FK_DimensionPolicy_Account_CompanyId_AccountId",
                    columns: x => new { x.CompanyId, x.AccountId },
                    principalSchema: "acct",
                    principalTable: "Account",
                    principalColumns: CompanyIdAndIdColumns);
                table.ForeignKey(
                    name: "FK_DimensionPolicy_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "ProfitCenter",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProfitCenter", x => x.Id);
                table.UniqueConstraint("AK_ProfitCenter_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_ProfitCenter_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_ProfitCenter_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "Project",
            schema: "acct",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, collation: "Latin1_General_100_BIN2"),
                NameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                CreatedByUserId = table.Column<long>(type: "bigint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Project", x => x.Id);
                table.UniqueConstraint("AK_Project_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_Project_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                table.ForeignKey(
                    name: "FK_Project_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateIndex(
            name: "IX_JournalEntryLine_CompanyId_BranchId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndBranchIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_JournalEntryLine_CompanyId_CostCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndCostCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_JournalEntryLine_CompanyId_DepartmentId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndDepartmentIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_JournalEntryLine_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndProfitCenterIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_JournalEntryLine_CompanyId_ProjectId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndProjectIdColumns);

        migrationBuilder.CreateIndex(
            name: "IX_Branch_CompanyId_Code",
            schema: "acct",
            table: "Branch",
            columns: CompanyIdAndCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CostCenter_CompanyId_Code",
            schema: "acct",
            table: "CostCenter",
            columns: CompanyIdAndCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Department_CompanyId_Code",
            schema: "acct",
            table: "Department",
            columns: CompanyIdAndCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DimensionPolicy_CompanyId_AccountId_DimensionType_EffectiveFrom",
            schema: "acct",
            table: "DimensionPolicy",
            columns: AccountPolicyKeyColumns,
            unique: true,
            filter: "[TargetType] = 1 AND [AccountId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DimensionPolicy_CompanyId_DocumentType_DimensionType_EffectiveFrom",
            schema: "acct",
            table: "DimensionPolicy",
            columns: DocumentPolicyKeyColumns,
            unique: true,
            filter: "[TargetType] = 2 AND [DocumentType] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProfitCenter_CompanyId_Code",
            schema: "acct",
            table: "ProfitCenter",
            columns: CompanyIdAndCodeColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Project_CompanyId_Code",
            schema: "acct",
            table: "Project",
            columns: CompanyIdAndCodeColumns,
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_JournalEntryLine_Branch_CompanyId_BranchId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndBranchIdColumns,
            principalSchema: "acct",
            principalTable: "Branch",
            principalColumns: CompanyIdAndIdColumns);

        migrationBuilder.AddForeignKey(
            name: "FK_JournalEntryLine_CostCenter_CompanyId_CostCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndCostCenterIdColumns,
            principalSchema: "acct",
            principalTable: "CostCenter",
            principalColumns: CompanyIdAndIdColumns);

        migrationBuilder.AddForeignKey(
            name: "FK_JournalEntryLine_Department_CompanyId_DepartmentId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndDepartmentIdColumns,
            principalSchema: "acct",
            principalTable: "Department",
            principalColumns: CompanyIdAndIdColumns);

        migrationBuilder.AddForeignKey(
            name: "FK_JournalEntryLine_ProfitCenter_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndProfitCenterIdColumns,
            principalSchema: "acct",
            principalTable: "ProfitCenter",
            principalColumns: CompanyIdAndIdColumns);

        migrationBuilder.AddForeignKey(
            name: "FK_JournalEntryLine_Project_CompanyId_ProjectId",
            schema: "acct",
            table: "JournalEntryLine",
            columns: CompanyIdAndProjectIdColumns,
            principalSchema: "acct",
            principalTable: "Project",
            principalColumns: CompanyIdAndIdColumns);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_JournalEntryLine_Branch_CompanyId_BranchId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropForeignKey(
            name: "FK_JournalEntryLine_CostCenter_CompanyId_CostCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropForeignKey(
            name: "FK_JournalEntryLine_Department_CompanyId_DepartmentId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropForeignKey(
            name: "FK_JournalEntryLine_ProfitCenter_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropForeignKey(
            name: "FK_JournalEntryLine_Project_CompanyId_ProjectId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropTable(
            name: "Branch",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "CostCenter",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "Department",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "DimensionPolicy",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "ProfitCenter",
            schema: "acct");

        migrationBuilder.DropTable(
            name: "Project",
            schema: "acct");

        migrationBuilder.DropIndex(
            name: "IX_JournalEntryLine_CompanyId_BranchId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropIndex(
            name: "IX_JournalEntryLine_CompanyId_CostCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropIndex(
            name: "IX_JournalEntryLine_CompanyId_DepartmentId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropIndex(
            name: "IX_JournalEntryLine_CompanyId_ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropIndex(
            name: "IX_JournalEntryLine_CompanyId_ProjectId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropColumn(
            name: "BranchId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropColumn(
            name: "CostCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropColumn(
            name: "DepartmentId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropColumn(
            name: "ProfitCenterId",
            schema: "acct",
            table: "JournalEntryLine");

        migrationBuilder.DropColumn(
            name: "ProjectId",
            schema: "acct",
            table: "JournalEntryLine");
    }
}
