using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Application.Tests;

public sealed class AccountMasterServiceTests
{
    [Fact]
    public async Task PostingAccountCannotReceiveAChild()
    {
        var store = new RecordingAccountStore();
        var service = new AccountMasterService(store);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.AccountsCreate),
            NewAccount(parentAccountId: 3),
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("posting account cannot have child", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, store.CreateCalls);
    }

    [Fact]
    public async Task MovingAccountUnderItsDescendantIsRejectedAsCycle()
    {
        var store = new RecordingAccountStore();
        var service = new AccountMasterService(store);
        var root = await store.GetAsync(1, 1, TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("Root account missing.");

        var result = await service.UpdateAsync(
            Actor(PermissionKeys.AccountsEdit),
            root.Id,
            Update(root, parentAccountId: 2),
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("cycle", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, store.UpdateCalls);
    }

    [Fact]
    public async Task AccountWithChildrenCannotBecomePostingAccount()
    {
        var store = new RecordingAccountStore();
        var service = new AccountMasterService(store);
        var root = await store.GetAsync(1, 1, TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("Root account missing.");

        var result = await service.UpdateAsync(
            Actor(PermissionKeys.AccountsEdit),
            root.Id,
            Update(root, isPostingAccount: true),
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("child accounts", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, store.UpdateCalls);
    }

    [Fact]
    public async Task TreeBuildsDeterministicallyFromHierarchy()
    {
        var store = new RecordingAccountStore();
        var service = new AccountMasterService(store);

        var result = await service.GetTreeAsync(
            Actor(PermissionKeys.AccountsView),
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountOperationStatus.Success, result.Status);
        var roots = result.Value ?? throw new InvalidOperationException("Tree result missing.");
        var root = Assert.Single(roots);
        Assert.Equal(1, root.Account.Id);
        Assert.Equal(new long[] { 2, 3 }, root.Children.Select(child => child.Account.Id).ToArray());
    }

    [Fact]
    public async Task ApplicationBoundaryEnforcesPermissionsIndependentlyOfApi()
    {
        var store = new RecordingAccountStore();
        var service = new AccountMasterService(store);

        var read = await service.GetTreeAsync(
            Actor(),
            TestContext.Current.CancellationToken);
        var write = await service.CreateAsync(
            Actor(PermissionKeys.AccountsView),
            NewAccount(parentAccountId: 1),
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountOperationStatus.Forbidden, read.Status);
        Assert.Equal(AccountOperationStatus.Forbidden, write.Status);
        Assert.Equal(0, store.CreateCalls);
    }

    private static AccountActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("c1b489cc-948f-4650-b083-4f3ff61213a1"),
            new DateTime(2026, 12, 6, 13, 0, 0, DateTimeKind.Utc));

    private static CreateAccountCommand NewAccount(long? parentAccountId) =>
        new(
            "1200",
            "Test Account",
            "حساب اختبار",
            parentAccountId,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            false,
            PartyRoleRequirement.None,
            false,
            false,
            false,
            ControlAccountType.None);

    private static UpdateAccountCommand Update(
        AccountSnapshot account,
        long? parentAccountId = null,
        bool? isPostingAccount = null) =>
        new(
            account.Code,
            account.NameEn,
            account.NameAr,
            parentAccountId ?? account.ParentAccountId,
            account.AccountClass,
            account.NormalBalance,
            isPostingAccount ?? account.IsPostingAccount,
            account.RequiresParty,
            account.PartyRoleRequirement,
            account.IsCashAccount,
            account.IsBankAccount,
            account.IsControlAccount,
            account.ControlAccountType,
            account.RowVersion);

    private sealed class RecordingAccountStore : IAccountStore
    {
        private readonly IReadOnlyList<AccountSnapshot> _accounts =
        [
            Account(1, "1000", null, false),
            Account(2, "1100", 1, false),
            Account(3, "1200", 1, true)
        ];

        public int CreateCalls { get; private set; }

        public int UpdateCalls { get; private set; }

        public Task<PagedResult<AccountSnapshot>> SearchAsync(
            long companyId,
            AccountSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<AccountSnapshot>(
                _accounts,
                criteria.Page,
                criteria.PageSize,
                _accounts.Count));

        public Task<AccountSnapshot?> GetAsync(
            long companyId,
            long accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountSnapshot?>(
                _accounts.SingleOrDefault(account => account.CompanyId == companyId && account.Id == accountId));

        public Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountSnapshot>>(
                _accounts.Where(account => account.CompanyId == companyId).ToArray());

        public Task<AccountStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            AccountMutation mutation,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            return Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                null));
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
            UpdateCalls++;
            return Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                null));
        }

        public Task<AccountStoreWriteResult> SetActiveAsync(
            long companyId,
            long accountId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AccountStoreWriteResult(
                AccountStoreWriteStatus.Success,
                null));

        private static AccountSnapshot Account(
            long id,
            string code,
            long? parentId,
            bool isPosting) =>
            new(
                id,
                1,
                code,
                $"Account {code}",
                $"حساب {code}",
                parentId,
                AccountClass.Asset,
                NormalBalance.Debit,
                isPosting,
                true,
                false,
                PartyRoleRequirement.None,
                false,
                false,
                false,
                ControlAccountType.None,
                BitConverter.GetBytes(id));
    }
}
