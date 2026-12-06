using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Domain.Tests;

public sealed class AccountMasterRulesTests
{
    [Fact]
    public void ControlAccountRequiresPartyTracking()
    {
        var errors = AccountMasterRules.Validate(new AccountDefinition(
            "1120",
            "Accounts Receivable",
            "الذمم المدينة",
            null,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            false,
            PartyRoleRequirement.None,
            false,
            false,
            true,
            ControlAccountType.AccountsReceivable));

        Assert.Contains(
            errors,
            error => error.Contains("must require a Party", StringComparison.Ordinal));
    }

    [Fact]
    public void PartyRoleAndControlTypeFlagsMustRemainConsistent()
    {
        var errors = AccountMasterRules.Validate(new AccountDefinition(
            "5000",
            "Expense",
            null,
            null,
            AccountClass.Expense,
            NormalBalance.Debit,
            true,
            false,
            PartyRoleRequirement.AnyParty,
            false,
            false,
            false,
            ControlAccountType.AccountsPayable));

        Assert.Contains(
            errors,
            error => error.Contains("without Party tracking", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("non-control account", StringComparison.Ordinal));
    }

    [Fact]
    public void BilingualValidAccountDefinitionPasses()
    {
        var errors = AccountMasterRules.Validate(new AccountDefinition(
            "1110",
            "Main Bank",
            "البنك الرئيسي",
            null,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            false,
            PartyRoleRequirement.None,
            false,
            true,
            false,
            ControlAccountType.None));

        Assert.Empty(errors);
    }
}
