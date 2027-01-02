using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class AccountStoreTests
{
    private static readonly string[] ExpectedAccountLifecycleEvents =
    [
        "ACCOUNT_CREATED",
        "ACCOUNT_CHANGED",
        "ACCOUNT_DEACTIVATED",
        "ACCOUNT_REACTIVATED"
    ];

    [Fact]
    public async Task AccountLifecyclePersistsBilingualDataConcurrencyAuditAndHistoryProtection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAccounts_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "ACCTEST",
                    NameEn = "Account Test Company",
                    NameAr = "شركة اختبار الحسابات",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "account-admin",
                    DisplayName = "Account Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfAccountStore(connectionString);
            var now = new DateTime(2026, 12, 6, 13, 30, 0, DateTimeKind.Utc);

            var rootResult = await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now,
                Mutation(
                    "1000",
                    "Assets",
                    "الأصول",
                    null,
                    isPosting: false),
                cancellationToken);
            var root = Required(rootResult);

            var childResult = await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(1),
                Mutation(
                    "1110",
                    "Main Bank",
                    "البنك الرئيسي",
                    root.Id,
                    isPosting: true,
                    isBank: true),
                cancellationToken);
            var child = Required(childResult);

            var duplicate = await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(2),
                Mutation(
                    "1110",
                    "Duplicate",
                    "مكرر",
                    root.Id,
                    isPosting: true),
                cancellationToken);
            Assert.Equal(AccountStoreWriteStatus.DuplicateCode, duplicate.Status);

            var updatedResult = await store.UpdateAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(3),
                Mutation(
                    child.Code,
                    "Main Bank Updated",
                    "البنك الرئيسي المحدث",
                    root.Id,
                    isPosting: true,
                    isBank: true),
                child.RowVersion,
                cancellationToken);
            var updated = Required(updatedResult);
            Assert.NotEqual(
                Convert.ToHexString(child.RowVersion),
                Convert.ToHexString(updated.RowVersion));

            var stale = await store.UpdateAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(4),
                Mutation(
                    child.Code,
                    "Stale Update",
                    "تحديث قديم",
                    root.Id,
                    isPosting: true),
                child.RowVersion,
                cancellationToken);
            Assert.Equal(AccountStoreWriteStatus.ConcurrencyConflict, stale.Status);

            var deactivated = Required(await store.SetActiveAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(5),
                false,
                updated.RowVersion,
                cancellationToken));
            Assert.False(deactivated.IsActive);

            var reactivated = Required(await store.SetActiveAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(6),
                true,
                deactivated.RowVersion,
                cancellationToken));
            Assert.True(reactivated.IsActive);

            var search = await store.SearchAsync(
                companyId,
                new AccountSearchCriteria("البنك", true, true, 1, 100),
                cancellationToken);
            var found = Assert.Single(search.Items);
            Assert.Equal(child.Id, found.Id);
            Assert.Equal("البنك الرئيسي المحدث", found.NameAr);

            var normalizedArabicSearch = await store.SearchAsync(
                companyId,
                new AccountSearchCriteria("الاصول", false, true, 1, 100),
                cancellationToken);
            var normalizedArabicAccount = Assert.Single(normalizedArabicSearch.Items);
            Assert.Equal(root.Id, normalizedArabicAccount.Id);
            Assert.Equal("الأصول", normalizedArabicAccount.NameAr);

            await SeedJournalHistoryAsync(
                connectionString,
                companyId,
                userId,
                child.Id,
                cancellationToken);

            var classChangeAttempt = await store.UpdateAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(7),
                Mutation("1110", "Main Bank Updated", "البنك الرئيسي المحدث", root.Id, true, isBank: true) with
                {
                    AccountClass = AccountClass.Liability
                },
                reactivated.RowVersion,
                cancellationToken);
            Assert.Equal(AccountStoreWriteStatus.ImmutableClassificationConflict, classChangeAttempt.Status);

            var normalBalanceChangeAttempt = await store.UpdateAsync(
                companyId,
                child.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(8),
                Mutation("1110", "Main Bank Updated", "البنك الرئيسي المحدث", root.Id, true, isBank: true) with
                {
                    NormalBalance = NormalBalance.Credit
                },
                reactivated.RowVersion,
                cancellationToken);
            Assert.Equal(AccountStoreWriteStatus.ImmutableClassificationConflict, normalBalanceChangeAttempt.Status);

            await using (var context = CreateContext(connectionString))
            {
                var accountWithHistory = await context.Accounts.SingleAsync(
                    account => account.Id == child.Id,
                    cancellationToken);
                context.Accounts.Remove(accountWithHistory);
                await Assert.ThrowsAsync<DbUpdateException>(
                    () => context.SaveChangesAsync(cancellationToken));
            }

            await using (var verification = CreateContext(connectionString))
            {
                var events = await verification.AuditEvents
                    .AsNoTracking()
                    .Where(entry =>
                        entry.CompanyId == companyId &&
                        entry.EntityType == "Account" &&
                        entry.EntityId == child.Id)
                    .OrderBy(entry => entry.OccurredAtUtc)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(
                    ExpectedAccountLifecycleEvents,
                    events.Select(entry => entry.EventType).ToArray());
                Assert.All(events, entry => Assert.Equal(userId, entry.UserId.GetValueOrDefault()));
                var beforeJson = events[1].BeforeJson
                    ?? throw new InvalidOperationException("Account audit BeforeJson was not captured.");
                var afterJson = events[1].AfterJson
                    ?? throw new InvalidOperationException("Account audit AfterJson was not captured.");
                using var beforeDocument = JsonDocument.Parse(beforeJson);
                using var afterDocument = JsonDocument.Parse(afterJson);
                Assert.Equal(
                    "البنك الرئيسي",
                    beforeDocument.RootElement.GetProperty("NameAr").GetString());
                Assert.Equal(
                    "البنك الرئيسي المحدث",
                    afterDocument.RootElement.GetProperty("NameAr").GetString());
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static AccountSnapshot Required(AccountStoreWriteResult result)
    {
        Assert.Equal(AccountStoreWriteStatus.Success, result.Status);
        return result.Account
               ?? throw new InvalidOperationException("Account store result did not contain an account.");
    }

    private static AccountMutation Mutation(
        string code,
        string nameEn,
        string? nameAr,
        long? parentId,
        bool isPosting,
        bool isBank = false) =>
        new(
            code,
            nameEn,
            nameAr,
            parentId,
            AccountClass.Asset,
            NormalBalance.Debit,
            isPosting,
            false,
            PartyRoleRequirement.None,
            false,
            isBank,
            false,
            ControlAccountType.None);

    private static async Task SeedJournalHistoryAsync(
        string connectionString,
        long companyId,
        long userId,
        long accountId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);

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
        await context.SaveChangesAsync(cancellationToken);

        var period = new AccountingPeriod
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYear.Id,
            PeriodNo = 12,
            Name = "December 2026",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0
        };
        context.AccountingPeriods.Add(period);
        await context.SaveChangesAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = "JV-2026-000001",
            JournalType = 1,
            DocumentDate = new DateOnly(2026, 12, 6),
            PostingDate = new DateOnly(2026, 12, 6),
            FiscalYearId = fiscalYear.Id,
            AccountingPeriodId = period.Id,
            Description = "Account history protection probe",
            Status = 0,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = now
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = accountId,
                Debit = 1.000m,
                Credit = 0m,
                CreatedAtUtc = now
            },
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = accountId,
                Debit = 0m,
                Credit = 1.000m,
                CreatedAtUtc = now
            });
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = 1;
        journal.TotalDebit = 1.000m;
        journal.TotalCredit = 1.000m;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = now;
        await context.SaveChangesAsync(cancellationToken);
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
