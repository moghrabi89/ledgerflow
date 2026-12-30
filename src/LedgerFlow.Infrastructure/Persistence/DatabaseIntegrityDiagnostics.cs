namespace LedgerFlow.Infrastructure.Persistence;

public static class DatabaseIntegrityDiagnostics
{
    public const string SuiteSql = """
        SET NOCOUNT ON;

        DECLARE @Results TABLE
        (
            Diagnostic nvarchar(100) NOT NULL,
            IssueCount bigint NOT NULL
        );

        INSERT INTO @Results (Diagnostic, IssueCount)
        SELECT N'UnbalancedPostedJournal', COUNT_BIG(*)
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
               COUNT_BIG(*)
        FROM
        (
            SELECT j.[CompanyId]
            FROM [acct].[JournalEntry] AS j
            INNER JOIN [acct].[JournalEntryLine] AS l ON l.[CompanyId] = j.[CompanyId] AND l.[JournalEntryId] = j.[Id]
            WHERE j.[Status] = 1
            GROUP BY j.[CompanyId]
            HAVING ABS(COALESCE(SUM(l.[Debit] - l.[Credit]), 0)) > 0
        ) AS t

        UNION ALL

        SELECT N'PostedJournalHeaderLinesMismatch',
               COUNT_BIG(*)
        FROM [acct].[JournalEntry] AS j
        OUTER APPLY
        (
            SELECT COALESCE(SUM(l.[Debit]), 0) AS SumDebit,
                   COALESCE(SUM(l.[Credit]), 0) AS SumCredit
            FROM [acct].[JournalEntryLine] AS l
            WHERE l.[CompanyId] = j.[CompanyId]
              AND l.[JournalEntryId] = j.[Id]
        ) AS ls
        WHERE j.[Status] = 1
          AND (ls.[SumDebit] <> j.[TotalDebit] OR ls.[SumCredit] <> j.[TotalCredit]);

        IF OBJECT_ID(N'[acct].[StockBalance]', N'U') IS NOT NULL
        BEGIN
            INSERT INTO @Results (Diagnostic, IssueCount)
            EXEC sp_executesql N'SELECT N''NegativeInventoryOnHand'', COUNT_BIG(*) FROM [acct].[StockBalance] WHERE [QuantityOnHand] < 0;';
        END
        ELSE
        BEGIN
            INSERT INTO @Results (Diagnostic, IssueCount) VALUES (N'NegativeInventoryOnHand', 0);
        END;

        IF OBJECT_ID(N'[acct].[PayrollRun]', N'U') IS NOT NULL
        BEGIN
            INSERT INTO @Results (Diagnostic, IssueCount)
            EXEC sp_executesql N'SELECT N''UnbalancedPostedPayrollRun'', COUNT_BIG(*) FROM [acct].[PayrollRun] WHERE [Status] = 4 AND ABS(([TotalGrossSalary] + [TotalEmployerSsc]) - ([TotalNetPay] + [TotalEmployeeSsc] + [TotalEmployerSsc] + [TotalIncomeTax] + [TotalOtherDeductions])) > 0;';
        END
        ELSE
        BEGIN
            INSERT INTO @Results (Diagnostic, IssueCount) VALUES (N'UnbalancedPostedPayrollRun', 0);
        END;

        SELECT Diagnostic, IssueCount FROM @Results;
        """;
}
