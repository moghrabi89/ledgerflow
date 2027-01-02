using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Localization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Accounting;

public sealed class EfAccountStore(string? connectionString) : IAccountStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<PagedResult<AccountSnapshot>> SearchAsync(
        long companyId,
        AccountSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var query = context.Accounts
            .AsNoTracking()
            .TagWith("LedgerFlow.Accounting.SearchAccounts")
            .Where(account => account.CompanyId == companyId);

        if (criteria.ActiveOnly)
        {
            query = query.Where(account => account.IsActive);
        }

        if (criteria.PostingOnly)
        {
            query = query.Where(account => account.IsPostingAccount);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Search))
        {
            var search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search)!;
            if (ArabicSearchNormalizer.ContainsArabic(search))
            {
                query = query.Where(account =>
                    account.Code.Contains(search) ||
                    EF.Functions.Collate(
                        account.NameEn,
                        DatabaseTextSemantics.SearchTextCollation).Contains(search) ||
                    (account.NameAr != null &&
                     EF.Functions.Collate(
                        account.NameAr!
                        .Replace("أ", "ا")
                        .Replace("إ", "ا")
                        .Replace("آ", "ا")
                        .Replace("ٱ", "ا")
                        .Replace("ى", "ي")
                        .Replace("ؤ", "و")
                        .Replace("ئ", "ي")
                        .Replace("ک", "ك")
                        .Replace("ی", "ي")
                        .Replace("ـ", ""),
                        DatabaseTextSemantics.SearchTextCollation).Contains(search)));
            }
            else
            {
                query = query.Where(account =>
                    account.Code.Contains(search) ||
                    account.NameEn.Contains(search) ||
                    (account.NameAr != null && account.NameAr.Contains(search)));
            }
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var entities = await query
            .OrderBy(account => account.Code)
            .ThenBy(account => account.Id)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToArrayAsync(cancellationToken);

        return new PagedResult<AccountSnapshot>(
            entities.Select(ToSnapshot).ToArray(),
            criteria.Page,
            criteria.PageSize,
            totalCount);
    }

    public async Task<AccountSnapshot?> GetAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var account = await context.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.Id == accountId,
                cancellationToken);

        return account is null ? null : ToSnapshot(account);
    }

    public async Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var accounts = await context.Accounts
            .AsNoTracking()
            .Where(account => account.CompanyId == companyId)
            .OrderBy(account => account.Code)
            .ThenBy(account => account.Id)
            .ToArrayAsync(cancellationToken);

        return accounts.Select(ToSnapshot).ToArray();
    }

    public async Task<AccountStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var account = new Account
        {
            CompanyId = companyId,
            Code = mutation.Code,
            NameEn = mutation.NameEn,
            NameAr = mutation.NameAr,
            ParentAccountId = mutation.ParentAccountId,
            AccountClass = (byte)mutation.AccountClass,
            NormalBalance = ToPersistence(mutation.NormalBalance),
            IsPostingAccount = mutation.IsPostingAccount,
            IsActive = true,
            RequiresParty = mutation.RequiresParty,
            PartyRoleRequirement = (byte)mutation.PartyRoleRequirement,
            IsCashAccount = mutation.IsCashAccount,
            IsBankAccount = mutation.IsBankAccount,
            IsControlAccount = mutation.IsControlAccount,
            ControlAccountType = (byte)mutation.ControlAccountType,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.Accounts.Add(account);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.DuplicateCode, null);
        }

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "ACCOUNT_CREATED",
            account.Id,
            null,
            AuditState(account)));

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new AccountStoreWriteResult(AccountStoreWriteStatus.Success, ToSnapshot(account));
    }

    public async Task<AccountStoreWriteResult> UpdateAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();

        var account = await context.Accounts.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == accountId,
            cancellationToken);

        if (account is null)
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.NotFound, null);
        }

        var targetNormalBalance = ToPersistence(mutation.NormalBalance);
        if ((account.AccountClass != (byte)mutation.AccountClass ||
             !string.Equals(account.NormalBalance, targetNormalBalance, StringComparison.Ordinal)) &&
            await context.JournalEntryLines.AnyAsync(
                l => l.CompanyId == companyId && l.AccountId == accountId,
                cancellationToken))
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.ImmutableClassificationConflict, null);
        }

        var before = AuditState(account);
        context.Entry(account).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;

        account.Code = mutation.Code;
        account.NameEn = mutation.NameEn;
        account.NameAr = mutation.NameAr;
        account.ParentAccountId = mutation.ParentAccountId;
        account.AccountClass = (byte)mutation.AccountClass;
        account.NormalBalance = ToPersistence(mutation.NormalBalance);
        account.IsPostingAccount = mutation.IsPostingAccount;
        account.RequiresParty = mutation.RequiresParty;
        account.PartyRoleRequirement = (byte)mutation.PartyRoleRequirement;
        account.IsCashAccount = mutation.IsCashAccount;
        account.IsBankAccount = mutation.IsBankAccount;
        account.IsControlAccount = mutation.IsControlAccount;
        account.ControlAccountType = (byte)mutation.ControlAccountType;
        account.UpdatedByUserId = userId;
        account.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "ACCOUNT_CHANGED",
            account.Id,
            before,
            AuditState(account)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.DuplicateCode, null);
        }

        return new AccountStoreWriteResult(AccountStoreWriteStatus.Success, ToSnapshot(account));
    }

    public async Task<AccountStoreWriteResult> SetActiveAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();

        var account = await context.Accounts.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == accountId,
            cancellationToken);

        if (account is null)
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.NotFound, null);
        }

        var before = AuditState(account);
        context.Entry(account).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;

        account.IsActive = isActive;
        account.UpdatedByUserId = userId;
        account.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            isActive ? "ACCOUNT_REACTIVATED" : "ACCOUNT_DEACTIVATED",
            account.Id,
            before,
            AuditState(account)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new AccountStoreWriteResult(AccountStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new AccountStoreWriteResult(AccountStoreWriteStatus.Success, ToSnapshot(account));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for account access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static AccountSnapshot ToSnapshot(Account account) =>
        new(
            account.Id,
            account.CompanyId,
            account.Code,
            account.NameEn,
            account.NameAr,
            account.ParentAccountId,
            (AccountClass)account.AccountClass,
            FromPersistence(account.NormalBalance),
            account.IsPostingAccount,
            account.IsActive,
            account.RequiresParty,
            (PartyRoleRequirement)account.PartyRoleRequirement,
            account.IsCashAccount,
            account.IsBankAccount,
            account.IsControlAccount,
            (ControlAccountType)account.ControlAccountType,
            account.RowVersion.ToArray());

    private static string ToPersistence(NormalBalance normalBalance) =>
        normalBalance switch
        {
            NormalBalance.Debit => "D",
            NormalBalance.Credit => "C",
            _ => throw new ArgumentOutOfRangeException(nameof(normalBalance))
        };

    private static NormalBalance FromPersistence(string normalBalance) =>
        normalBalance switch
        {
            "D" => NormalBalance.Debit,
            "C" => NormalBalance.Credit,
            _ => throw new InvalidOperationException("Stored account normal balance is invalid.")
        };

    private static AuditEvent NewAudit(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        string eventType,
        long accountId,
        AccountAuditState? before,
        AccountAuditState after) =>
        new()
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = "Account",
            EntityId = accountId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static AccountAuditState AuditState(Account account) =>
        new(
            account.Code,
            account.NameEn,
            account.NameAr,
            account.ParentAccountId,
            account.AccountClass,
            account.NormalBalance,
            account.IsPostingAccount,
            account.IsActive,
            account.RequiresParty,
            account.PartyRoleRequirement,
            account.IsCashAccount,
            account.IsBankAccount,
            account.IsControlAccount,
            account.ControlAccountType);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record AccountAuditState(
        string Code,
        string NameEn,
        string? NameAr,
        long? ParentAccountId,
        byte AccountClass,
        string NormalBalance,
        bool IsPostingAccount,
        bool IsActive,
        bool RequiresParty,
        byte PartyRoleRequirement,
        bool IsCashAccount,
        bool IsBankAccount,
        bool IsControlAccount,
        byte ControlAccountType);
}
