namespace LedgerFlow.Domain.Accounting;

public enum AccountClass : byte
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

public enum NormalBalance : byte
{
    Debit = 1,
    Credit = 2
}

public enum PartyRoleRequirement : byte
{
    None = 0,
    CustomerOrBoth = 1,
    SupplierOrBoth = 2,
    AnyParty = 3
}

public enum ControlAccountType : byte
{
    None = 0,
    AccountsReceivable = 1,
    AccountsPayable = 2
}

public sealed record AccountDefinition(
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

public static class AccountMasterRules
{
    public static IReadOnlyList<string> Validate(AccountDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = new List<string>();
        var code = definition.Code.Trim();
        var nameEn = definition.NameEn.Trim();
        var nameAr = definition.NameAr?.Trim();

        if (code.Length is < 1 or > 50)
        {
            errors.Add("Code is required and must not exceed 50 characters.");
        }

        if (nameEn.Length is < 1 or > 200)
        {
            errors.Add("NameEn is required and must not exceed 200 characters.");
        }

        if (nameAr is { Length: > 200 })
        {
            errors.Add("NameAr must not exceed 200 characters.");
        }

        if (!Enum.IsDefined(definition.AccountClass))
        {
            errors.Add("AccountClass is invalid.");
        }

        if (!Enum.IsDefined(definition.NormalBalance))
        {
            errors.Add("NormalBalance is invalid.");
        }

        if (!Enum.IsDefined(definition.PartyRoleRequirement))
        {
            errors.Add("PartyRoleRequirement is invalid.");
        }

        if (!Enum.IsDefined(definition.ControlAccountType))
        {
            errors.Add("ControlAccountType is invalid.");
        }

        if (definition.IsControlAccount && definition.ControlAccountType == ControlAccountType.None)
        {
            errors.Add("A control account must declare a control-account type.");
        }

        if (!definition.IsControlAccount && definition.ControlAccountType != ControlAccountType.None)
        {
            errors.Add("A non-control account cannot declare a control-account type.");
        }

        if (definition.IsControlAccount && !definition.RequiresParty)
        {
            errors.Add("AR/AP control accounts must require a Party dimension.");
        }

        if (definition.RequiresParty && definition.PartyRoleRequirement == PartyRoleRequirement.None)
        {
            errors.Add("An account that requires Party must declare a Party role requirement.");
        }

        if (!definition.RequiresParty && definition.PartyRoleRequirement != PartyRoleRequirement.None)
        {
            errors.Add("An account without Party tracking cannot declare a Party role requirement.");
        }

        return errors;
    }
}
