using LedgerFlow.Application.Localization;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Application.Accounting;

public sealed record AccountSnapshot(
    long Id,
    long CompanyId,
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    AccountClass AccountClass,
    NormalBalance NormalBalance,
    bool IsPostingAccount,
    bool IsActive,
    bool RequiresParty,
    PartyRoleRequirement PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    ControlAccountType ControlAccountType,
    byte[] RowVersion);

public sealed record AccountTreeNode(
    AccountSnapshot Account,
    IReadOnlyList<AccountTreeNode> Children);

public sealed record AccountSearchCriteria(
    string? Search,
    bool PostingOnly,
    bool ActiveOnly,
    int Page,
    int PageSize);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record AccountActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record CreateAccountCommand(
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    AccountClass AccountClass,
    NormalBalance NormalBalance,
    bool IsPostingAccount,
    bool RequiresParty,
    PartyRoleRequirement PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    ControlAccountType ControlAccountType);

public sealed record UpdateAccountCommand(
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    AccountClass AccountClass,
    NormalBalance NormalBalance,
    bool IsPostingAccount,
    bool RequiresParty,
    PartyRoleRequirement PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    ControlAccountType ControlAccountType,
    byte[] RowVersion);

public sealed record AccountMutation(
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    AccountClass AccountClass,
    NormalBalance NormalBalance,
    bool IsPostingAccount,
    bool RequiresParty,
    PartyRoleRequirement PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    ControlAccountType ControlAccountType);

public enum AccountStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    DuplicateCode = 2,
    ConcurrencyConflict = 3,
    ImmutableClassificationConflict = 4
}

public sealed record AccountStoreWriteResult(
    AccountStoreWriteStatus Status,
    AccountSnapshot? Account);

public interface IAccountStore
{
    Task<PagedResult<AccountSnapshot>> SearchAsync(
        long companyId,
        AccountSearchCriteria criteria,
        CancellationToken cancellationToken);

    Task<AccountSnapshot?> GetAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<AccountStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        CancellationToken cancellationToken);

    Task<AccountStoreWriteResult> UpdateAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        AccountMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<AccountStoreWriteResult> SetActiveAsync(
        long companyId,
        long accountId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum AccountOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    ConcurrencyConflict = 4,
    Conflict = 5,
    IntegrityFault = 6
}

