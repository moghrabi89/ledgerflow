using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class TaxPersistenceTests
{
    private const string PreviousMigrationId = "20261211210000_AddFxRevaluationLifecycle";
    private const string TaxRulesMigrationId = "20261215090000_AddTaxRulesPersistence";

    [Fact]
    public void TaxRulesAndJournalTaxFactsAreCompanyScopedVersionedAndConstrained()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTax_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long outputCodeId;
            long inputCodeId;
            long outputVersionId;
            long inputVersionId;
            long secondCompanyVersionId;
            long taxLineId;
            long creditLineId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("TAX-A", "Tax Company A");
                var secondCompany = NewCompany("TAX-B", "Tax Company B");
                context.Companies.AddRange(company, secondCompany);
                context.SaveChanges();
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                context.CurrencyMasters.AddRange(NewCurrency(companyId, "JOD", 3), NewCurrency(secondCompanyId, "JOD", 3));

                var outputCode = NewTaxCode(companyId, "OUT-STD", direction: 1, treatment: 1);
                var inputCode = NewTaxCode(companyId, "IN-STD", direction: 2, treatment: 1);
                var secondCompanyCode = NewTaxCode(secondCompanyId, "OUT-STD", direction: 1, treatment: 1);
                context.TaxCodes.AddRange(outputCode, inputCode, secondCompanyCode);
                context.SaveChanges();
                outputCodeId = outputCode.Id;
                inputCodeId = inputCode.Id;

                var outputVersion = NewRateVersion(companyId, outputCodeId, 1, new DateOnly(2026, 1, 1), null, 16.0000m);
                var inputVersion = NewRateVersion(companyId, inputCodeId, 1, new DateOnly(2026, 1, 1), null, 16.0000m, recoverable: 100.0000m);
                var secondCompanyVersion = NewRateVersion(secondCompanyId, secondCompanyCode.Id, 1, new DateOnly(2026, 1, 1), null, 16.0000m);
                context.TaxRateVersions.AddRange(outputVersion, inputVersion, secondCompanyVersion);
                context.SaveChanges();
                outputVersionId = outputVersion.Id;
                inputVersionId = inputVersion.Id;
                secondCompanyVersionId = secondCompanyVersion.Id;

                var account = NewAccount(companyId, "2400-TAX");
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

                var debitLine = NewLine(companyId, journal.Id, account.Id, 1, 116.000m, 0m);
                var creditLine = NewLine(companyId, journal.Id, account.Id, 2, 0m, 100.000m);
                var taxLine = NewLine(companyId, journal.Id, account.Id, 3, 0m, 16.000m);
                context.JournalEntryLines.AddRange(debitLine, creditLine, taxLine);
                context.SaveChanges();
                taxLineId = taxLine.Id;
                creditLineId = creditLine.Id;

                context.JournalLineTaxFacts.Add(NewFact(companyId, taxLineId, outputCodeId, outputVersionId, 100.000m, 16.000m));
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var code = context.TaxCodes.AsNoTracking().Single(item => item.Id == outputCodeId);
                var version = context.TaxRateVersions.AsNoTracking().Single(item => item.Id == outputVersionId);
                var fact = context.JournalLineTaxFacts.AsNoTracking().Single(item => item.JournalEntryLineId == taxLineId);

                Assert.Equal("OUT-STD", code.Code);
                Assert.True(code.IsActive);
                Assert.Equal(16.0000m, version.RatePercent);
                Assert.Equal("Synthetic tax authority", version.Source);
                Assert.Equal(outputVersionId, fact.TaxRateVersionId);
                Assert.Equal(100.000000m, fact.NetAmount);
                Assert.Equal(16.000000m, fact.TaxAmount);
                Assert.Equal(16.000000m, fact.NonRecoverableTaxAmount);
                Assert.Equal("JOD", fact.CurrencyCode);
                Assert.NotEmpty(fact.RowVersion);
            }

            AssertDatabaseUpdateRejected(connectionString, NewTaxCode(companyId, "out std", direction: 1, treatment: 1));
            AssertDatabaseUpdateRejected(connectionString, NewTaxCode(companyId, "OUT-STD", direction: 1, treatment: 1));
            AssertDatabaseUpdateRejected(connectionString, NewTaxCode(companyId, "OUT-BAD", direction: 3, treatment: 1));
            AssertDatabaseUpdateRejected(connectionString, NewRateVersion(companyId, outputCodeId, 1, new DateOnly(2027, 1, 1), null, 18.0000m));
            AssertDatabaseUpdateRejected(connectionString, NewRateVersion(companyId, outputCodeId, 2, new DateOnly(2027, 1, 1), new DateOnly(2026, 12, 31), 18.0000m));
            AssertDatabaseUpdateRejected(connectionString, NewRateVersion(companyId, outputCodeId, 3, new DateOnly(2027, 1, 1), null, 100.5000m));
            AssertDatabaseUpdateRejected(connectionString, NewRateVersion(companyId, outputCodeId, 4, new DateOnly(2027, 1, 1), null, 18.0000m, source: " "));
            AssertDatabaseUpdateRejected(connectionString, NewRateVersion(secondCompanyId, outputCodeId, 5, new DateOnly(2027, 1, 1), null, 18.0000m));

            AssertDatabaseUpdateRejected(connectionString, NewFact(companyId, taxLineId, outputCodeId, outputVersionId, 100.000m, 16.000m));
            AssertDatabaseUpdateRejected(connectionString, NewFact(companyId, creditLineId, outputCodeId, inputVersionId, 100.000m, 16.000m));
            AssertDatabaseUpdateRejected(connectionString, NewFact(companyId, creditLineId, outputCodeId, secondCompanyVersionId, 100.000m, 16.000m));
            AssertDatabaseUpdateRejected(connectionString, NewFact(companyId, creditLineId, inputCodeId, inputVersionId, 100.000m, 16.000m, recoverable: 10.000m, nonRecoverable: 5.000m));
            AssertDatabaseUpdateRejected(connectionString, NewFact(companyId, creditLineId, outputCodeId, outputVersionId, 100.000m, 16.000m, rateDate: new DateOnly(2026, 12, 12)));

            using (var context = CreateContext(connectionString))
            {
                context.JournalLineTaxFacts.Add(NewFact(companyId, creditLineId, inputCodeId, inputVersionId, 100.000m, 16.000m, recoverable: 16.000m, nonRecoverable: 0m, adjustmentKind: 2));
                context.SaveChanges();
            }

            Assert.Equal(2, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[JournalLineTaxFact] WHERE [CompanyId] = {companyId};"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void TaxRulesMigrationRollbackPreservesPriorSchemaAndPostedJournalMeaning()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long debitLineId;

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);

                var company = NewCompany("LEGACY-TAX", "Legacy Tax Upgrade");
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;
                context.CurrencyMasters.Add(NewCurrency(companyId, "JOD", 3));

                var account = NewAccount(companyId, "4100-LEGACY-TAX");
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

                context.GetService<IMigrator>().Migrate(TaxRulesMigrationId);
            }

            Assert.Equal(TaxRulesMigrationId, LatestMigration(connectionString));
            Assert.Equal(3, TaxTableCount(connectionString));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {debitLineId};"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[JournalLineTaxFact] WHERE [CompanyId] = {companyId};"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);
            }

            Assert.Equal(PreviousMigrationId, LatestMigration(connectionString));
            Assert.Equal(0, TaxTableCount(connectionString));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {debitLineId};"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Currency] WHERE [CompanyId] = {companyId} AND [Code] = 'JOD';"));
            Assert.Equal(2, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'FxRevaluationRun', N'FxRevaluationLine');"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(TaxRulesMigrationId);
            }

            Assert.Equal(TaxRulesMigrationId, LatestMigration(connectionString));
            Assert.Equal(3, TaxTableCount(connectionString));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static TaxCodeRecord NewTaxCode(long companyId, string code, byte direction, byte treatment) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = $"Tax code {code}",
            NameAr = "رمز ضريبي",
            Direction = direction,
            Treatment = treatment,
            SupplyLocation = 1,
            IsActive = true
        };

    private static TaxRateVersionRecord NewRateVersion(
        long companyId,
        long taxCodeId,
        int version,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        decimal rate,
        decimal recoverable = 0m,
        string source = "Synthetic tax authority") =>
        new()
        {
            CompanyId = companyId,
            TaxCodeId = taxCodeId,
            Version = version,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            RatePercent = rate,
            RecoverablePercent = recoverable,
            Status = 2,
            Source = source,
            SourceReference = "TEST-ONLY"
        };

    private static JournalLineTaxFact NewFact(
        long companyId,
        long journalEntryLineId,
        long taxCodeId,
        long taxRateVersionId,
        decimal net,
        decimal tax,
        decimal recoverable = 0m,
        decimal? nonRecoverable = null,
        byte adjustmentKind = 1,
        DateOnly? rateDate = null) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryLineId = journalEntryLineId,
            TaxCodeId = taxCodeId,
            TaxRateVersionId = taxRateVersionId,
            AdjustmentKind = adjustmentKind,
            PricingBasis = 1,
            TaxPointDate = new DateOnly(2026, 12, 11),
            RateDate = rateDate ?? new DateOnly(2026, 12, 11),
            CurrencyCode = "JOD",
            NetAmount = net,
            TaxAmount = tax,
            RecoverableTaxAmount = recoverable,
            NonRecoverableTaxAmount = nonRecoverable ?? (tax - recoverable)
        };

    private static string LatestMigration(string connectionString) =>
        ExecuteScalarString(connectionString, "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;");

    private static int TaxTableCount(string connectionString) =>
        ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'TaxCode', N'TaxRateVersion', N'JournalLineTaxFact');");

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
        decimal total = 116.000m) =>
        new()
        {
            CompanyId = companyId,
            JournalNo = $"JV-TAX-{Guid.NewGuid():N}",
            JournalType = 1,
            DocumentDate = new DateOnly(2026, 12, 11),
            PostingDate = new DateOnly(2026, 12, 11),
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            Description = "Tax persistence validation",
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for tax persistence tests.")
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
