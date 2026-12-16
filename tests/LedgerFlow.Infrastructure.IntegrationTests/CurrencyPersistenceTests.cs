using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class CurrencyPersistenceTests
{
    private const string PreviousMigrationId = "20261210144500_AddIntegrationPersistenceFoundation";
    private const string CurrencyMigrationId = "20261211183000_AddCurrencyPersistenceFoundation";

    [Fact]
    public void CurrencyRateRegistryAndJournalFactsAreCompanyScopedAndDurable()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCurrency_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long debitLineId;
            long rateId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("FX-A", "FX Company A");
                var secondCompany = NewCompany("FX-B", "FX Company B");
                context.Companies.AddRange(company, secondCompany);
                context.SaveChanges();
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                context.CurrencyMasters.AddRange(
                    NewCurrency(companyId, "JOD", 3),
                    NewCurrency(companyId, "USD", 2),
                    NewCurrency(secondCompanyId, "JOD", 3),
                    NewCurrency(secondCompanyId, "EUR", 2));
                context.SaveChanges();

                var rate = new ExchangeRateRecord
                {
                    CompanyId = companyId,
                    TransactionCurrencyCode = "USD",
                    BaseCurrencyCode = "JOD",
                    Rate = 0.709000000000m,
                    EffectiveDate = new DateOnly(2026, 12, 11),
                    Source = "CBJ-DAILY",
                    SourceReference = "CBJ-2026-12-11"
                };
                context.ExchangeRateRecords.Add(rate);

                var account = NewAccount(companyId, "5100-FX");
                var fiscalYear = NewFiscalYear(companyId);
                context.Accounts.Add(account);
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();

                var period = NewPeriod(companyId, fiscalYear.Id);
                context.AccountingPeriods.Add(period);
                context.SaveChanges();

                var journal = NewJournal(companyId, fiscalYear.Id, period.Id);
                context.JournalEntries.Add(journal);
                context.SaveChanges();

                var debitLine = NewLine(companyId, journal.Id, account.Id, 1, 70.900m, 0m);
                var creditLine = NewLine(companyId, journal.Id, account.Id, 2, 0m, 70.900m);
                context.JournalEntryLines.AddRange(debitLine, creditLine);
                context.SaveChanges();

                rateId = rate.Id;
                debitLineId = debitLine.Id;

                context.JournalLineCurrencyFacts.Add(new JournalLineCurrencyFact
                {
                    CompanyId = companyId,
                    JournalEntryLineId = debitLine.Id,
                    TransactionCurrencyCode = "USD",
                    TransactionAmount = 100.000000m,
                    BaseCurrencyCode = "JOD",
                    Rate = 0.709000000000m,
                    RateEffectiveDate = new DateOnly(2026, 12, 11),
                    RateSource = "CBJ-DAILY",
                    RateSourceReference = "CBJ-2026-12-11",
                    ExchangeRateRecordId = rate.Id
                });
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var storedRate = context.ExchangeRateRecords.AsNoTracking().Single(item => item.Id == rateId);
                var fact = context.JournalLineCurrencyFacts.AsNoTracking().Single(item => item.JournalEntryLineId == debitLineId);

                Assert.Equal(0.709000000000m, storedRate.Rate);
                Assert.Equal("CBJ-DAILY", storedRate.Source);
                Assert.Equal("USD", fact.TransactionCurrencyCode);
                Assert.Equal(100.000000m, fact.TransactionAmount);
                Assert.Equal("JOD", fact.BaseCurrencyCode);
                Assert.Equal(0.709000000000m, fact.Rate);
                Assert.Equal(rateId, fact.ExchangeRateRecordId);
                Assert.NotEmpty(fact.RowVersion);
            }

            AssertDatabaseUpdateRejected(connectionString, new ExchangeRateRecord
            {
                CompanyId = companyId,
                TransactionCurrencyCode = "EUR",
                BaseCurrencyCode = "JOD",
                Rate = 0.800000000000m,
                EffectiveDate = new DateOnly(2026, 12, 11),
                Source = "CROSS-COMPANY"
            });

            AssertDatabaseUpdateRejected(connectionString, new JournalLineCurrencyFact
            {
                CompanyId = companyId,
                JournalEntryLineId = debitLineId,
                TransactionCurrencyCode = "USD",
                TransactionAmount = 1.000000m,
                BaseCurrencyCode = "USD",
                Rate = 1.000000000000m,
                RateEffectiveDate = new DateOnly(2026, 12, 11),
                RateSource = "INVALID-PAIR"
            });

            var thirdCompanyId = CreateCompany(connectionString, "FX-C", "FX Company C");
            AssertDatabaseUpdateRejected(connectionString, NewCurrency(thirdCompanyId, "JOD", 2));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void CurrencyMigrationBackfillsBaseCurrencyAndRollbackPreservesLegacyJournalMeaning()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCurrencyUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long debitLineId;

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);

                var company = NewCompany("LEGACY-FX", "Legacy FX Upgrade");
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var account = NewAccount(companyId, "5100-LEGACY-FX");
                var fiscalYear = NewFiscalYear(companyId);
                context.Accounts.Add(account);
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();

                var period = NewPeriod(companyId, fiscalYear.Id);
                context.AccountingPeriods.Add(period);
                context.SaveChanges();

                var journal = NewJournal(companyId, fiscalYear.Id, period.Id, 25.000m);
                context.JournalEntries.Add(journal);
                context.SaveChanges();

                var debitLine = NewLine(companyId, journal.Id, account.Id, 1, 25.000m, 0m);
                var creditLine = NewLine(companyId, journal.Id, account.Id, 2, 0m, 25.000m);
                context.JournalEntryLines.AddRange(debitLine, creditLine);
                context.SaveChanges();
                debitLineId = debitLine.Id;

                context.GetService<IMigrator>().Migrate(CurrencyMigrationId);
            }

            Assert.Equal(CurrencyMigrationId, ExecuteScalarString(connectionString, "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Currency] WHERE [CompanyId] = {companyId} AND [Code] = 'JOD' AND [Scale] = 3;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {debitLineId};"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[JournalLineCurrencyFact] WHERE [CompanyId] = {companyId};"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);
            }

            Assert.Equal(PreviousMigrationId, ExecuteScalarString(connectionString, "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {debitLineId};"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'Currency', N'ExchangeRate', N'JournalLineCurrencyFact');"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(CurrencyMigrationId);
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Currency] WHERE [CompanyId] = {companyId} AND [Code] = 'JOD' AND [Scale] = 3;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {debitLineId};"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Company NewCompany(string code, string nameEn) =>
        new()
        {
            Code = code,
            NameEn = nameEn,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static long CreateCompany(string connectionString, string code, string nameEn)
    {
        using var context = CreateContext(connectionString);
        var company = NewCompany(code, nameEn);
        context.Companies.Add(company);
        context.SaveChanges();
        return company.Id;
    }

    private static CurrencyMaster NewCurrency(long companyId, string code, byte scale) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            Scale = scale,
            IsActive = true
        };

    private static Account NewAccount(long companyId, string code) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = 5,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static FiscalYear NewFiscalYear(long companyId) =>
        new()
        {
            CompanyId = companyId,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0,
            IsCurrent = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static AccountingPeriod NewPeriod(long companyId, long fiscalYearId) =>
        new()
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYearId,
            PeriodNo = 12,
            Name = "December 2026",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0
        };

    private static JournalEntry NewJournal(
        long companyId,
        long fiscalYearId,
        long periodId,
        decimal total = 70.900m) =>
        new()
        {
            CompanyId = companyId,
            JournalNo = $"JV-FX-{Guid.NewGuid():N}",
            JournalType = 1,
            DocumentDate = new DateOnly(2026, 12, 11),
            PostingDate = new DateOnly(2026, 12, 11),
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            Description = "Currency persistence validation",
            Status = 0,
            TotalDebit = total,
            TotalCredit = total,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static JournalEntryLine NewLine(
        long companyId,
        long journalEntryId,
        long accountId,
        int lineNo,
        decimal debit,
        decimal credit) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryId = journalEntryId,
            LineNo = lineNo,
            AccountId = accountId,
            Debit = debit,
            Credit = credit,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for currency persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString); connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static decimal ExecuteScalarDecimal(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString); connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToDecimal(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ExecuteScalarString(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString); connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString); connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """, connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