public sealed record AccountReadResult<T>(
    AccountOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed record AccountWriteResult(
    AccountOperationStatus Status,
    AccountSnapshot? Account,
    IReadOnlyList<string> Errors);

public sealed class AccountMasterService(IAccountStore store)
{
    public async Task<AccountReadResult<PagedResult<AccountSnapshot>>> SearchAsync(
        AccountActor actor,
        AccountSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!HasPermission(actor, PermissionKeys.AccountsView))
        {
            return Forbidden<PagedResult<AccountSnapshot>>();
        }

        var errors = ValidateSearch(criteria);
        if (errors.Count > 0)
        {
            return Invalid<PagedResult<AccountSnapshot>>(errors);
        }

        var normalized = criteria with { Search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search) };
        var result = await store.SearchAsync(actor.CompanyId, normalized, cancellationToken);
        return Success(result);
    }

    public async Task<AccountReadResult<AccountSnapshot>> GetAsync(
        AccountActor actor,
        long accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.AccountsView))
        {
            return Forbidden<AccountSnapshot>();
        }

        var account = await store.GetAsync(actor.CompanyId, accountId, cancellationToken);
        return account is null
            ? new AccountReadResult<AccountSnapshot>(AccountOperationStatus.NotFound, null, [])
            : Success(account);
    }

    public async Task<AccountReadResult<IReadOnlyList<AccountTreeNode>>> GetTreeAsync(
        AccountActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.AccountsView))
        {
            return Forbidden<IReadOnlyList<AccountTreeNode>>();
        }

        var accounts = await store.ListAllAsync(actor.CompanyId, cancellationToken);
        return TryBuildTree(accounts, out var roots)
            ? Success<IReadOnlyList<AccountTreeNode>>(roots)
            : new AccountReadResult<IReadOnlyList<AccountTreeNode>>(
                AccountOperationStatus.IntegrityFault,
                null,
                ["The account hierarchy contains a cycle or an unresolved parent."]);
    }

    public async Task<AccountWriteResult> CreateAsync(
        AccountActor actor,
        CreateAccountCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.AccountsCreate))
        {
            return ForbiddenWrite();
        }

        var definition = Definition(command);
        var errors = AccountMasterRules.Validate(definition).ToList();
        var accounts = await store.ListAllAsync(actor.CompanyId, cancellationToken);
        ValidateHierarchyForCreate(definition, accounts, errors);

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        var result = await store.CreateAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            cancellationToken);

        return MapWriteResult(result);
    }

    public async Task<AccountWriteResult> UpdateAsync(
        AccountActor actor,
        long accountId,
        UpdateAccountCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.AccountsEdit))
        {
            return ForbiddenWrite();
        }

        if (command.RowVersion is not { Length: 8 })
        {
            return InvalidWrite(["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var existing = await store.GetAsync(actor.CompanyId, accountId, cancellationToken);
        if (existing is null)
        {
            return new AccountWriteResult(AccountOperationStatus.NotFound, null, []);
        }

        var definition = Definition(command);
        var errors = AccountMasterRules.Validate(definition).ToList();
        var accounts = await store.ListAllAsync(actor.CompanyId, cancellationToken);
        ValidateHierarchyForUpdate(accountId, definition, accounts, errors);

        if (errors.Count > 0)
        {
            return InvalidWrite(errors);
        }

        var result = await store.UpdateAsync(
            actor.CompanyId,
            accountId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            command.RowVersion,
            cancellationToken);

        return MapWriteResult(result);
    }

    public Task<AccountWriteResult> DeactivateAsync(
        AccountActor actor,
        long accountId,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, accountId, false, cancellationToken);

    public Task<AccountWriteResult> ReactivateAsync(
        AccountActor actor,
        long accountId,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, accountId, true, cancellationToken);

    private async Task<AccountWriteResult> SetActiveAsync(
        AccountActor actor,
        long accountId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.AccountsEdit))
        {
            return ForbiddenWrite();
        }

        var existing = await store.GetAsync(actor.CompanyId, accountId, cancellationToken);
        if (existing is null)
        {
            return new AccountWriteResult(AccountOperationStatus.NotFound, null, []);
        }

        if (existing.IsActive == isActive)
        {
            return new AccountWriteResult(AccountOperationStatus.Success, existing, []);
        }

        var result = await store.SetActiveAsync(
            actor.CompanyId,
            accountId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            isActive,
            existing.RowVersion,
            cancellationToken);

        return MapWriteResult(result);
    }

    private static bool HasPermission(AccountActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static List<string> ValidateSearch(AccountSearchCriteria criteria)
    {
        var errors = new List<string>();

        if (criteria.Page < 1)
        {
            errors.Add("Page must be at least 1.");
        }

        if (criteria.PageSize is < 1 or > 500)
        {
            errors.Add("PageSize must be between 1 and 500.");
        }

        if (criteria.Search?.Trim().Length > 200)
        {
            errors.Add("Search must not exceed 200 characters.");
        }

        return errors;
    }

    private static void ValidateHierarchyForCreate(
        AccountDefinition definition,
        IReadOnlyList<AccountSnapshot> accounts,
        List<string> errors)
    {
        if (definition.ParentAccountId is not { } parentId)
        {
            return;
        }

        var parent = accounts.SingleOrDefault(account => account.Id == parentId);
        if (parent is null)
        {
            errors.Add("ParentAccountId does not reference an account in the authenticated company.");
        }
        else if (parent.IsPostingAccount)
        {
            errors.Add("A posting account cannot have child accounts.");
        }
    }

    private static void ValidateHierarchyForUpdate(
        long accountId,
        AccountDefinition definition,
        IReadOnlyList<AccountSnapshot> accounts,
        List<string> errors)
    {
        if (definition.IsPostingAccount && accounts.Any(account => account.ParentAccountId == accountId))
        {
            errors.Add("An account with child accounts cannot be changed into a posting account.");
        }

        if (definition.ParentAccountId is not { } parentId)
        {
            return;
        }

        if (parentId == accountId)
        {
            errors.Add("An account cannot be its own parent.");
            return;
        }

        var byId = accounts.ToDictionary(account => account.Id);
        if (!byId.TryGetValue(parentId, out var parent))
        {
            errors.Add("ParentAccountId does not reference an account in the authenticated company.");
            return;
        }

        if (parent.IsPostingAccount)
        {
            errors.Add("A posting account cannot have child accounts.");
        }

        var visited = new HashSet<long>();
        var cursor = parent;
        while (true)
        {
            if (!visited.Add(cursor.Id))
            {
                errors.Add("The existing account hierarchy contains a cycle.");
                return;
            }

            if (cursor.Id == accountId)
            {
                errors.Add("The requested parent would create an account hierarchy cycle.");
                return;
            }

            if (cursor.ParentAccountId is not { } nextParentId)
            {
                return;
            }

            if (!byId.TryGetValue(nextParentId, out var nextParent))
            {
                errors.Add("The existing account hierarchy contains an unresolved parent.");
                return;
            }

            cursor = nextParent;
        }
    }

    private static bool TryBuildTree(
        IReadOnlyList<AccountSnapshot> accounts,
        out IReadOnlyList<AccountTreeNode> roots)
    {
        var byId = accounts.ToDictionary(account => account.Id);
        var rootAccounts = accounts
            .Where(account => account.ParentAccountId is null)
            .OrderBy(account => account.Code, StringComparer.Ordinal)
            .ToArray();
        var children = accounts
            .Where(account => account.ParentAccountId is not null)
            .GroupBy(account => account.ParentAccountId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(account => account.Code, StringComparer.Ordinal).ToArray());

        var visited = new HashSet<long>();
        var activePath = new HashSet<long>();

        AccountTreeNode? Build(AccountSnapshot account)
        {
            if (!activePath.Add(account.Id))
            {
                return null;
            }

            if (!visited.Add(account.Id))
            {
                activePath.Remove(account.Id);
                return null;
            }

            var childNodes = new List<AccountTreeNode>();
            if (children.TryGetValue(account.Id, out var directChildren))
            {
                foreach (var child in directChildren)
                {
                    var node = Build(child);
                    if (node is null)
                    {
                        return null;
                    }

                    childNodes.Add(node);
                }
            }

            activePath.Remove(account.Id);
            return new AccountTreeNode(account, childNodes);
        }

        var rootNodes = new List<AccountTreeNode>();
        foreach (var rootAccount in rootAccounts)
        {
            var node = Build(rootAccount);
            if (node is null)
            {
                roots = [];
                return false;
            }

            rootNodes.Add(node);
        }

        if (visited.Count != accounts.Count ||
            accounts.Any(account => account.ParentAccountId is { } parentId && !byId.ContainsKey(parentId)))
        {
            roots = [];
            return false;
        }

        roots = rootNodes;
        return true;
    }

    private static AccountDefinition Definition(CreateAccountCommand command) =>
        new(
            command.Code,
            command.NameEn,
            command.NameAr,
            command.ParentAccountId,
            command.AccountClass,
            command.NormalBalance,
            command.IsPostingAccount,
            command.RequiresParty,
            command.PartyRoleRequirement,
            command.IsCashAccount,
            command.IsBankAccount,
            command.IsControlAccount,
            command.ControlAccountType);

    private static AccountDefinition Definition(UpdateAccountCommand command) =>
        new(
            command.Code,
            command.NameEn,
            command.NameAr,
            command.ParentAccountId,
            command.AccountClass,
            command.NormalBalance,
            command.IsPostingAccount,
            command.RequiresParty,
            command.PartyRoleRequirement,
            command.IsCashAccount,
            command.IsBankAccount,
            command.IsControlAccount,
            command.ControlAccountType);

    private static AccountMutation Mutation(AccountDefinition definition) =>
        new(
            definition.Code.Trim(),
            definition.NameEn.Trim(),
            NormalizeOptional(definition.NameAr),
            definition.ParentAccountId,
            definition.AccountClass,
            definition.NormalBalance,
            definition.IsPostingAccount,
            definition.RequiresParty,
            definition.PartyRoleRequirement,
            definition.IsCashAccount,
            definition.IsBankAccount,
            definition.IsControlAccount,
            definition.ControlAccountType);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static AccountWriteResult MapWriteResult(AccountStoreWriteResult result) =>
        result.Status switch
        {
            AccountStoreWriteStatus.Success when result.Account is not null =>
                new AccountWriteResult(AccountOperationStatus.Success, result.Account, []),
            AccountStoreWriteStatus.NotFound =>
                new AccountWriteResult(AccountOperationStatus.NotFound, null, []),
            AccountStoreWriteStatus.DuplicateCode =>
                new AccountWriteResult(
                    AccountOperationStatus.Conflict,
                    null,
                    ["Account code already exists in the authenticated company."]),
            AccountStoreWriteStatus.ConcurrencyConflict =>
                new AccountWriteResult(AccountOperationStatus.ConcurrencyConflict, null, []),
            AccountStoreWriteStatus.ImmutableClassificationConflict =>
                new AccountWriteResult(
                    AccountOperationStatus.Conflict,
                    null,
                    ["AccountClass and NormalBalance cannot be changed after journal entries exist for this account."]),
            _ => throw new InvalidOperationException("Unknown account store result.")
        };

    private static AccountReadResult<T> Success<T>(T value) =>
        new(AccountOperationStatus.Success, value, []);

    private static AccountReadResult<T> Forbidden<T>() =>
        new(AccountOperationStatus.Forbidden, default, []);

    private static AccountReadResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(AccountOperationStatus.ValidationFailed, default, errors);

    private static AccountWriteResult ForbiddenWrite() =>
        new(AccountOperationStatus.Forbidden, null, []);

    private static AccountWriteResult InvalidWrite(IReadOnlyList<string> errors) =>
        new(AccountOperationStatus.ValidationFailed, null, errors);
}
