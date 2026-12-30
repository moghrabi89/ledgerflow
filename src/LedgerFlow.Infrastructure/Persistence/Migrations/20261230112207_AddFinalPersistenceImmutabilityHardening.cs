using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFinalPersistenceImmutabilityHardening : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.DropCheckConstraint(
            name: "CK_PeriodCloseChecklistItem_Category",
            schema: "acct",
            table: "PeriodCloseChecklistItem");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PeriodCloseChecklistItem_Category",
            schema: "acct",
            table: "PeriodCloseChecklistItem",
            sql: "[Category] BETWEEN 1 AND 11");

        // 51052: acct.FxRevaluationRun
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FxRevaluationRun_ImmutablePosted]
            ON [acct].[FxRevaluationRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51052, 'acct.FxRevaluationRun records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] = 2
                        AND i.[ReversalJournalEntryId] IS NOT NULL
                        AND i.[ReversedByUserId] IS NOT NULL
                        AND i.[ReversedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[RunKey] = i.[RunKey]
                        AND d.[RevaluationDate] = i.[RevaluationDate]
                        AND d.[PostingDate] = i.[PostingDate]
                        AND d.[TransactionCurrencyCode] = i.[TransactionCurrencyCode]
                        AND d.[BaseCurrencyCode] = i.[BaseCurrencyCode]
                        AND d.[Rate] = i.[Rate]
                        AND d.[RateEffectiveDate] = i.[RateEffectiveDate]
                        AND d.[RateSource] = i.[RateSource]
                        AND ISNULL(d.[RateSourceReference], N'') = ISNULL(i.[RateSourceReference], N'')
                        AND ISNULL(d.[ExchangeRateRecordId], -1) = ISNULL(i.[ExchangeRateRecordId], -1)
                        AND d.[UnrealizedGainAccountId] = i.[UnrealizedGainAccountId]
                        AND d.[UnrealizedLossAccountId] = i.[UnrealizedLossAccountId]
                        AND d.[RequestHash] = i.[RequestHash]
                        AND ISNULL(d.[JournalEntryId], -1) = ISNULL(i.[JournalEntryId], -1)
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51052, 'acct.FxRevaluationRun posted or finalized records are immutable except for governed Posted -> Reversed transitions.', 1;
                END;
            END;
            """);

        // 51053: acct.FxRevaluationLine
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FxRevaluationLine_ImmutablePosted]
            ON [acct].[FxRevaluationLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51053, 'acct.FxRevaluationLine records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[IsActiveEffect] = 1
                        AND i.[IsActiveEffect] = 0
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[FxRevaluationRunId] = i.[FxRevaluationRunId]
                        AND d.[SourceJournalLineCurrencyFactId] = i.[SourceJournalLineCurrencyFactId]
                        AND d.[ExposureKind] = i.[ExposureKind]
                        AND d.[OpenTransactionAmount] = i.[OpenTransactionAmount]
                        AND d.[PriorBaseCarryingAmount] = i.[PriorBaseCarryingAmount]
                        AND d.[RevaluedBaseAmount] = i.[RevaluedBaseAmount]
                        AND d.[SignedGainLossAmount] = i.[SignedGainLossAmount]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51053, 'acct.FxRevaluationLine records are immutable except for clearing IsActiveEffect during governed reversal.', 1;
                END;
            END;
            """);

        // 51054: acct.SupplierSettlementAllocation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_SupplierSettlementAllocation_ImmutableActive]
            ON [acct].[SupplierSettlementAllocation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51054, 'acct.SupplierSettlementAllocation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] = 2
                        AND i.[ReleasedByUserId] IS NOT NULL
                        AND i.[ReleasedOn] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[SupplierPartyId] = i.[SupplierPartyId]
                        AND d.[SupplierDocumentId] = i.[SupplierDocumentId]
                        AND d.[SourceKind] = i.[SourceKind]
                        AND ISNULL(d.[PaymentVoucherId], -1) = ISNULL(i.[PaymentVoucherId], -1)
                        AND ISNULL(d.[CreditSupplierDocumentId], -1) = ISNULL(i.[CreditSupplierDocumentId], -1)
                        AND d.[Amount] = i.[Amount]
                        AND d.[AllocationDate] = i.[AllocationDate]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51054, 'acct.SupplierSettlementAllocation records are immutable except for governed Active -> Released transitions.', 1;
                END;
            END;
            """);

        // 51055: acct.CustomerSettlementAllocation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_CustomerSettlementAllocation_ImmutableActive]
            ON [acct].[CustomerSettlementAllocation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51055, 'acct.CustomerSettlementAllocation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        d.[Status] = 1
                        AND i.[Status] = 2
                        AND i.[ReleasedByUserId] IS NOT NULL
                        AND i.[ReleasedAtUtc] IS NOT NULL
                        AND d.[CompanyId] = i.[CompanyId]
                        AND d.[CustomerPartyId] = i.[CustomerPartyId]
                        AND d.[TargetCustomerDocumentId] = i.[TargetCustomerDocumentId]
                        AND d.[SourceKind] = i.[SourceKind]
                        AND ISNULL(d.[ReceiptVoucherId], -1) = ISNULL(i.[ReceiptVoucherId], -1)
                        AND ISNULL(d.[SourceCustomerDocumentId], -1) = ISNULL(i.[SourceCustomerDocumentId], -1)
                        AND d.[Amount] = i.[Amount]
                        AND d.[AllocationDate] = i.[AllocationDate]
                        AND d.[CreatedByUserId] = i.[CreatedByUserId]
                        AND d.[CreatedAtUtc] = i.[CreatedAtUtc]
                    )
                )
                BEGIN
                    THROW 51055, 'acct.CustomerSettlementAllocation records are immutable except for governed Active -> Released transitions.', 1;
                END;
            END;
            """);

        // 51056: acct.FixedAssetTransfer
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_FixedAssetTransfer_AppendOnly]
            ON [acct].[FixedAssetTransfer]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51056, 'acct.FixedAssetTransfer is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51057: acct.PeriodCloseRun
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PeriodCloseRun_ImmutableFinalized]
            ON [acct].[PeriodCloseRun]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE NOT (
                        (
                            d.[Status] = 1
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                        )
                        OR (
                            d.[Status] = 2
                            AND i.[Status] = 3
                            AND i.[ReopenedByUserId] IS NOT NULL
                            AND i.[ReopenedAtUtc] IS NOT NULL
                            AND d.[CompanyId] = i.[CompanyId]
                            AND d.[FiscalYearId] = i.[FiscalYearId]
                            AND d.[AccountingPeriodId] = i.[AccountingPeriodId]
                            AND d.[Mode] = i.[Mode]
                            AND d.[CommandId] = i.[CommandId]
                            AND d.[BlockingCount] = i.[BlockingCount]
                            AND d.[WarningCount] = i.[WarningCount]
                            AND d.[InitiatedByUserId] = i.[InitiatedByUserId]
                            AND d.[InitiatedAtUtc] = i.[InitiatedAtUtc]
                            AND ISNULL(d.[CompletedByUserId], -1) = ISNULL(i.[CompletedByUserId], -1)
                            AND ((d.[CompletedAtUtc] IS NULL AND i.[CompletedAtUtc] IS NULL) OR d.[CompletedAtUtc] = i.[CompletedAtUtc])
                        )
                    )
                )
                BEGIN
                    THROW 51057, 'acct.PeriodCloseRun finalized records are immutable except for governed Completed -> Reopened transitions.', 1;
                END;
            END;
            """);

        // 51058: acct.PeriodCloseChecklistItem
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_PeriodCloseChecklistItem_ImmutableFinalized]
            ON [acct].[PeriodCloseChecklistItem]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51058, 'acct.PeriodCloseChecklistItem is append-only once recorded and cannot be modified or deleted.', 1;
            END;
            """);

        // 51059: acct.SourceDocumentReference
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_SourceDocumentReference_AppendOnly]
            ON [acct].[SourceDocumentReference]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51059, 'acct.SourceDocumentReference is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51060: acct.BankStatementImport
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankStatementImport_AppendOnly]
            ON [acct].[BankStatementImport]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51060, 'acct.BankStatementImport is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51061: acct.BankStatementLine
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_BankStatementLine_ImmutableMatched]
            ON [acct].[BankStatementLine]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51061, 'acct.BankStatementLine records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[CompanyId] <> i.[CompanyId]
                       OR d.[BankStatementImportId] <> i.[BankStatementImportId]
                       OR d.[LineNumber] <> i.[LineNumber]
                       OR d.[BookingDate] <> i.[BookingDate]
                       OR d.[ValueDate] <> i.[ValueDate]
                       OR d.[Description] <> i.[Description]
                       OR ISNULL(d.[Reference], N'') <> ISNULL(i.[Reference], N'')
                       OR d.[DebitAmount] <> i.[DebitAmount]
                       OR d.[CreditAmount] <> i.[CreditAmount]
                       OR d.[SignedAmount] <> i.[SignedAmount]
                       OR (d.[RunningBalance] IS NULL AND i.[RunningBalance] IS NOT NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NULL)
                       OR (d.[RunningBalance] IS NOT NULL AND i.[RunningBalance] IS NOT NULL AND d.[RunningBalance] <> i.[RunningBalance])
                )
                BEGIN
                    THROW 51061, 'acct.BankStatementLine imported statement fields are immutable; only governed Status updates are allowed.', 1;
                END;
            END;
            """);

        // 51062: core.ApplicationRelease
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [core].[TR_ApplicationRelease_AppendOnly]
            ON [core].[ApplicationRelease]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51062, 'core.ApplicationRelease is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51063: acct.TaxRegimeActivation
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [acct].[TR_TaxRegimeActivation_ImmutableRevoked]
            ON [acct].[TaxRegimeActivation]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation records cannot be deleted.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM deleted AS d
                    INNER JOIN inserted AS i ON i.[Id] = d.[Id]
                    WHERE d.[CompanyId] <> i.[CompanyId]
                )
                BEGIN
                    THROW 51063, 'acct.TaxRegimeActivation company ownership cannot be reassigned.', 1;
                END;
            END;
            """);

        // 51064: docs.EvidenceVersion
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [docs].[TR_EvidenceVersion_AppendOnly]
            ON [docs].[EvidenceVersion]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51064, 'docs.EvidenceVersion is append-only and cannot be modified or deleted.', 1;
            END;
            """);

        // 51065: integration.AuditRecord
        migrationBuilder.Sql(
            """
            CREATE OR ALTER TRIGGER [integration].[TR_IntegrationAuditRecord_AppendOnly]
            ON [integration].[AuditRecord]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM deleted)
                    RETURN;

                THROW 51065, 'integration.AuditRecord is append-only and cannot be modified or deleted.', 1;
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);

        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [integration].[TR_IntegrationAuditRecord_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [docs].[TR_EvidenceVersion_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_TaxRegimeActivation_ImmutableRevoked];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [core].[TR_ApplicationRelease_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_BankStatementLine_ImmutableMatched];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_BankStatementImport_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_SourceDocumentReference_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_PeriodCloseChecklistItem_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_PeriodCloseRun_ImmutableFinalized];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_FixedAssetTransfer_AppendOnly];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_CustomerSettlementAllocation_ImmutableActive];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_SupplierSettlementAllocation_ImmutableActive];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_FxRevaluationLine_ImmutablePosted];");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS [acct].[TR_FxRevaluationRun_ImmutablePosted];");

        migrationBuilder.DropCheckConstraint(
            name: "CK_PeriodCloseChecklistItem_Category",
            schema: "acct",
            table: "PeriodCloseChecklistItem");

        migrationBuilder.AddCheckConstraint(
            name: "CK_PeriodCloseChecklistItem_Category",
            schema: "acct",
            table: "PeriodCloseChecklistItem",
            sql: "[Category] BETWEEN 1 AND 10");
    }
}
