using System.Globalization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class TreasuryPersistenceTests
{
    private const string PreviousMigrationId = "20261217125928_AddJordanEInvoicingPersistence";
    private const string TreasuryMigrationId = "20261226124156_AddCashAndTreasuryPersistence";

    private static readonly string[] ExpectedTreasuryTables =
    [
        "TreasuryAccount",
        "BankStatementImport",
        "BankStatementLine",
        "BankReconciliation",
        "BankReconciliationMatch",
        "ChequeRegister",
        "TreasuryTransfer",
        "TreasuryAdjustment"
    ];

    [Fact]
    public void TreasuryMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTrsMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(TreasuryMigrationId, applied);
            }

            foreach (var tableName in ExpectedTreasuryTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(TreasuryMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedTreasuryTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(0, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(0, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(TreasuryMigrationId, appliedAfterReapply);
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void TreasuryConstraintsAndFinalizedReconciliationTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTrs_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long periodId;
            long bankGlAccountId;
            long cashGlAccountId;
            long bankTreasuryAccountId;
            long statementImportId;
            long statementLineId;
            long journalEntryLineId;
            long reconciliationId;
            long matchId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "TRS-CO",
                    NameEn = "Treasury Persistence Test Co",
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
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                fiscalYearId = fiscalYear.Id;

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

                var bankGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1120-BANK",
                    NameEn = "Main Operating Bank",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var cashGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1110-CASH",
                    NameEn = "Main Cashbox",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(bankGl, cashGl);
                context.SaveChanges();

                periodId = period.Id;
                bankGlAccountId = bankGl.Id;
                cashGlAccountId = cashGl.Id;

                // Verify expanded DocumentSequence and JournalEntry type check constraints (8, 9, 10).
                context.DocumentSequences.AddRange(
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.TreasuryTransfer,
                        Prefix = "TR-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.TreasuryAdjustment,
                        Prefix = "TA-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.ChequeClearing,
                        Prefix = "CQ-2026-",
                        NextValue = 1,
                        Padding = 6
                    });

                var journalEntry = new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    JournalType = (byte)JournalType.TreasuryTransfer,
                    Status = (byte)JournalStatus.Draft,
                    DocumentDate = new DateOnly(2026, 12, 20),
                    PostingDate = new DateOnly(2026, 12, 20),
                    Description = "Treasury transfer draft for match test",
                    TotalDebit = 250.0000m,
                    TotalCredit = 250.0000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntries.Add(journalEntry);
                context.SaveChanges();

                var journalLine = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntry.Id,
                    LineNo = 1,
                    AccountId = bankGlAccountId,
                    Debit = 250.0000m,
                    Credit = 0m,
                    Description = "Bank transfer deposit",
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntryLines.Add(journalLine);

                var now = DateTimeOffset.UtcNow;
                var bankAccount = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BANK-01",
                    Name = "Arab Bank JOD",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = bankGlAccountId,
                    CurrencyCode = "JOD",
                    BankName = "Arab Bank",
                    AccountNumberOrIban = "JO94CBJO0010000000000131000302",
                    SwiftBic = "ARABJOAX",
                    OverdraftLimit = 0m,
                    ImprestLimit = 0m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                var cashAccount = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "CASH-01",
                    Name = "HQ Cashbox",
                    Kind = (int)TreasuryAccountKind.Cashbox,
                    GlAccountId = cashGlAccountId,
                    CurrencyCode = "JOD",
                    OverdraftLimit = 0m,
                    ImprestLimit = 500.0000m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.TreasuryAccounts.AddRange(bankAccount, cashAccount);
                context.SaveChanges();

                bankTreasuryAccountId = bankAccount.Id;
                journalEntryLineId = journalLine.Id;

                var statementImport = new BankStatementImportRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    StatementReference = "STMT-2026-12",
                    FingerprintSha256 = new string('a', 64),
                    StatementStartDate = new DateOnly(2026, 12, 1),
                    StatementEndDate = new DateOnly(2026, 12, 31),
                    OpeningBalance = 1000.0000m,
                    ClosingBalance = 1250.0000m,
                    LineCount = 1,
                    ImportedAtUtc = now,
                    ImportedByUserId = 1
                };
                context.BankStatementImports.Add(statementImport);
                context.SaveChanges();
                statementImportId = statementImport.Id;

                var statementLine = new BankStatementLineRecord
                {
                    CompanyId = companyId,
                    BankStatementImportId = statementImportId,
                    LineNumber = 1,
                    BookingDate = new DateOnly(2026, 12, 20),
                    ValueDate = new DateOnly(2026, 12, 20),
                    Description = "Inbound transfer",
                    Reference = "TR-2026-000001",
                    DebitAmount = 0m,
                    CreditAmount = 250.0000m,
                    SignedAmount = 250.0000m,
                    RunningBalance = 1250.0000m,
                    Status = (int)BankStatementLineStatus.Unmatched
                };
                context.BankStatementLines.Add(statementLine);
                context.SaveChanges();
                statementLineId = statementLine.Id;
            }

            // 1. Unique (CompanyId, GlAccountId) on TreasuryAccount rejects duplicate GL account binding.
            AssertDatabaseUpdateRejected(
                connectionString,
                new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BANK-02",
                    Name = "Duplicate GL Binding",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = bankGlAccountId,
                    CurrencyCode = "JOD",
                    OverdraftLimit = 0m,
                    ImprestLimit = 0m,
                    IsActive = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 2. CK_ChequeRegister_Dates rejects MaturityDate < IssueDate.
            AssertDatabaseUpdateRejected(
                connectionString,
                new ChequeRegisterRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    Direction = (int)ChequeDirection.Issued,
                    ChequeNumber = "CHQ-0001",
                    IssueDate = new DateOnly(2026, 12, 20),
                    MaturityDate = new DateOnly(2026, 12, 10),
                    Amount = 100.0000m,
                    CurrencyCode = "JOD",
                    Status = (int)ChequeStatus.Registered,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 3. CK_TreasuryTransfer_DistinctAccounts rejects SourceTreasuryAccountId == DestinationTreasuryAccountId.
            AssertDatabaseUpdateRejected(
                connectionString,
                new TreasuryTransferRecord
                {
                    CompanyId = companyId,
                    TransferNumber = "TR-2026-000001",
                    SourceTreasuryAccountId = bankTreasuryAccountId,
                    DestinationTreasuryAccountId = bankTreasuryAccountId,
                    TransferDate = new DateOnly(2026, 12, 20),
                    SourceAmount = 100.0000m,
                    SourceCurrencyCode = "JOD",
                    ExchangeRate = 1.000000000000m,
                    BaseAmount = 100.0000m,
                    Status = (int)TreasuryTransferStatus.Draft,
                    Description = "Self transfer must fail",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 4. CK_BankReconciliation_FinalizedBalanced rejects Status=2 with Difference != 0 or FinalizedAtUtc == null.
            AssertDatabaseUpdateRejected(
                connectionString,
                new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 5.0000m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = DateTimeOffset.UtcNow,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = null,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 5. Create InProgress reconciliation + match, then finalize cleanly.
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var reconciliation = new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.InProgress,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(reconciliation);
                context.SaveChanges();
                reconciliationId = reconciliation.Id;

                var match = new BankReconciliationMatchRecord
                {
                    CompanyId = companyId,
                    BankReconciliationId = reconciliationId,
                    BankStatementLineId = statementLineId,
                    JournalEntryLineId = journalEntryLineId,
                    MatchedAmount = 250.0000m,
                    MatchEvidence = "Exact reference and amount match",
                    CreatedAtUtc = now
                };
                context.BankReconciliationMatches.Add(match);
                context.SaveChanges();
                matchId = match.Id;
            }

            using (var context = CreateContext(connectionString))
            {
                var reconciliation = context.BankReconciliations.Single(x => x.Id == reconciliationId);
                reconciliation.Status = (int)BankReconciliationStatus.Finalized;
                reconciliation.FinalizedAtUtc = DateTimeOffset.UtcNow;
                reconciliation.FinalizedByUserId = 1;
                reconciliation.UpdatedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // 6. TR_BankReconciliation_ImmutableFinalized (51013) blocks arbitrary UPDATE and DELETE on Finalized rows.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BankReconciliation] SET [BookBalance] = 999.0000 WHERE [Id] = @Id;",
                reconciliationId,
                51013);

            long childlessFinalizedReconciliationId;
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var standalone = new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = now,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(standalone);
                context.SaveChanges();
                childlessFinalizedReconciliationId = standalone.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BankReconciliation] WHERE [Id] = @Id;",
                childlessFinalizedReconciliationId,
                51013);

            // 7. TR_BankReconciliationMatch_ImmutableFinalized (51014) blocks UPDATE and DELETE when parent reconciliation is Finalized.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BankReconciliationMatch] SET [MatchEvidence] = N'Tampered' WHERE [Id] = @Id;",
                matchId,
                51014);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BankReconciliationMatch] WHERE [Id] = @Id;",
                matchId,
                51014);

            // 8. Governed Finalized (2) -> Reversed (3) transition with business columns unchanged succeeds.
            using (var context = CreateContext(connectionString))
            {
                var reconciliation = context.BankReconciliations.Single(x => x.Id == reconciliationId);
                reconciliation.Status = (int)BankReconciliationStatus.Reversed;
                reconciliation.UpdatedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for treasury persistence tests.")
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
