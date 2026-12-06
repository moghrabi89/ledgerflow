using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class JournalStoreTests
{
    [Fact]
    public async Task ManualJournalPostingCommitsNumberAuditAndCommandAtomically()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalPost_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);

            var draftResult = await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken);
            var draft = Required(draftResult);

            Assert.Null(draft.JournalNo);
            Assert.Equal(JournalStatus.Draft, draft.Status);

            var commandId = Guid.Parse("aa84164c-b2d1-48f6-ad8f-e5f4228b1860");
            var postResult = await service.PostAsync(
                actor,
                draft.Id,
                commandId,
                draft.RowVersion,
                cancellationToken);
            var posted = Required(postResult);

            Assert.Equal(JournalStatus.Posted, posted.Status);
            Assert.Equal("JV-2026-000001", posted.JournalNo);
            Assert.Equal(100.000m, posted.TotalDebit);
            Assert.Equal(100.000m, posted.TotalCredit);
            Assert.Equal(seed.UserId, posted.PostedByUserId);
            Assert.NotNull(posted.PostedAtUtc);

            await using var verification = CreateContext(connectionString);
            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 1,
                    cancellationToken);
            Assert.Equal("JV-2026-", sequence.Prefix);
            Assert.Equal(2, sequence.NextValue);
            Assert.Equal(6, sequence.Padding);

            var command = await verification.CommandExecutions
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.CommandId == commandId,
                    cancellationToken);
            Assert.Equal(1, command.Status);
            Assert.Equal("PostManualJournal", command.CommandType);
            Assert.Equal(posted.Id, command.TargetEntityId);
            Assert.NotNull(command.CompletedAtUtc);
            Assert.Contains(
                "JV-2026-000001",
                command.ResultPayloadJson ?? string.Empty,
                StringComparison.Ordinal);

            var postedAudit = await verification.AuditEvents
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityType == "JournalEntry" &&
                        item.EntityId == posted.Id &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken);
            Assert.Equal("JV-2026-000001", postedAudit.DocumentNo);
            Assert.Equal(actor.CorrelationId, postedAudit.CorrelationId);

            var lines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.CompanyId == seed.CompanyId && line.JournalEntryId == posted.Id)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, lines.Length);
            Assert.Equal(
                0.000m,
                lines.Sum(line => line.Debit - line.Credit));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task LockedPeriodPostingRollsBackWithoutConsumingSequenceOrCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalLocked_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods.SingleAsync(
                    item => item.Id == seed.PeriodId,
                    cancellationToken);
                period.Status = 2;
                period.LockedAtUtc = actor.OccurredAtUtc.AddMinutes(1);
                period.LockedByUserId = seed.UserId;
                period.LockReason = "Integration test lock";
                await context.SaveChangesAsync(cancellationToken);
            }

            var commandId = Guid.Parse("803a07ad-e2f9-4993-9ebc-e96ca470c725");
            var storeResult = await new EfJournalStore(connectionString).PostDraftAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(2),
                draft.RowVersion,
                cancellationToken);

            Assert.Equal(JournalPostStoreStatus.PeriodLocked, storeResult.Status);
            Assert.Contains(
                storeResult.Issues,
                issue => issue.Code == JournalIssueCodes.PeriodLocked);

            await using var verification = CreateContext(connectionString);
            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)JournalStatus.Draft, journal.Status);
            Assert.Null(journal.JournalNo);
            Assert.Null(journal.PostedAtUtc);
            Assert.Equal(
                0,
                await verification.DocumentSequences.CountAsync(cancellationToken));
            Assert.Equal(
                0,
                await verification.CommandExecutions.CountAsync(
                    item => item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.EntityId == draft.Id &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostingRevalidatesAccountStateInsidePersistenceBoundary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalAccount_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            await using (var context = CreateContext(connectionString))
            {
                var account = await context.Accounts.SingleAsync(
                    item => item.Id == seed.DebitAccountId,
                    cancellationToken);
                account.IsActive = false;
                account.UpdatedByUserId = seed.UserId;
                account.UpdatedAtUtc = actor.OccurredAtUtc.AddMinutes(1);
                await context.SaveChangesAsync(cancellationToken);
            }

            var commandId = Guid.Parse("73d9a323-f83b-44b1-a73c-23f2661a0094");
            var storeResult = await new EfJournalStore(connectionString).PostDraftAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(2),
                draft.RowVersion,
                cancellationToken);

            Assert.Equal(JournalPostStoreStatus.ValidationFailed, storeResult.Status);
            Assert.Contains(
                storeResult.Issues,
                issue =>
                    issue.Code == JournalIssueCodes.AccountInactive &&
                    issue.LineNo == 1);

            await using var verification = CreateContext(connectionString);
            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)JournalStatus.Draft, journal.Status);
            Assert.Null(journal.JournalNo);
            Assert.Equal(0, await verification.DocumentSequences.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.CommandExecutions.CountAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostedLedgerProjectionBalancesAndExcludesDraftJournals()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalProjection_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);

            var draftOnly = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var toPost = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            var posted = Required(await service.PostAsync(
                actor,
                toPost.Id,
                Guid.Parse("2a14daab-5d2d-44aa-a5d1-c86010b1bbd0"),
                toPost.RowVersion,
                cancellationToken));

            Assert.Equal(JournalStatus.Draft, draftOnly.Status);
            Assert.Equal(JournalStatus.Posted, posted.Status);

            await using var verification = CreateContext(connectionString);

            var allJournalLineCount = await verification.JournalEntryLines
                .AsNoTracking()
                .CountAsync(
                    line => line.CompanyId == seed.CompanyId,
                    cancellationToken);

            var postedLines = await (
                from line in verification.JournalEntryLines.AsNoTracking()
                join journal in verification.JournalEntries.AsNoTracking()
                    on line.JournalEntryId equals journal.Id
                where
                    line.CompanyId == seed.CompanyId &&
                    journal.CompanyId == seed.CompanyId &&
                    journal.Status == (byte)JournalStatus.Posted
                select new
                {
                    line.JournalEntryId,
                    line.Debit,
                    line.Credit
                })
                .ToArrayAsync(cancellationToken);

            Assert.Equal(4, allJournalLineCount);
            Assert.Equal(2, postedLines.Length);
            Assert.DoesNotContain(
                postedLines,
                line => line.JournalEntryId == draftOnly.Id);
            Assert.All(
                postedLines,
                line => Assert.Equal(posted.Id, line.JournalEntryId));

            var totalDebit = postedLines.Sum(line => line.Debit);
            var totalCredit = postedLines.Sum(line => line.Credit);

            Assert.Equal(100.000m, totalDebit);
            Assert.Equal(100.000m, totalCredit);
            Assert.Equal(0.000m, totalDebit - totalCredit);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static JournalService CreateService(string connectionString) =>
        new(
            new EfJournalStore(connectionString),
            new EfAccountStore(connectionString),
            new EfPartyStore(connectionString),
            new FiscalPeriodService(new EfFiscalPeriodStore(connectionString)));

    private static JournalActor Actor(long companyId, long userId) =>
        new(
            companyId,
            userId,
            new HashSet<string>(
                [
                    PermissionKeys.JournalView,
                    PermissionKeys.JournalCreate,
                    PermissionKeys.JournalEditDraft,
                    PermissionKeys.JournalPost
                ],
                StringComparer.Ordinal),
            Guid.Parse("30bdb2a1-0145-4655-977b-322592ee28f5"),
            new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Utc));

    private static CreateJournalDraftCommand DraftCommand(SeedState seed) =>
        new(
            JournalType.General,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            "ADJ-1206",
            "Integration journal",
            [
                new JournalLineCommand(
                    1,
                    seed.DebitAccountId,
                    null,
                    100.000m,
                    0m,
                    "Expense accrual",
                    null),
                new JournalLineCommand(
                    2,
                    seed.CreditAccountId,
                    null,
                    0m,
                    100.000m,
                    "Accrued liability",
                    null)
            ]);

    private static JournalSnapshot Required(JournalResult<JournalSnapshot> result)
    {
        Assert.Equal(JournalOperationStatus.Success, result.Status);
        return result.Value
               ?? throw new InvalidOperationException("Journal result did not contain a Journal.");
    }

    private static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "JRNLTEST",
            NameEn = "Journal Test Company",
            NameAr = "شركة اختبار القيود",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "journal-user",
            DisplayName = "Journal User",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        var fiscalYear = new FiscalYear
        {
            CompanyId = company.Id,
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
            CompanyId = company.Id,
            FiscalYearId = fiscalYear.Id,
            PeriodNo = 12,
            Name = "December 2026",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0
        };
        context.AccountingPeriods.Add(period);

        var debitAccount = new Account
        {
            CompanyId = company.Id,
            Code = "5100",
            NameEn = "Accrual Expense",
            NameAr = "مصروف مستحق",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var creditAccount = new Account
        {
            CompanyId = company.Id,
            Code = "2200",
            NameEn = "Accrued Liability",
            NameAr = "التزامات مستحقة",
            AccountClass = (byte)AccountClass.Liability,
            NormalBalance = "C",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Accounts.AddRange(debitAccount, creditAccount);
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            debitAccount.Id,
            creditAccount.Id);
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

    private sealed record SeedState(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long DebitAccountId,
        long CreditAccountId);
}
