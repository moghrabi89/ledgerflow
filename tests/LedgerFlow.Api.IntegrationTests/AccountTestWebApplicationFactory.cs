using LedgerFlow.Application.Accounting;
using LedgerFlow.Domain.Accounting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public class AccountTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestAccountStore AccountStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountStore>();
            services.AddSingleton<IAccountStore>(AccountStore);
        });
    }
}

public sealed class TestAccountStore : IAccountStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, AccountSnapshot> _accounts;
    private long _nextId = 200;
    private long _rowVersion = 10;
    private int _auditCount;

    public TestAccountStore()
    {
        _accounts = new Dictionary<long, AccountSnapshot>
        {
            [100] = Account(
                100,
                "1000",
                "Assets",
                "الأصول",
                null,
                AccountClass.Asset,
                NormalBalance.Debit,
                isPosting: false),
            [110] = Account(
                110,
                "1110",
                "Cash",
                "النقدية",
                100,
                AccountClass.Asset,
                NormalBalance.Debit,
                isPosting: true,
                isCash: true),
            [120] = Account(
                120,
                "1120",
                "Accounts Receivable",
                "الذمم المدينة",
                100,
                AccountClass.Asset,
                NormalBalance.Debit,
                isPosting: true,
                requiresParty: true,
                partyRole: PartyRoleRequirement.CustomerOrBoth,
                isControl: true,
                controlType: ControlAccountType.AccountsReceivable),
            [300] = Account(
                300,
                "2000",
                "Liabilities",
                "الالتزامات",
                null,
                AccountClass.Liability,
                NormalBalance.Credit,
                isPosting: false),
            [310] = Account(
                310,
                "2110",
                "Accounts Payable",
                "الذمم الدائنة",
                300,
                AccountClass.Liability,
                NormalBalance.Credit,
                isPosting: true,
                requiresParty: true,
                partyRole: PartyRoleRequirement.SupplierOrBoth,
                isControl: true,
                controlType: ControlAccountType.AccountsPayable)
        };
    }

    public int AuditCount
    {
        get
        {
            lock (_gate)
            {
                return _auditCount;
            }
        }
    }

    public Task<PagedResult<AccountSnapshot>> SearchAsync(
        long companyId,
        AccountSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var query = _accounts.Values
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
                var search = criteria.Search!;
                query = query.Where(account =>
                    account.Code.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    account.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (account.NameAr?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            var ordered = query.OrderBy(account => account.Code, StringComparer.Ordinal).ToArray();
            var items = ordered
                .Skip((criteria.Page - 1) * criteria.PageSize)
                .Take(criteria.PageSize)
                .Select(Clone)
                .ToArray();

            return Task.FromResult(new PagedResult<AccountSnapshot>(
                items,
                criteria.Page,
                criteria.PageSize,
                ordered.Length));
        }
    }

    public Task<AccountSnapshot?> GetAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<AccountSnapshot?>(
                _accounts.TryGetValue(accountId, out var account) && account.CompanyId == companyId
                    ? Clone(account)
                    : null);
        }
    }

    public Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<AccountSnapshot>>(
                _accounts.Values
                    .Where(account => account.CompanyId == companyId)
                    .OrderBy(account => account.Code, StringComparer.Ordinal)
                    .Select(Clone)
                    .ToArray());
        }
    }

    public Task<AccountStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_accounts.Values.Any(account =>
                    account.CompanyId == companyId &&
                    string.Equals(account.Code, mutation.Code, StringComparison.Ordinal)))
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.DuplicateCode,
                    null));
            }

            var id = ++_nextId;
            var account = Snapshot(id, companyId, mutation, true, NextRowVersion());
            _accounts[id] = account;
            _auditCount++;

            return Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                Clone(account)));
        }
    }

    public Task<AccountStoreWriteResult> UpdateAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_accounts.TryGetValue(accountId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.NotFound,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            if (_accounts.Values.Any(account =>
                    account.CompanyId == companyId &&
                    account.Id != accountId &&
                    string.Equals(account.Code, mutation.Code, StringComparison.Ordinal)))
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.DuplicateCode,
                    null));
            }

            var updated = Snapshot(
                accountId,
                companyId,
                mutation,
                existing.IsActive,
                NextRowVersion());
            _accounts[accountId] = updated;
            _auditCount++;

            return Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    public Task<AccountStoreWriteResult> SetActiveAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_accounts.TryGetValue(accountId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.NotFound,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new AccountStoreWriteResult(
                    AccountStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = existing with
            {
                IsActive = isActive,
                RowVersion = NextRowVersion()
            };
            _accounts[accountId] = updated;
            _auditCount++;

            return Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    private byte[] NextRowVersion()
    {
        _rowVersion++;
        return BitConverter.GetBytes(_rowVersion);
    }

    private static AccountSnapshot Account(
        long id,
        string code,
        string nameEn,
        string? nameAr,
        long? parentId,
        AccountClass accountClass,
        NormalBalance normalBalance,
        bool isPosting,
        bool requiresParty = false,
        PartyRoleRequirement partyRole = PartyRoleRequirement.None,
        bool isCash = false,
        bool isBank = false,
        bool isControl = false,
        ControlAccountType controlType = ControlAccountType.None) =>
        new(
            id,
            1,
            code,
            nameEn,
            nameAr,
            parentId,
            accountClass,
            normalBalance,
            isPosting,
            true,
            requiresParty,
            partyRole,
            isCash,
            isBank,
            isControl,
            controlType,
            BitConverter.GetBytes(id));

    private static AccountSnapshot Snapshot(
        long id,
        long companyId,
        AccountMutation mutation,
        bool isActive,
        byte[] rowVersion) =>
        new(
            id,
            companyId,
            mutation.Code,
            mutation.NameEn,
            mutation.NameAr,
            mutation.ParentAccountId,
            mutation.AccountClass,
            mutation.NormalBalance,
            mutation.IsPostingAccount,
            isActive,
            mutation.RequiresParty,
            mutation.PartyRoleRequirement,
            mutation.IsCashAccount,
            mutation.IsBankAccount,
            mutation.IsControlAccount,
            mutation.ControlAccountType,
            rowVersion);

    private static AccountSnapshot Clone(AccountSnapshot account) =>
        account with { RowVersion = account.RowVersion.ToArray() };
}
