using System.Globalization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PeriodClosePersistenceTests
{
    private const string PreviousMigrationId = "20261227073532_AddFixedAssetsPersistence";
    private const string PeriodCloseMigrationId = "20261227115018_AddPeriodAndYearEndClosingPersistence";

    private static readonly string[] ExpectedClosingTables =
    [
        "PeriodCloseRun",
        "PeriodCloseChecklistItem",
        "YearEndCloseRun",
        "FiscalYearOpeningBalanceSnapshot",
        "PeriodCloseAuditEvidence"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_YearEndCloseRun_ImmutableFinalized",
        "TR_FiscalYearOpeningBalanceSnapshot_AppendOnly"
    ];

    [Fact]
    public void PeriodCloseMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(PeriodCloseMigrationId, applied);
            }

            foreach (var tableName in ExpectedClosingTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(PeriodCloseMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedClosingTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(0, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(PeriodCloseMigrationId, appliedAfterReapply);
            }

            foreach (var tableName in ExpectedClosingTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void PeriodCloseConstraintsFilteredIndexAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowClose_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long nextFiscalYearId;
            long periodId;
            long cashAccountId;
            long retainedEarningsAccountId;
            long periodCloseRunId;
            long firstYearEndRunId;
            long snapshotId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "CLOSE-CO",
                    NameEn = "Period Close Persistence Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var nextFiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 12, 31),
                    Status = 0,
                    IsCurrent = false,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.AddRange(fiscalYear, nextFiscalYear);
                context.SaveChanges();
                fiscalYearId = fiscalYear.Id;
                nextFiscalYearId = nextFiscalYear.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 12,
                    Name = "2026-12",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);

                var cashAccount = NewAccount(companyId, "1010-CASH", "Cash", 1, "D");
                var retainedEarningsAccount = NewAccount(companyId, "3200-RE", "Retained Earnings", 3, "C");
                context.Accounts.AddRange(cashAccount, retainedEarningsAccount);
                context.SaveChanges();

                periodId = period.Id;
                cashAccountId = cashAccount.Id;
                retainedEarningsAccountId = retainedEarningsAccount.Id;

                // 1. Verify expanded DocumentSequence and JournalEntry type check constraints accept 19 (YearEndClose).
                context.DocumentSequences.Add(new DocumentSequence
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    DocumentType = (byte)FinancialDocumentType.YearEndClose,
                    Prefix = "YEC-2026-",
                    NextValue = 1,
                    Padding = 6
                });

                context.JournalEntries.Add(new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    JournalType = (byte)JournalType.YearEndClose,
                    Status = (byte)JournalStatus.Draft,
                    DocumentDate = new DateOnly(2026, 12, 31),
                    PostingDate = new DateOnly(2026, 12, 31),
                    Description = "Year-end closing type constraint check",
                    TotalDebit = 500.000m,
                    TotalCredit = 500.000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                });

                var now = DateTimeOffset.UtcNow;
                var periodCloseRun = new PeriodCloseRunRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    Mode = (byte)PeriodCloseMode.HardClose,
                    Status = (byte)PeriodCloseRunStatus.Completed,
                    CommandId = Guid.NewGuid(),
                    BlockingCount = 0,
                    WarningCount = 0,
                    InitiatedByUserId = 1,
                    InitiatedAtUtc = now,
                    CompletedByUserId = 1,
                    CompletedAtUtc = now,
                    Notes = "Period 12 hard close"
                };
                context.PeriodCloseRuns.Add(periodCloseRun);
                context.SaveChanges();
                periodCloseRunId = periodCloseRun.Id;

                context.PeriodCloseChecklistItems.Add(new PeriodCloseChecklistItemRecord
                {
                    CompanyId = companyId,
                    PeriodCloseRunId = periodCloseRunId,
                    Category = (byte)CloseChecklistCategory.TrialBalance,
                    Code = "TB_BALANCED",
                    Name = "Trial Balance Balanced",
                    IsMandatoryBlocker = true,
                    Status = (byte)CloseChecklistItemStatus.Passed,
                    VarianceAmount = 0m,
                    OpenExceptionCount = 0,
                    IsCompleted = true,
                    Summary = "Trial balance debits equal credits.",
                    EvaluatedAtUtc = now
                });

                var yearEndRun = new YearEndCloseRunRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    RetainedEarningsAccountId = retainedEarningsAccountId,
                    Status = (byte)YearEndCloseStatus.Completed,
                    NetIncome = 500.000m,
                    TotalDebit = 500.000m,
                    TotalCredit = 500.000m,
                    SnapshotSha256 = new string('a', 64),
                    CommandId = Guid.NewGuid(),
                    ClosedByUserId = 1,
                    ClosedAtUtc = now
                };
                context.YearEndCloseRuns.Add(yearEndRun);
                context.SaveChanges();
                firstYearEndRunId = yearEndRun.Id;

                var snapshot = new FiscalYearOpeningBalanceSnapshotRecord
                {
                    CompanyId = companyId,
                    YearEndCloseRunId = firstYearEndRunId,
                    FiscalYearId = nextFiscalYearId,
                    AccountId = cashAccountId,
                    AccountCode = "1010-CASH",
                    AccountName = "Cash",
                    AccountClass = (byte)AccountClass.Asset,
                    OpeningDebit = 500.000m,
                    OpeningCredit = 0m,
                    CreatedAtUtc = now
                };
                context.FiscalYearOpeningBalanceSnapshots.Add(snapshot);

                context.PeriodCloseAuditEvidences.Add(new PeriodCloseAuditEvidenceRecord
                {
                    CompanyId = companyId,
                    PeriodCloseRunId = periodCloseRunId,
                    YearEndCloseRunId = null,
                    EvidenceType = (byte)CloseEvidenceType.ChecklistSummary,
                    Summary = "Checklist evaluation completed with zero blockers.",
                    ContentSha256 = new string('b', 64),
                    PayloadJson = "{\"blockingCount\":0}",
                    CapturedByUserId = 1,
                    CapturedAtUtc = now
                });

                context.SaveChanges();
                snapshotId = snapshot.Id;
            }

            // 2. Filtered unique index UX_YearEndCloseRun_Company_FiscalYear_Active rejects duplicate active YearEndCloseRun.
            AssertDatabaseUpdateRejected(
                connectionString,
                new YearEndCloseRunRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    RetainedEarningsAccountId = retainedEarningsAccountId,
                    Status = (byte)YearEndCloseStatus.Completed,
                    NetIncome = 500.000m,
                    TotalDebit = 500.000m,
                    TotalCredit = 500.000m,
                    SnapshotSha256 = new string('c', 64),
                    CommandId = Guid.NewGuid(),
                    ClosedByUserId = 1,
                    ClosedAtUtc = DateTimeOffset.UtcNow
                });

            // 3. CHECK constraint on FiscalYearOpeningBalanceSnapshot rejects both sides > 0 or both sides == 0.
            AssertDatabaseUpdateRejected(
                connectionString,
                new FiscalYearOpeningBalanceSnapshotRecord
                {
                    CompanyId = companyId,
                    YearEndCloseRunId = firstYearEndRunId,
                    FiscalYearId = nextFiscalYearId,
                    AccountId = retainedEarningsAccountId,
                    AccountCode = "3200-RE",
                    AccountName = "Retained Earnings",
                    AccountClass = (byte)AccountClass.Equity,
                    OpeningDebit = 10.000m,
                    OpeningCredit = 10.000m,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                new FiscalYearOpeningBalanceSnapshotRecord
                {
                    CompanyId = companyId,
                    YearEndCloseRunId = firstYearEndRunId,
                    FiscalYearId = nextFiscalYearId,
                    AccountId = retainedEarningsAccountId,
                    AccountCode = "3200-RE",
                    AccountName = "Retained Earnings",
                    AccountClass = (byte)AccountClass.Equity,
                    OpeningDebit = 0m,
                    OpeningCredit = 0m,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });

            // 4. CHECK constraint on PeriodCloseAuditEvidence requires at least one owner run.
            AssertDatabaseUpdateRejected(
                connectionString,
                new PeriodCloseAuditEvidenceRecord
                {
                    CompanyId = companyId,
                    PeriodCloseRunId = null,
                    YearEndCloseRunId = null,
                    EvidenceType = (byte)CloseEvidenceType.ChecklistSummary,
                    Summary = "Orphan evidence must be rejected",
                    ContentSha256 = new string('d', 64),
                    PayloadJson = "{}",
                    CapturedByUserId = 1,
                    CapturedAtUtc = DateTimeOffset.UtcNow
                });

            // 5. Trigger 51020 blocks unauthorized UPDATE on Completed YearEndCloseRun.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[YearEndCloseRun] SET [NetIncome] = 999.0000 WHERE [Id] = @Id;",
                firstYearEndRunId,
                51020);

            // 6. Trigger 51021 blocks UPDATE and DELETE on FiscalYearOpeningBalanceSnapshot.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FiscalYearOpeningBalanceSnapshot] SET [OpeningDebit] = 1.0000 WHERE [Id] = @Id;",
                snapshotId,
                51021);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FiscalYearOpeningBalanceSnapshot] WHERE [Id] = @Id;",
                snapshotId,
                51021);

            // 7. Governed Status = 1 (Completed) -> 2 (Reversed) transition on YearEndCloseRun succeeds.
            using (var context = CreateContext(connectionString))
            {
                var run = context.YearEndCloseRuns.Single(x => x.Id == firstYearEndRunId);
                run.Status = (byte)YearEndCloseStatus.Reversed;
                run.ReversedByUserId = 1;
                run.ReversedAtUtc = DateTimeOffset.UtcNow;
                run.ReversalReason = "Post-audit adjusting entry required";
                context.SaveChanges();
            }

            // 8. After reversal, further UPDATE on Reversed YearEndCloseRun fails with 51020.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[YearEndCloseRun] SET [Status] = 1 WHERE [Id] = @Id;",
                firstYearEndRunId,
                51020);

            // 9. Filtered unique index allows a new Status = 1 YearEndCloseRun after reversal.
            long secondYearEndRunId;
            using (var context = CreateContext(connectionString))
            {
                var run2 = new YearEndCloseRunRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    RetainedEarningsAccountId = retainedEarningsAccountId,
                    Status = (byte)YearEndCloseStatus.Completed,
                    NetIncome = 525.000m,
                    TotalDebit = 525.000m,
                    TotalCredit = 525.000m,
                    SnapshotSha256 = new string('e', 64),
                    CommandId = Guid.NewGuid(),
                    ClosedByUserId = 1,
                    ClosedAtUtc = DateTimeOffset.UtcNow
                };
                context.YearEndCloseRuns.Add(run2);
                context.SaveChanges();
                secondYearEndRunId = run2.Id;
            }

            // 10. Trigger 51020 blocks DELETE on YearEndCloseRun (without child snapshots).
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[YearEndCloseRun] WHERE [Id] = @Id;",
                secondYearEndRunId,
                51020);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        byte accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static int TableExistsInAcctSchema(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'acct' AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int TriggerExists(string connectionString, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.triggers WHERE name = @TriggerName;",
            connection);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for period close persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
