using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Currencies;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FxAdministrationStoreTests
{
    [Fact]
    public async Task CurrencyAndRateAdministrationAreAuditedAppendOnlyAndCompanyScoped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxAdmin_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfFxAdministrationStore(connectionString);
            var actor = new FxAdministrationActor(
                seed.CompanyId,
                seed.UserId,
                new HashSet<string>(
                    [PermissionKeys.CurrenciesView, PermissionKeys.CurrenciesManage],
                    StringComparer.Ordinal),
                Guid.Parse("30af2c57-aafb-4923-baa7-a49a82d83601"),
                new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc));

            var created = await store.CreateCurrencyAsync(
                actor,
                new CurrencyDefinition("USD", 2),
                cancellationToken);
            Assert.Equal(FxAdministrationStatus.Success, created.Status);
            Assert.NotNull(created.Value);
            Assert.Equal("USD", created.Value.Code);
            Assert.Equal((byte)2, created.Value.Scale);
            Assert.True(created.Value.IsActive);

            var currencies = await store.ListCurrenciesAsync(seed.CompanyId, cancellationToken);
            Assert.Equal(2, currencies.Count);
            Assert.Contains(currencies, item => item.Code == "JOD" && item.Scale == 3);
            Assert.Contains(currencies, item => item.Code == "USD" && item.Scale == 2);

            var foreignCurrencies = await store.ListCurrenciesAsync(
                seed.SecondCompanyId,
                cancellationToken);
            Assert.Single(foreignCurrencies);
            Assert.Equal("JOD", foreignCurrencies[0].Code);

            var deactivated = await store.SetCurrencyStateAsync(
                actor,
                new SetCurrencyStateAdministrationCommand(
                    "USD",
                    false,
                    created.Value.RowVersion),
                cancellationToken);
            Assert.Equal(FxAdministrationStatus.Success, deactivated.Status);
            Assert.False(deactivated.Value!.IsActive);

            var stale = await store.SetCurrencyStateAsync(
                actor,
                new SetCurrencyStateAdministrationCommand(
                    "USD",
                    true,
                    created.Value.RowVersion),
                cancellationToken);
            Assert.Equal(FxAdministrationStatus.ConcurrencyConflict, stale.Status);

            var baseCurrency = currencies.Single(item => item.Code == "JOD");
            var baseDeactivate = await store.SetCurrencyStateAsync(
                actor,
                new SetCurrencyStateAdministrationCommand(
                    "JOD",
                    false,
                    baseCurrency.RowVersion),
                cancellationToken);
            Assert.Equal(FxAdministrationStatus.ValidationFailed, baseDeactivate.Status);

            var reactivated = await store.SetCurrencyStateAsync(
                actor,
                new SetCurrencyStateAdministrationCommand(
                    "USD",
                    true,
                    deactivated.Value.RowVersion),
                cancellationToken);
            Assert.Equal(FxAdministrationStatus.Success, reactivated.Status);

            var quote = new ExchangeRateQuote(
                "USD",
                "JOD",
                0.720m,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                "CBJ-2026-12-31");

            var firstRate = await store.RecordExchangeRateAsync(
                actor,
                quote,
                cancellationToken);
            var idempotentRate = await store.RecordExchangeRateAsync(
                actor with
                {
                    CorrelationId = Guid.Parse("30af2c57-aafb-4923-baa7-a49a82d83602")
                },
                quote,
                cancellationToken);
            var conflictingRate = await store.RecordExchangeRateAsync(
                actor with
                {
                    CorrelationId = Guid.Parse("30af2c57-aafb-4923-baa7-a49a82d83603")
                },
                quote with { Rate = 0.721m },
                cancellationToken);

            Assert.Equal(FxAdministrationStatus.Success, firstRate.Status);
            Assert.Equal(FxAdministrationStatus.Success, idempotentRate.Status);
            Assert.Equal(firstRate.Value!.Id, idempotentRate.Value!.Id);
            Assert.Equal(FxAdministrationStatus.Conflict, conflictingRate.Status);

            var rates = await store.ListExchangeRatesAsync(
                seed.CompanyId,
                "USD",
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31),
                50,
                cancellationToken);
            Assert.Single(rates);
            Assert.Equal(0.720m, rates[0].Rate);
            Assert.Equal("CBJ-DAILY", rates[0].Source);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.ExchangeRateRecords.CountAsync(
                    item => item.CompanyId == seed.CompanyId,
                    cancellationToken));
            Assert.Equal(
                4,
                await verification.AuditEvents.CountAsync(
                    item => item.CompanyId == seed.CompanyId &&
                            (item.EventType == "CURRENCY_CREATED" ||
                             item.EventType == "CURRENCY_STATE_CHANGED" ||
                             item.EventType == "EXCHANGE_RATE_RECORDED"),
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task RevaluationAdministrationReadModelReturnsDurableRunAndJournalEvidence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxAdminRead_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            long runId;

            await using (var context = CreateContext(connectionString))
            {
                var usd = NewCurrency(seed.CompanyId, "USD", 2);
                context.CurrencyMasters.Add(usd);
                var gain = NewAccount(seed.CompanyId, seed.UserId, "4790", AccountClass.Revenue, "C");
                var loss = NewAccount(seed.CompanyId, seed.UserId, "6790", AccountClass.Expense, "D");
                context.Accounts.AddRange(gain, loss);
                await context.SaveChangesAsync(cancellationToken);

                var run = new FxRevaluationRun
                {
                    CompanyId = seed.CompanyId,
                    RunKey = "FY2026-USD-NO-EFFECT",
                    RevaluationDate = new DateOnly(2026, 12, 31),
                    PostingDate = new DateOnly(2026, 12, 31),
                    TransactionCurrencyCode = "USD",
                    BaseCurrencyCode = "JOD",
                    Rate = 0.700m,
                    RateEffectiveDate = new DateOnly(2026, 12, 31),
                    RateSource = "CBJ-DAILY",
                    RateSourceReference = "CBJ-2026-12-31",
                    UnrealizedGainAccountId = gain.Id,
                    UnrealizedLossAccountId = loss.Id,
                    RequestHash = Enumerable.Repeat((byte)0x24, 32).ToArray(),
                    Status = (byte)FxRevaluationRunStatus.NoEffect,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc)
                };
                context.FxRevaluationRuns.Add(run);
                await context.SaveChangesAsync(cancellationToken);
                runId = run.Id;
            }

            var store = new EfFxAdministrationStore(connectionString);
            var page = await store.ListRevaluationRunsAsync(
                seed.CompanyId,
                null,
                20,
                cancellationToken);
            var item = Assert.Single(page.Items);
            Assert.Equal(runId, item.Id);
            Assert.Equal("FY2026-USD-NO-EFFECT", item.RunKey);
            Assert.Equal(FxRevaluationRunStatus.NoEffect, item.Status);
            Assert.Null(item.JournalEntryId);
            Assert.Empty(item.Lines);
            Assert.Equal(8, item.RowVersion.Length);

            var exact = await store.GetRevaluationRunAsync(
                seed.CompanyId,
                runId,
                cancellationToken);
            Assert.NotNull(exact);
            Assert.Equal(item.RunKey, exact.RunKey);

            var crossCompany = await store.GetRevaluationRunAsync(
                seed.SecondCompanyId,
                runId,
                cancellationToken);
            Assert.Null(crossCompany);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = NewCompany("FX-ADMIN-A");
        var secondCompany = NewCompany("FX-ADMIN-B");
        context.Companies.AddRange(company, secondCompany);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "fx-admin",
            DisplayName = "FX Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        context.CurrencyMasters.AddRange(
            NewCurrency(company.Id, "JOD", 3),
            NewCurrency(secondCompany.Id, "JOD", 3));
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(company.Id, secondCompany.Id, user.Id);
    }

    private static Company NewCompany(string code) =>
        new()
        {
            Code = code,
            NameEn = code,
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
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static Account NewAccount(
        long companyId,
        long userId,
        string code,
        AccountClass accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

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
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for FX administration integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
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

    private sealed record SeedState(long CompanyId, long SecondCompanyId, long UserId);
}
