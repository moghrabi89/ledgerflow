namespace LedgerFlow.Infrastructure.Persistence;

public static class DatabaseIntegrityDiagnostics
{
    public const string SuiteSql = """
        SET NOCOUNT ON;

        SELECT N'UnbalancedPostedJournal' AS Diagnostic, COUNT_BIG(*) AS IssueCount
        FROM [acct].[JournalEntry]
        WHERE [Status] = 1 AND [TotalDebit] <> [TotalCredit]

        UNION ALL

        SELECT N'PostedJournalWithFewerThanTwoLines', COUNT_BIG(*)
        FROM [acct].[JournalEntry] AS j
        WHERE j.[Status] = 1
          AND (SELECT COUNT_BIG(*) FROM [acct].[JournalEntryLine] AS l WHERE l.[JournalEntryId] = j.[Id]) < 2

        UNION ALL

        SELECT N'PostedVoucherWithoutJournal', COUNT_BIG(*)
        FROM [acct].[Voucher]
        WHERE [Status] = 1 AND [JournalEntryId] IS NULL

        UNION ALL

        SELECT N'ReceivableControlLineWithoutCompatibleParty', COUNT_BIG(*)
        FROM [acct].[JournalEntryLine] AS l
        INNER JOIN [acct].[JournalEntry] AS j ON j.[CompanyId] = l.[CompanyId] AND j.[Id] = l.[JournalEntryId]
        INNER JOIN [acct].[Account] AS a ON a.[CompanyId] = l.[CompanyId] AND a.[Id] = l.[AccountId]
        LEFT JOIN [acct].[Party] AS p ON p.[CompanyId] = l.[CompanyId] AND p.[Id] = l.[PartyId]
        WHERE j.[Status] = 1
          AND a.[ControlAccountType] = 1
          AND (l.[PartyId] IS NULL OR p.[PartyType] NOT IN (1, 3))

        UNION ALL

        SELECT N'PayableControlLineWithoutCompatibleParty', COUNT_BIG(*)
        FROM [acct].[JournalEntryLine] AS l
        INNER JOIN [acct].[JournalEntry] AS j ON j.[CompanyId] = l.[CompanyId] AND j.[Id] = l.[JournalEntryId]
        INNER JOIN [acct].[Account] AS a ON a.[CompanyId] = l.[CompanyId] AND a.[Id] = l.[AccountId]
        LEFT JOIN [acct].[Party] AS p ON p.[CompanyId] = l.[CompanyId] AND p.[Id] = l.[PartyId]
        WHERE j.[Status] = 1
          AND a.[ControlAccountType] = 2
          AND (l.[PartyId] IS NULL OR p.[PartyType] NOT IN (2, 3))

        UNION ALL

        SELECT N'DuplicateAccountCode', COALESCE(SUM(CAST(d.[DuplicateCount] - 1 AS bigint)), 0)
        FROM
        (
            SELECT COUNT_BIG(*) AS DuplicateCount
            FROM [acct].[Account]
            GROUP BY [CompanyId], [Code]
            HAVING COUNT_BIG(*) > 1
        ) AS d

        UNION ALL

        SELECT N'DuplicatePartyCode', COALESCE(SUM(CAST(d.[DuplicateCount] - 1 AS bigint)), 0)
        FROM
        (
            SELECT COUNT_BIG(*) AS DuplicateCount
            FROM [acct].[Party]
            GROUP BY [CompanyId], [PartyCode]
            HAVING COUNT_BIG(*) > 1
        ) AS d

        UNION ALL

        SELECT N'DuplicateJournalNumber', COALESCE(SUM(CAST(d.[DuplicateCount] - 1 AS bigint)), 0)
        FROM
        (
            SELECT COUNT_BIG(*) AS DuplicateCount
            FROM [acct].[JournalEntry]
            WHERE [JournalNo] IS NOT NULL
            GROUP BY [CompanyId], [JournalNo]
            HAVING COUNT_BIG(*) > 1
        ) AS d

        UNION ALL

        SELECT N'DuplicateVoucherNumber', COALESCE(SUM(CAST(d.[DuplicateCount] - 1 AS bigint)), 0)
        FROM
        (
            SELECT COUNT_BIG(*) AS DuplicateCount
            FROM [acct].[Voucher]
            WHERE [VoucherNo] IS NOT NULL
            GROUP BY [CompanyId], [VoucherType], [VoucherNo]
            HAVING COUNT_BIG(*) > 1
        ) AS d

        UNION ALL

        SELECT N'DuplicateCommandId', COALESCE(SUM(CAST(d.[DuplicateCount] - 1 AS bigint)), 0)
        FROM
        (
            SELECT COUNT_BIG(*) AS DuplicateCount
            FROM [core].[CommandExecution]
            GROUP BY [CompanyId], [CommandId]
            HAVING COUNT_BIG(*) > 1
        ) AS d

        UNION ALL

        SELECT N'InvalidSourceDocumentOwner', COUNT_BIG(*)
        FROM [acct].[SourceDocumentReference]
        WHERE ([VoucherId] IS NULL AND [JournalEntryId] IS NULL)
           OR ([VoucherId] IS NOT NULL AND [JournalEntryId] IS NOT NULL)

        UNION ALL

        SELECT N'PostedTrialBalanceDifference',
               CAST(CASE WHEN COALESCE(SUM(l.[Debit] - l.[Credit]), 0) = 0 THEN 0 ELSE 1 END AS bigint)
        FROM [acct].[JournalEntryLine] AS l
        INNER JOIN [acct].[JournalEntry] AS j ON j.[CompanyId] = l.[CompanyId] AND j.[Id] = l.[JournalEntryId]
        WHERE j.[Status] = 1;
        """;
}
