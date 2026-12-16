using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFinancialImmutabilityGuards : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.AddCheckConstraint(
            name: "CK_JournalEntry_PostedBalance",
            schema: "acct",
            table: "JournalEntry",
            sql: "[Status] = 0 OR ([TotalDebit] = [TotalCredit] AND [TotalDebit] > 0 AND [JournalNo] IS NOT NULL AND [PostedAtUtc] IS NOT NULL)");

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_JournalEntry_ImmutablePosted]
            ON [acct].[JournalEntry]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (SELECT 1 FROM deleted WHERE [Status] <> 0)
                BEGIN
                    THROW 51002, 'acct.JournalEntry posted or reversed records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_JournalEntryLine_ImmutablePosted]
            ON [acct].[JournalEntryLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[JournalEntry] AS je
                        ON je.[CompanyId] = d.[CompanyId]
                       AND je.[Id] = d.[JournalEntryId]
                    WHERE je.[Status] <> 0
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[JournalEntry] AS je
                        ON je.[CompanyId] = i.[CompanyId]
                       AND je.[Id] = i.[JournalEntryId]
                    WHERE je.[Status] <> 0
                )
                BEGIN
                    THROW 51003, 'acct.JournalEntryLine records belonging to a posted or reversed journal entry are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_JournalLineCurrencyFact_AppendOnly]
            ON [acct].[JournalLineCurrencyFact]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51004, 'acct.JournalLineCurrencyFact is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_JournalLineTaxFact_AppendOnly]
            ON [acct].[JournalLineTaxFact]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51005, 'acct.JournalLineTaxFact is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_Voucher_ImmutablePosted]
            ON [acct].[Voucher]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] <> 0)
                    BEGIN
                        THROW 51006, 'acct.Voucher posted or reversed records cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] <> 0
                      AND (
                          d.[Status] <> 1
                          OR i.[Status] <> 2
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[VoucherType] <> d.[VoucherType]
                          OR (i.[VoucherNo] <> d.[VoucherNo] OR (i.[VoucherNo] IS NULL AND d.[VoucherNo] IS NOT NULL) OR (i.[VoucherNo] IS NOT NULL AND d.[VoucherNo] IS NULL))
                          OR i.[VoucherDate] <> d.[VoucherDate]
                          OR i.[PostingDate] <> d.[PostingDate]
                          OR i.[CashBankAccountId] <> d.[CashBankAccountId]
                          OR (i.[PrimaryPartyId] <> d.[PrimaryPartyId] OR (i.[PrimaryPartyId] IS NULL AND d.[PrimaryPartyId] IS NOT NULL) OR (i.[PrimaryPartyId] IS NOT NULL AND d.[PrimaryPartyId] IS NULL))
                          OR (i.[CounterpartyName] <> d.[CounterpartyName] OR (i.[CounterpartyName] IS NULL AND d.[CounterpartyName] IS NOT NULL) OR (i.[CounterpartyName] IS NOT NULL AND d.[CounterpartyName] IS NULL))
                          OR (i.[ReferenceNo] <> d.[ReferenceNo] OR (i.[ReferenceNo] IS NULL AND d.[ReferenceNo] IS NOT NULL) OR (i.[ReferenceNo] IS NOT NULL AND d.[ReferenceNo] IS NULL))
                          OR i.[PaymentMethod] <> d.[PaymentMethod]
                          OR i.[Description] <> d.[Description]
                          OR i.[Amount] <> d.[Amount]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[PostedByUserId] <> d.[PostedByUserId] OR (i.[PostedByUserId] IS NULL AND d.[PostedByUserId] IS NOT NULL) OR (i.[PostedByUserId] IS NOT NULL AND d.[PostedByUserId] IS NULL))
                          OR (i.[PostedAtUtc] <> d.[PostedAtUtc] OR (i.[PostedAtUtc] IS NULL AND d.[PostedAtUtc] IS NOT NULL) OR (i.[PostedAtUtc] IS NOT NULL AND d.[PostedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51006, 'acct.Voucher posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_VoucherLine_ImmutablePosted]
            ON [acct].[VoucherLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[Voucher] AS v
                        ON v.[CompanyId] = d.[CompanyId]
                       AND v.[Id] = d.[VoucherId]
                    WHERE v.[Status] <> 0
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[Voucher] AS v
                        ON v.[CompanyId] = i.[CompanyId]
                       AND v.[Id] = i.[VoucherId]
                    WHERE v.[Status] <> 0
                )
                BEGIN
                    THROW 51007, 'acct.VoucherLine records belonging to a posted or reversed voucher are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_SupplierDocument_ImmutablePosted]
            ON [acct].[SupplierDocument]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] <> 1)
                    BEGIN
                        THROW 51008, 'acct.SupplierDocument posted or reversed records cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] <> 1
                      AND (
                          d.[Status] <> 2
                          OR i.[Status] <> 3
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[SupplierPartyId] <> d.[SupplierPartyId]
                          OR i.[Kind] <> d.[Kind]
                          OR i.[Settlement] <> d.[Settlement]
                          OR i.[SupplierInvoiceNumber] <> d.[SupplierInvoiceNumber]
                          OR i.[NormalizedNumber] <> d.[NormalizedNumber]
                          OR i.[Fingerprint] <> d.[Fingerprint]
                          OR i.[InvoiceDate] <> d.[InvoiceDate]
                          OR i.[DueDate] <> d.[DueDate]
                          OR (i.[OriginalSupplierDocumentId] <> d.[OriginalSupplierDocumentId] OR (i.[OriginalSupplierDocumentId] IS NULL AND d.[OriginalSupplierDocumentId] IS NOT NULL) OR (i.[OriginalSupplierDocumentId] IS NOT NULL AND d.[OriginalSupplierDocumentId] IS NULL))
                          OR (i.[PurchaseOrderId] <> d.[PurchaseOrderId] OR (i.[PurchaseOrderId] IS NULL AND d.[PurchaseOrderId] IS NOT NULL) OR (i.[PurchaseOrderId] IS NOT NULL AND d.[PurchaseOrderId] IS NULL))
                          OR i.[SettlementAccountId] <> d.[SettlementAccountId]
                          OR i.[CurrencyCode] <> d.[CurrencyCode]
                          OR i.[PricingBasis] <> d.[PricingBasis]
                          OR i.[GrossAmount] <> d.[GrossAmount]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51008, 'acct.SupplierDocument posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_SupplierDocumentLine_ImmutablePosted]
            ON [acct].[SupplierDocumentLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[SupplierDocument] AS sd
                        ON sd.[CompanyId] = d.[CompanyId]
                       AND sd.[Id] = d.[SupplierDocumentId]
                    WHERE sd.[Status] <> 1
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[SupplierDocument] AS sd
                        ON sd.[CompanyId] = i.[CompanyId]
                       AND sd.[Id] = i.[SupplierDocumentId]
                    WHERE sd.[Status] <> 1
                )
                BEGIN
                    THROW 51009, 'acct.SupplierDocumentLine records belonging to a posted or reversed supplier document are immutable and cannot be modified or deleted.', 1;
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
            DROP TRIGGER IF EXISTS [acct].[TR_SupplierDocumentLine_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_SupplierDocument_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_VoucherLine_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_Voucher_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_JournalLineTaxFact_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_JournalLineCurrencyFact_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_JournalEntryLine_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_JournalEntry_ImmutablePosted];
            """);

        migrationBuilder.DropCheckConstraint(
            name: "CK_JournalEntry_PostedBalance",
            schema: "acct",
            table: "JournalEntry");
    }
}
