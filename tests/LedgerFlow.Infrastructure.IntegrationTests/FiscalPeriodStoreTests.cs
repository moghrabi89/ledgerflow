using System.Text.Json;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FiscalPeriodStoreTests
{
    [Fact]
    public async Task FiscalLifecycleEnforcesOverlapOwnershipResolutionLockAuditAndConcurrency()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFiscal_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = Company("FISCAL1", "Fiscal Test Company");
                var secondCompany = Company("FISCAL2", "Second Fiscal Company");
                context.Companies.AddRange(company, secondCompany);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "fiscal-admin",
                    DisplayName = "Fiscal Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfFiscalPeriodStore(connectionString);
            var service = new FiscalPeriodService(store);
            var now = new DateTime(2026, 12, 6, 15, 20, 0, DateTimeKind.Utc);

            var created = await store.CreateFiscalYearAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now,
                new CreateFiscalYearCommand(
                    "FY2026",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    true),
                cancellationToken);

            Assert.Equal(FiscalPeriodStoreStatus.Success, created.Status);
            var year = created.FiscalYear
                ?? throw new InvalidOperationException("Fiscal year was not returned.");

            var overlap = await store.CreateFiscalYearAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(1),
                new CreateFiscalYearCommand(
                    "OVERLAP",
                    new DateOnly(2026, 7, 1),
                    new DateOnly(2027, 6, 30),
                    false),
                cancellationToken);
            Assert.Equal(FiscalPeriodStoreStatus.Conflict, overlap.Status);

            var secondCurrent = await store.CreateFiscalYearAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(2),
                new CreateFiscalYearCommand(
                    "FY2027",
                    new DateOnly(2027, 1, 1),
                    new DateOnly(2027, 12, 31),
                    true),
                cancellationToken);
            Assert.Equal(FiscalPeriodStoreStatus.Conflict, secondCurrent.Status);

            var definitions = FiscalPeriodRules.GeneratePeriods(year.StartDate, year.EndDate);
            var generated = await store.CreatePeriodsAsync(
                companyId,
                year.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(3),
                definitions,
                cancellationToken);

            Assert.Equal(FiscalPeriodStoreStatus.Success, generated.Status);
            Assert.Equal(12, generated.Periods.Count);

            await AssertCrossCompanyPeriodRejectedAsync(
                connectionString,
                secondCompanyId,
                year.Id,
                cancellationToken);

            var juneResolution = await service.ResolvePostingPeriodAsync(
                companyId,
                new DateOnly(2026, 6, 15),
                cancellationToken);
            Assert.Equal(FiscalPeriodOperationStatus.Success, juneResolution.Status);

            var june = juneResolution.Value
                ?? throw new InvalidOperationException("June period was not resolved.");
            var preLockRowVersion = june.RowVersion.ToArray();

            var locked = await store.SetPeriodLockStateAsync(
                companyId,
                june.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(4),
                true,
                "June close completed",
                june.RowVersion,
                cancellationToken);

            Assert.Equal(FiscalPeriodStoreStatus.Success, locked.Status);
            var lockedPeriod = locked.Period
                ?? throw new InvalidOperationException("Locked period was not returned.");
            Assert.Equal(AccountingPeriodStatus.Locked, lockedPeriod.Status);

            var blockedResolution = await service.ResolvePostingPeriodAsync(
                companyId,
                new DateOnly(2026, 6, 15),
                cancellationToken);
            Assert.Equal(FiscalPeriodOperationStatus.PeriodLocked, blockedResolution.Status);

            var staleReopen = await store.SetPeriodLockStateAsync(
                companyId,
                june.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(5),
                false,
                "Stale correction",
                preLockRowVersion,
                cancellationToken);
            Assert.Equal(FiscalPeriodStoreStatus.ConcurrencyConflict, staleReopen.Status);

            var reopened = await store.SetPeriodLockStateAsync(
                companyId,
                june.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(6),
                false,
                "Correction approved",
                lockedPeriod.RowVersion,
                cancellationToken);
            Assert.Equal(FiscalPeriodStoreStatus.Success, reopened.Status);
            Assert.Equal(AccountingPeriodStatus.Open, reopened.Period?.Status);

            var reopenedResolution = await service.ResolvePostingPeriodAsync(
                companyId,
                new DateOnly(2026, 6, 15),
                cancellationToken);
            Assert.Equal(FiscalPeriodOperationStatus.Success, reopenedResolution.Status);

            await using var verification = CreateContext(connectionString);
            var events = await verification.AuditEvents
                .AsNoTracking()
                .Where(entry =>
                    entry.CompanyId == companyId &&
                    (entry.EntityType == "FiscalYear" ||
                     entry.EntityType == "AccountingPeriod"))
                .OrderBy(entry => entry.OccurredAtUtc)
                .ToArrayAsync(cancellationToken);

            Assert.Contains(events, entry => entry.EventType == "FISCAL_YEAR_CREATED");
            Assert.Contains(events, entry => entry.EventType == "ACCOUNTING_PERIODS_GENERATED");

            var lockEvent = Assert.Single(
                events,
                entry => entry.EventType == "PERIOD_LOCKED");
            Assert.Equal("June close completed", lockEvent.Reason);
            Assert.NotNull(lockEvent.BeforeJson);
            Assert.NotNull(lockEvent.AfterJson);

            var reopenEvent = Assert.Single(
                events,
                entry => entry.EventType == "PERIOD_REOPENED");
            Assert.Equal("Correction approved", reopenEvent.Reason);

            using var lockAfter = JsonDocument.Parse(
                lockEvent.AfterJson
                ?? throw new InvalidOperationException("Lock AfterJson missing."));
            Assert.Equal(
                (byte)AccountingPeriodStatus.Locked,
                lockAfter.RootElement.GetProperty("Status").GetByte());
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task AssertCrossCompanyPeriodRejectedAsync(
        string connectionString,
        long secondCompanyId,
        long firstCompanyFiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        context.AccountingPeriods.Add(new AccountingPeriod
        {
            CompanyId = secondCompanyId,
            FiscalYearId = firstCompanyFiscalYearId,
            PeriodNo = 99,
            Name = "Cross Company",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 1, 31),
            Status = (byte)AccountingPeriodStatus.Open
        });

        await Assert.ThrowsAsync<DbUpdateException>(
            () => context.SaveChangesAsync(cancellationToken));
    }

    private static Company Company(string code, string name) =>
        new()
        {
            Code = code,
            NameEn = name,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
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
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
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
}
