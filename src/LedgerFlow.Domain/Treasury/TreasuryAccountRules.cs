using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public sealed record TreasuryAccountSetup(
    string Code,
    string Name,
    TreasuryAccountKind Kind,
    string CurrencyCode,
    byte CurrencyScale,
    bool GlAccountIsActive,
    bool GlAccountIsPosting,
    bool GlAccountIsControl,
    bool GlAccountRequiresParty,
    bool IsBankAccount,
    bool IsCashAccount,
    string? BankName = null,
    string? AccountNumberOrIban = null,
    decimal OverdraftLimit = 0m,
    decimal ImprestLimit = 0m);

public static class TreasuryAccountRules
{
    public const string InvalidAccountSetupErrorCode = "TREASURY_INVALID_ACCOUNT_SETUP";
    public const string InvalidPettyCashReplenishmentErrorCode = "TREASURY_INVALID_PETTY_CASH_REPLENISHMENT";
    public const int MaximumCodeLength = 32;
    public const int MaximumNameLength = 150;
    public const int MaximumBankNameLength = 150;
    public const int MaximumAccountNumberLength = 64;

    public static IReadOnlyList<string> ValidateSetup(TreasuryAccountSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(setup.Code))
        {
            errors.Add("Treasury account code is required.");
        }
        else if (setup.Code.Trim().Length > MaximumCodeLength)
        {
            errors.Add($"Treasury account code must not exceed {MaximumCodeLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.Name))
        {
            errors.Add("Treasury account name is required.");
        }
        else if (setup.Name.Trim().Length > MaximumNameLength)
        {
            errors.Add($"Treasury account name must not exceed {MaximumNameLength} characters.");
        }

        if (!Enum.IsDefined(setup.Kind))
        {
            errors.Add($"Treasury account kind '{setup.Kind}' is not supported.");
        }

        var currencyErrors = CurrencyRules.Validate(
            new CurrencyDefinition(setup.CurrencyCode, setup.CurrencyScale));
        errors.AddRange(currencyErrors);

        if (!setup.GlAccountIsActive)
        {
            errors.Add("Linked GL account must be active.");
        }

        if (!setup.GlAccountIsPosting)
        {
            errors.Add("Linked GL account must be a posting account.");
        }

        if (setup.GlAccountIsControl)
        {
            errors.Add("Linked GL account must not be a control account.");
        }

        if (setup.GlAccountRequiresParty)
        {
            errors.Add("Linked GL account must not require a party subledger.");
        }

        if (setup.OverdraftLimit < 0m)
        {
            errors.Add("Overdraft limit must be non-negative.");
        }
        else if (currencyErrors.Count == 0 && !CurrencyRules.HasScale(setup.OverdraftLimit, setup.CurrencyScale))
        {
            errors.Add($"Overdraft limit must not exceed {setup.CurrencyScale} decimal places.");
        }

        if (setup.ImprestLimit < 0m)
        {
            errors.Add("Imprest limit must be non-negative.");
        }
        else if (currencyErrors.Count == 0 && !CurrencyRules.HasScale(setup.ImprestLimit, setup.CurrencyScale))
        {
            errors.Add($"Imprest limit must not exceed {setup.CurrencyScale} decimal places.");
        }

        switch (setup.Kind)
        {
            case TreasuryAccountKind.BankAccount:
                if (!setup.IsBankAccount)
                {
                    errors.Add("Bank treasury accounts must link to a GL account flagged as a bank account.");
                }

                if (string.IsNullOrWhiteSpace(setup.BankName))
                {
                    errors.Add("Bank name is required for a bank treasury account.");
                }
                else if (setup.BankName.Trim().Length > MaximumBankNameLength)
                {
                    errors.Add($"Bank name must not exceed {MaximumBankNameLength} characters.");
                }

                if (string.IsNullOrWhiteSpace(setup.AccountNumberOrIban))
                {
                    errors.Add("Account number or IBAN is required for a bank treasury account.");
                }
                else if (setup.AccountNumberOrIban.Trim().Length > MaximumAccountNumberLength)
                {
                    errors.Add($"Account number or IBAN must not exceed {MaximumAccountNumberLength} characters.");
                }

                if (setup.ImprestLimit > 0m)
                {
                    errors.Add("Imprest limit is only applicable to petty cash funds.");
                }

                break;

            case TreasuryAccountKind.Cashbox:
                if (!setup.IsCashAccount)
                {
                    errors.Add("Cashbox treasury accounts must link to a GL account flagged as a cash account.");
                }

                if (setup.OverdraftLimit > 0m)
                {
                    errors.Add("Overdraft limit is only applicable to bank accounts.");
                }

                if (setup.ImprestLimit > 0m)
                {
                    errors.Add("Imprest limit is only applicable to petty cash funds.");
                }

                break;

            case TreasuryAccountKind.PettyCashFund:
                if (!setup.IsCashAccount)
                {
                    errors.Add("Petty cash funds must link to a GL account flagged as a cash account.");
                }

                if (setup.OverdraftLimit > 0m)
                {
                    errors.Add("Overdraft limit is only applicable to bank accounts.");
                }

                break;
        }

        return errors;
    }

    public static void EnsureValidSetup(TreasuryAccountSetup setup)
    {
        var errors = ValidateSetup(setup);
        if (errors.Count > 0)
        {
            throw new TreasuryDomainException(
                InvalidAccountSetupErrorCode,
                string.Join(" ", errors));
        }
    }

    public static IReadOnlyList<string> ValidatePettyCashReplenishment(
        decimal currentBalance,
        decimal replenishmentAmount,
        decimal imprestLimit,
        byte currencyScale)
    {
        var errors = new List<string>();

        if (currencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
            return errors;
        }

        if (imprestLimit <= 0m)
        {
            errors.Add("Petty cash imprest ceiling must be greater than zero.");
        }
        else if (!CurrencyRules.HasScale(imprestLimit, currencyScale))
        {
            errors.Add($"Petty cash imprest ceiling must not exceed {currencyScale} decimal places.");
        }

        if (currentBalance < 0m)
        {
            errors.Add("Petty cash current balance must be non-negative.");
        }
        else if (!CurrencyRules.HasScale(currentBalance, currencyScale))
        {
            errors.Add($"Petty cash current balance must not exceed {currencyScale} decimal places.");
        }

        if (replenishmentAmount <= 0m)
        {
            errors.Add("Petty cash replenishment amount must be greater than zero.");
        }
        else if (!CurrencyRules.HasScale(replenishmentAmount, currencyScale))
        {
            errors.Add($"Petty cash replenishment amount must not exceed {currencyScale} decimal places.");
        }

        if (errors.Count == 0)
        {
            if (replenishmentAmount > imprestLimit)
            {
                errors.Add("Petty cash replenishment amount must not exceed the imprest ceiling.");
            }
            else if (currentBalance + replenishmentAmount > imprestLimit)
            {
                errors.Add("Petty cash balance after replenishment must not exceed the imprest ceiling.");
            }
        }

        return errors;
    }

    public static void EnsureValidPettyCashReplenishment(
        decimal currentBalance,
        decimal replenishmentAmount,
        decimal imprestLimit,
        byte currencyScale)
    {
        var errors = ValidatePettyCashReplenishment(
            currentBalance,
            replenishmentAmount,
            imprestLimit,
            currencyScale);

        if (errors.Count > 0)
        {
            throw new TreasuryDomainException(
                InvalidPettyCashReplenishmentErrorCode,
                string.Join(" ", errors));
        }
    }
}
