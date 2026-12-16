namespace LedgerFlow.Contracts;

public sealed record AccountResponse(
    long Id,
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    string AccountClass,
    string NormalBalance,
    bool IsPostingAccount,
    bool IsActive,
    bool RequiresParty,
    string PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    string ControlAccountType,
    string RowVersion);

public sealed record AccountTreeNodeResponse(
    AccountResponse Account,
    IReadOnlyList<AccountTreeNodeResponse> Children);

public sealed record PagedAccountResponse(
    IReadOnlyList<AccountResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreateAccountRequest(
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    string AccountClass,
    string NormalBalance,
    bool IsPostingAccount,
    bool RequiresParty,
    string PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    string ControlAccountType);

public sealed record UpdateAccountRequest(
    string Code,
    string NameEn,
    string? NameAr,
    long? ParentAccountId,
    string AccountClass,
    string NormalBalance,
    bool IsPostingAccount,
    bool RequiresParty,
    string PartyRoleRequirement,
    bool IsCashAccount,
    bool IsBankAccount,
    bool IsControlAccount,
    string ControlAccountType,
    string RowVersion);
