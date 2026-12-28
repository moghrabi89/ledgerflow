using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddComprehensiveFinancialImmutabilityHardening : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FixedAssetDepreciationRun_Status",
            schema: "acct",
            table: "FixedAssetDepreciationRun");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine",
            sql: "[ExposureKind] IN (1,2,3)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FixedAssetDepreciationRun_Status",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            sql: "[Status] IN (0, 1, 2)");

        // 1. Harden 7 child/line triggers to cover AFTER INSERT, UPDATE, DELETE
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_JournalEntryLine_ImmutablePosted]
            ON [acct].[JournalEntryLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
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
                    THROW 51003, 'acct.JournalEntryLine records belonging to a posted or reversed journal entry are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_VoucherLine_ImmutablePosted]
            ON [acct].[VoucherLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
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
                    THROW 51007, 'acct.VoucherLine records belonging to a posted or reversed voucher are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_SupplierDocumentLine_ImmutablePosted]
            ON [acct].[SupplierDocumentLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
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
                    THROW 51009, 'acct.SupplierDocumentLine records belonging to a posted or reversed supplier document are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CustomerDocumentLine_ImmutablePosted]
            ON [acct].[CustomerDocumentLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = d.[CompanyId]
                       AND cd.[Id] = d.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = i.[CompanyId]
                       AND cd.[Id] = i.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                BEGIN
                    THROW 51011, 'acct.CustomerDocumentLine records belonging to a posted or reversed customer document are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliation_ImmutableFinalized]
            ON [acct].[BankReconciliation]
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
                        THROW 51013, 'acct.BankReconciliation finalized or reversed records are immutable and cannot be deleted.', 1;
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
                          OR i.[TreasuryAccountId] <> d.[TreasuryAccountId]
                          OR i.[BankStatementImportId] <> d.[BankStatementImportId]
                          OR i.[StatementDate] <> d.[StatementDate]
                          OR i.[BookBalance] <> d.[BookBalance]
                          OR i.[StatementClosingBalance] <> d.[StatementClosingBalance]
                          OR i.[OutstandingDepositsTotal] <> d.[OutstandingDepositsTotal]
                          OR i.[UnpresentedChequesTotal] <> d.[UnpresentedChequesTotal]
                          OR i.[Difference] <> d.[Difference]
                          OR (i.[FinalizedAtUtc] <> d.[FinalizedAtUtc] OR (i.[FinalizedAtUtc] IS NULL AND d.[FinalizedAtUtc] IS NOT NULL) OR (i.[FinalizedAtUtc] IS NOT NULL AND d.[FinalizedAtUtc] IS NULL))
                          OR (i.[FinalizedByUserId] <> d.[FinalizedByUserId] OR (i.[FinalizedByUserId] IS NULL AND d.[FinalizedByUserId] IS NOT NULL) OR (i.[FinalizedByUserId] IS NOT NULL AND d.[FinalizedByUserId] IS NULL))
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51013, 'acct.BankReconciliation finalized or reversed records are immutable except for governed Finalized-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliationMatch_ImmutableFinalized]
            ON [acct].[BankReconciliationMatch]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = d.[CompanyId]
                       AND br.[Id] = d.[BankReconciliationId]
                    WHERE br.[Status] IN (2, 3)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = i.[CompanyId]
                       AND br.[Id] = i.[BankReconciliationId]
                    WHERE br.[Status] IN (2, 3)
                )
                BEGIN
                    THROW 51014, 'acct.BankReconciliationMatch records belonging to a finalized or reversed bank reconciliation are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetDepreciationLine_ImmutablePosted]
            ON [acct].[FixedAssetDepreciationLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[FixedAssetDepreciationRun] AS r
                        ON r.[CompanyId] = d.[CompanyId]
                       AND r.[Id] = d.[DepreciationRunId]
                    WHERE r.[Status] IN (1, 2)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[FixedAssetDepreciationRun] AS r
                        ON r.[CompanyId] = i.[CompanyId]
                       AND r.[Id] = i.[DepreciationRunId]
                    WHERE r.[Status] IN (1, 2)
                )
                BEGIN
                    THROW 51018, 'acct.FixedAssetDepreciationLine records belonging to a posted or reversed depreciation run are immutable and cannot be inserted, modified, or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FinancialStatementPackageLine_AppendOnly]
            ON [acct].[FinancialStatementPackageLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (SELECT 1 FROM deleted)
                BEGIN
                    THROW 51026, 'acct.FinancialStatementPackageLine records are append-only and cannot be modified or deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[FinancialStatementPackage] AS p
                        ON p.[CompanyId] = i.[CompanyId]
                       AND p.[Id] = i.[FinancialStatementPackageId]
                    WHERE p.[Status] IN (2, 3)
                )
                BEGIN
                    THROW 51026, 'acct.FinancialStatementPackageLine records cannot be inserted into a published or superseded financial statement package.', 1;
                END;
            END;
            """);

        // 2. New immutability triggers (51027 - 51032)
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_ReportMappingLine_ImmutableApproved]
            ON [acct].[ReportMappingLine]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[ReportMappingVersion] AS v
                        ON v.[CompanyId] = d.[CompanyId]
                       AND v.[Id] = d.[ReportMappingVersionId]
                    WHERE v.[Status] IN (2, 3, 4)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[ReportMappingVersion] AS v
                        ON v.[CompanyId] = i.[CompanyId]
                       AND v.[Id] = i.[ReportMappingVersionId]
                    WHERE v.[Status] IN (2, 3, 4)
                )
                BEGIN
                    THROW 51027, 'acct.ReportMappingLine records belonging to an active, superseded, or retired report mapping version are immutable.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_ReportAccountMapping_ImmutableApproved]
            ON [acct].[ReportAccountMapping]
            AFTER INSERT, UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted) AND NOT EXISTS (SELECT 1 FROM inserted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[ReportMappingVersion] AS v
                        ON v.[CompanyId] = d.[CompanyId]
                       AND v.[Id] = d.[ReportMappingVersionId]
                    WHERE v.[Status] IN (2, 3, 4)
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[ReportMappingVersion] AS v
                        ON v.[CompanyId] = i.[CompanyId]
                       AND v.[Id] = i.[ReportMappingVersionId]
                    WHERE v.[Status] IN (2, 3, 4)
                )
                BEGIN
                    THROW 51028, 'acct.ReportAccountMapping records belonging to an active, superseded, or retired report mapping version are immutable.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetImpairment_ImmutablePosted]
            ON [acct].[FixedAssetImpairment]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] IN (1, 2))
                    BEGIN
                        THROW 51029, 'acct.FixedAssetImpairment posted or reversed records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] IN (1, 2)
                      AND (
                          d.[Status] <> 1
                          OR i.[Status] <> 2
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[ImpairmentNumber] <> d.[ImpairmentNumber]
                          OR i.[FixedAssetId] <> d.[FixedAssetId]
                          OR i.[ImpairmentDate] <> d.[ImpairmentDate]
                          OR i.[ImpairmentAmountBase] <> d.[ImpairmentAmountBase]
                          OR i.[AccumulatedDepreciationBeforeBase] <> d.[AccumulatedDepreciationBeforeBase]
                          OR i.[AccumulatedDepreciationAfterBase] <> d.[AccumulatedDepreciationAfterBase]
                          OR i.[NetBookValueBeforeBase] <> d.[NetBookValueBeforeBase]
                          OR i.[NetBookValueAfterBase] <> d.[NetBookValueAfterBase]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR (i.[Reason] <> d.[Reason] OR (i.[Reason] IS NULL AND d.[Reason] IS NOT NULL) OR (i.[Reason] IS NOT NULL AND d.[Reason] IS NULL))
                          OR i.[CreatedByUserId] <> d.[CreatedByUserId]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                          OR (i.[PostedAtUtc] <> d.[PostedAtUtc] OR (i.[PostedAtUtc] IS NULL AND d.[PostedAtUtc] IS NOT NULL) OR (i.[PostedAtUtc] IS NOT NULL AND d.[PostedAtUtc] IS NULL))
                      )
                )
                BEGIN
                    THROW 51029, 'acct.FixedAssetImpairment posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_TreasuryTransfer_ImmutablePosted]
            ON [acct].[TreasuryTransfer]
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
                        THROW 51030, 'acct.TreasuryTransfer posted or reversed records are immutable and cannot be deleted.', 1;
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
                          OR i.[TransferNumber] <> d.[TransferNumber]
                          OR i.[SourceTreasuryAccountId] <> d.[SourceTreasuryAccountId]
                          OR i.[DestinationTreasuryAccountId] <> d.[DestinationTreasuryAccountId]
                          OR i.[TransferDate] <> d.[TransferDate]
                          OR i.[SourceAmount] <> d.[SourceAmount]
                          OR i.[SourceCurrencyCode] <> d.[SourceCurrencyCode]
                          OR i.[ExchangeRate] <> d.[ExchangeRate]
                          OR i.[BaseAmount] <> d.[BaseAmount]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR i.[Description] <> d.[Description]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51030, 'acct.TreasuryTransfer posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_TreasuryAdjustment_ImmutablePosted]
            ON [acct].[TreasuryAdjustment]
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
                        THROW 51031, 'acct.TreasuryAdjustment posted or reversed records are immutable and cannot be deleted.', 1;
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
                          OR i.[AdjustmentNumber] <> d.[AdjustmentNumber]
                          OR i.[TreasuryAccountId] <> d.[TreasuryAccountId]
                          OR i.[OffsetAccountId] <> d.[OffsetAccountId]
                          OR i.[Kind] <> d.[Kind]
                          OR i.[AdjustmentDate] <> d.[AdjustmentDate]
                          OR i.[Amount] <> d.[Amount]
                          OR i.[CurrencyCode] <> d.[CurrencyCode]
                          OR i.[ExchangeRate] <> d.[ExchangeRate]
                          OR i.[BaseAmount] <> d.[BaseAmount]
                          OR (i.[JournalEntryId] <> d.[JournalEntryId] OR (i.[JournalEntryId] IS NULL AND d.[JournalEntryId] IS NOT NULL) OR (i.[JournalEntryId] IS NOT NULL AND d.[JournalEntryId] IS NULL))
                          OR i.[Description] <> d.[Description]
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51031, 'acct.TreasuryAdjustment posted or reversed records are immutable except for governed Posted-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PeriodCloseAuditEvidence_AppendOnly]
            ON [acct].[PeriodCloseAuditEvidence]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51032, 'acct.PeriodCloseAuditEvidence records are append-only and cannot be modified or deleted.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS [acct].[TR_PeriodCloseAuditEvidence_AppendOnly];
            DROP TRIGGER IF EXISTS [acct].[TR_TreasuryAdjustment_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_TreasuryTransfer_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetImpairment_ImmutablePosted];
            DROP TRIGGER IF EXISTS [acct].[TR_ReportAccountMapping_ImmutableApproved];
            DROP TRIGGER IF EXISTS [acct].[TR_ReportMappingLine_ImmutableApproved];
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

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetDepreciationLine_ImmutablePosted]
            ON [acct].[FixedAssetDepreciationLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[FixedAssetDepreciationRun] AS r
                        ON r.[CompanyId] = d.[CompanyId]
                       AND r.[Id] = d.[DepreciationRunId]
                    WHERE r.[Status] IN (1, 2)
                )
                BEGIN
                    THROW 51018, 'acct.FixedAssetDepreciationLine posted records are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliationMatch_ImmutableFinalized]
            ON [acct].[BankReconciliationMatch]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = d.[CompanyId]
                       AND br.[Id] = d.[BankReconciliationId]
                    WHERE br.[Status] = 2
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[BankReconciliation] AS br
                        ON br.[CompanyId] = i.[CompanyId]
                       AND br.[Id] = i.[BankReconciliationId]
                    WHERE br.[Status] = 2
                )
                BEGIN
                    THROW 51014, 'acct.BankReconciliationMatch records belonging to a finalized bank reconciliation are immutable and cannot be modified or deleted.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankReconciliation_ImmutableFinalized]
            ON [acct].[BankReconciliation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted WHERE [Status] = 2)
                    BEGIN
                        THROW 51013, 'acct.BankReconciliation finalized records are immutable and cannot be deleted.', 1;
                    END;
                    RETURN;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[Status] = 2
                      AND (
                          i.[Status] <> 3
                          OR i.[CompanyId] <> d.[CompanyId]
                          OR i.[TreasuryAccountId] <> d.[TreasuryAccountId]
                          OR i.[BankStatementImportId] <> d.[BankStatementImportId]
                          OR i.[StatementDate] <> d.[StatementDate]
                          OR i.[BookBalance] <> d.[BookBalance]
                          OR i.[StatementClosingBalance] <> d.[StatementClosingBalance]
                          OR i.[OutstandingDepositsTotal] <> d.[OutstandingDepositsTotal]
                          OR i.[UnpresentedChequesTotal] <> d.[UnpresentedChequesTotal]
                          OR i.[Difference] <> d.[Difference]
                          OR (i.[FinalizedAtUtc] <> d.[FinalizedAtUtc] OR (i.[FinalizedAtUtc] IS NULL AND d.[FinalizedAtUtc] IS NOT NULL) OR (i.[FinalizedAtUtc] IS NOT NULL AND d.[FinalizedAtUtc] IS NULL))
                          OR (i.[FinalizedByUserId] <> d.[FinalizedByUserId] OR (i.[FinalizedByUserId] IS NULL AND d.[FinalizedByUserId] IS NOT NULL) OR (i.[FinalizedByUserId] IS NOT NULL AND d.[FinalizedByUserId] IS NULL))
                          OR i.[CreatedAtUtc] <> d.[CreatedAtUtc]
                      )
                )
                BEGIN
                    THROW 51013, 'acct.BankReconciliation finalized records are immutable except for governed Finalized-to-Reversed status transition.', 1;
                END;
            END;
            """);

        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CustomerDocumentLine_ImmutablePosted]
            ON [acct].[CustomerDocumentLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = d.[CompanyId]
                       AND cd.[Id] = d.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                OR EXISTS (
                    SELECT 1
                    FROM inserted AS i
                    INNER JOIN [acct].[CustomerDocument] AS cd
                        ON cd.[CompanyId] = i.[CompanyId]
                       AND cd.[Id] = i.[CustomerDocumentId]
                    WHERE cd.[Status] <> 1
                )
                BEGIN
                    THROW 51011, 'acct.CustomerDocumentLine records belonging to a posted or reversed customer document are immutable and cannot be modified or deleted.', 1;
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

        migrationBuilder.DropCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FixedAssetDepreciationRun_Status",
            schema: "acct",
            table: "FixedAssetDepreciationRun");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FxRevaluationLine_ExposureKind",
            schema: "acct",
            table: "FxRevaluationLine",
            sql: "[ExposureKind] IN (1,2)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FixedAssetDepreciationRun_Status",
            schema: "acct",
            table: "FixedAssetDepreciationRun",
            sql: "[Status] IN (1, 2)");
    }
}
