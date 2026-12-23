using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddJordanEInvoicingPersistence : Migration
{
    private static readonly string[] CompanyIdEnvironmentKeyColumns = ["CompanyId", "EnvironmentKey"];
    private static readonly string[] CompanyIdCustomerDocumentIdColumns = ["CompanyId", "CustomerDocumentId"];
    private static readonly string[] CompanyIdInvoiceUuidColumns = ["CompanyId", "InvoiceUuid"];
    private static readonly string[] CompanyIdStatusUpdatedAtUtcColumns = ["CompanyId", "Status", "UpdatedAtUtc"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "JoFotaraExemptionReasonCode",
            schema: "acct",
            table: "TaxCode",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "JoFotaraExemptionReasonText",
            schema: "acct",
            table: "TaxCode",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoFotaraTaxCategory",
            schema: "acct",
            table: "TaxCode",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuyerCity",
            schema: "acct",
            table: "Party",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuyerCountryCode",
            schema: "acct",
            table: "Party",
            type: "nvarchar(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuyerGovernorate",
            schema: "acct",
            table: "Party",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "BuyerIdentifierScheme",
            schema: "acct",
            table: "Party",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuyerIdentifierValue",
            schema: "acct",
            table: "Party",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BuyerPostalCode",
            schema: "acct",
            table: "Party",
            type: "nvarchar(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ActivityNumber",
            schema: "core",
            table: "Company",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "JoFotaraTaxpayerRegime",
            schema: "core",
            table: "Company",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SellerCity",
            schema: "core",
            table: "Company",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SellerCountryCode",
            schema: "core",
            table: "Company",
            type: "nvarchar(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SellerGovernorate",
            schema: "core",
            table: "Company",
            type: "nvarchar(128)",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SellerPostalCode",
            schema: "core",
            table: "Company",
            type: "nvarchar(32)",
            maxLength: 32,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EInvoiceCompanyConfiguration",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                EnvironmentKey = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                EndpointUrl = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                CredentialKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                IsSandboxVerified = table.Column<bool>(type: "bit", nullable: false),
                IstdGuideReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                IstdGuideVerifiedOnUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ProfessionalReviewReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                ProfessionalReviewValidUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ActivationState = table.Column<int>(type: "int", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedByUserId = table.Column<long>(type: "bigint", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EInvoiceCompanyConfiguration", x => x.Id);
                table.CheckConstraint("CK_EInvoiceCompanyConfiguration_ProductionGate", "[ActivationState] <> 2 OR ([IsEnabled] = 1 AND [IsSandboxVerified] = 1 AND [IstdGuideReference] IS NOT NULL AND [ProfessionalReviewReference] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_EInvoiceCompanyConfiguration_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "EInvoiceSubmission",
            schema: "integration",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CompanyId = table.Column<long>(type: "bigint", nullable: false),
                CustomerDocumentId = table.Column<long>(type: "bigint", nullable: false),
                OutboxMessageId = table.Column<long>(type: "bigint", nullable: true),
                InvoiceUuid = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DocumentTypeCode = table.Column<int>(type: "int", nullable: false),
                SubtypeCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                Status = table.Column<int>(type: "int", nullable: false),
                PayloadSha256Hex = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                CreditNoteReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                OriginalInvoiceUuid = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                QrCode = table.Column<string>(type: "nvarchar(max)", nullable: true),
                SignedXmlSha256Hex = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                SignedXmlEvidenceId = table.Column<long>(type: "bigint", nullable: true),
                LastHttpStatusCode = table.Column<int>(type: "int", nullable: true),
                LastErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                LastSafeMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                AttemptCount = table.Column<int>(type: "int", nullable: false),
                SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                AcceptedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EInvoiceSubmission", x => x.Id);
                table.CheckConstraint("CK_EInvoiceSubmission_CreditNoteRequirements", "[DocumentTypeCode] <> 381 OR ([OriginalInvoiceUuid] IS NOT NULL AND [CreditNoteReason] IS NOT NULL)");
                table.CheckConstraint("CK_EInvoiceSubmission_VerifiedAccepted", "[Status] <> 2 OR ([QrCode] IS NOT NULL AND [SignedXmlSha256Hex] IS NOT NULL AND [AcceptedAtUtc] IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_EInvoiceSubmission_Company_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "core",
                    principalTable: "Company",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_EInvoiceSubmission_CustomerDocument_CustomerDocumentId",
                    column: x => x.CustomerDocumentId,
                    principalSchema: "acct",
                    principalTable: "CustomerDocument",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EInvoiceSubmission_OutboxMessage_OutboxMessageId",
                    column: x => x.OutboxMessageId,
                    principalSchema: "integration",
                    principalTable: "OutboxMessage",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceCompanyConfiguration_CompanyId_EnvironmentKey",
            schema: "integration",
            table: "EInvoiceCompanyConfiguration",
            columns: CompanyIdEnvironmentKeyColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceSubmission_CompanyId_CustomerDocumentId",
            schema: "integration",
            table: "EInvoiceSubmission",
            columns: CompanyIdCustomerDocumentIdColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceSubmission_CompanyId_InvoiceUuid",
            schema: "integration",
            table: "EInvoiceSubmission",
            columns: CompanyIdInvoiceUuidColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceSubmission_CompanyId_Status_UpdatedAtUtc",
            schema: "integration",
            table: "EInvoiceSubmission",
            columns: CompanyIdStatusUpdatedAtUtcColumns);

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceSubmission_CustomerDocumentId",
            schema: "integration",
            table: "EInvoiceSubmission",
            column: "CustomerDocumentId");

        migrationBuilder.CreateIndex(
            name: "IX_EInvoiceSubmission_OutboxMessageId",
            schema: "integration",
            table: "EInvoiceSubmission",
            column: "OutboxMessageId");

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [integration].[TR_EInvoiceSubmission_ImmutableAccepted]
            ON [integration].[EInvoiceSubmission]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted
                    WHERE [Status] = 2
                )
                BEGIN
                    THROW 51012, 'integration.EInvoiceSubmission accepted records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [integration].[TR_EInvoiceSubmission_ImmutableAccepted];
            """);

        migrationBuilder.DropTable(
            name: "EInvoiceCompanyConfiguration",
            schema: "integration");

        migrationBuilder.DropTable(
            name: "EInvoiceSubmission",
            schema: "integration");

        migrationBuilder.DropColumn(
            name: "JoFotaraExemptionReasonCode",
            schema: "acct",
            table: "TaxCode");

        migrationBuilder.DropColumn(
            name: "JoFotaraExemptionReasonText",
            schema: "acct",
            table: "TaxCode");

        migrationBuilder.DropColumn(
            name: "JoFotaraTaxCategory",
            schema: "acct",
            table: "TaxCode");

        migrationBuilder.DropColumn(
            name: "BuyerCity",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "BuyerCountryCode",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "BuyerGovernorate",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "BuyerIdentifierScheme",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "BuyerIdentifierValue",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "BuyerPostalCode",
            schema: "acct",
            table: "Party");

        migrationBuilder.DropColumn(
            name: "ActivityNumber",
            schema: "core",
            table: "Company");

        migrationBuilder.DropColumn(
            name: "JoFotaraTaxpayerRegime",
            schema: "core",
            table: "Company");

        migrationBuilder.DropColumn(
            name: "SellerCity",
            schema: "core",
            table: "Company");

        migrationBuilder.DropColumn(
            name: "SellerCountryCode",
            schema: "core",
            table: "Company");

        migrationBuilder.DropColumn(
            name: "SellerGovernorate",
            schema: "core",
            table: "Company");

        migrationBuilder.DropColumn(
            name: "SellerPostalCode",
            schema: "core",
            table: "Company");
    }
}
