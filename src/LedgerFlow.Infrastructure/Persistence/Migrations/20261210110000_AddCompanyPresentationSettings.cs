using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddCompanyPresentationSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ReportHeaderAr",
            schema: "core",
            table: "CompanySettings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReportHeaderEn",
            schema: "core",
            table: "CompanySettings",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReportLogoAssetName",
            schema: "core",
            table: "CompanySettings",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ReportHeaderAr",
            schema: "core",
            table: "CompanySettings");

        migrationBuilder.DropColumn(
            name: "ReportHeaderEn",
            schema: "core",
            table: "CompanySettings");

        migrationBuilder.DropColumn(
            name: "ReportLogoAssetName",
            schema: "core",
            table: "CompanySettings");
    }
}
