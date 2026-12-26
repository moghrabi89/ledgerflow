using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public sealed record ChequeRegistrationRequest(
    string ChequeNumber,
    ChequeDirection Direction,
    string CurrencyCode,
    byte CurrencyScale,
    decimal Amount,
    DateOnly IssueDate,
    DateOnly MaturityDate)
{
    public bool IsPostDated => MaturityDate > IssueDate;
}

public static class ChequeLifecycleRules
{
    public const string InvalidChequeErrorCode = "TREASURY_INVALID_CHEQUE";
    public const string InvalidTransitionErrorCode = "TREASURY_CHEQUE_INVALID_TRANSITION";
    public const string TerminalStateImmutableErrorCode = "TREASURY_CHEQUE_TERMINAL_IMMUTABLE";
    public const string EarlyClearingBlockedErrorCode = "TREASURY_PDC_EARLY_CLEARING_BLOCKED";
    public const int MaximumChequeNumberLength = 64;

    public static bool IsPostDated(DateOnly issueDate, DateOnly maturityDate) =>
        maturityDate > issueDate;

    public static bool IsTerminal(ChequeStatus status) =>
        status is ChequeStatus.Cleared
            or ChequeStatus.Bounced
            or ChequeStatus.Cancelled
            or ChequeStatus.Replaced;

    public static IReadOnlyList<string> ValidateRegistration(ChequeRegistrationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(request.ChequeNumber))
        {
            errors.Add("Cheque number is required.");
        }
        else if (request.ChequeNumber.Trim().Length > MaximumChequeNumberLength)
        {
            errors.Add($"Cheque number must not exceed {MaximumChequeNumberLength} characters.");
        }

        if (!Enum.IsDefined(request.Direction))
        {
            errors.Add($"Cheque direction '{request.Direction}' is not supported.");
        }

        var currencyErrors = CurrencyRules.Validate(
            new CurrencyDefinition(request.CurrencyCode, request.CurrencyScale));
        errors.AddRange(currencyErrors);

        if (request.Amount <= 0m)
        {
            errors.Add("Cheque amount must be greater than zero.");
        }
        else if (currencyErrors.Count == 0 && !CurrencyRules.HasScale(request.Amount, request.CurrencyScale))
        {
            errors.Add($"Cheque amount must not exceed {request.CurrencyScale} decimal places.");
        }

        if (request.IssueDate == default)
        {
            errors.Add("Cheque issue date is required.");
        }

        if (request.MaturityDate == default)
        {
            errors.Add("Cheque maturity date is required.");
        }

        if (request.IssueDate != default &&
            request.MaturityDate != default &&
            request.IssueDate > request.MaturityDate)
        {
            errors.Add("Cheque issue date must be on or before its maturity date.");
        }

        return errors;
    }

    public static void EnsureValidRegistration(ChequeRegistrationRequest request)
    {
        var errors = ValidateRegistration(request);
        if (errors.Count > 0)
        {
            throw new TreasuryDomainException(
                InvalidChequeErrorCode,
                string.Join(" ", errors));
        }
    }

    public static bool CanTransition(
        ChequeDirection direction,
        ChequeStatus from,
        ChequeStatus to)
    {
        if (!Enum.IsDefined(direction) || !Enum.IsDefined(from) || !Enum.IsDefined(to))
        {
            return false;
        }

        if (IsTerminal(from))
        {
            return false;
        }

        return direction switch
        {
            ChequeDirection.Issued => from switch
            {
                ChequeStatus.Registered => to is ChequeStatus.Cleared
                    or ChequeStatus.Bounced
                    or ChequeStatus.Cancelled
                    or ChequeStatus.Replaced,
                _ => false
            },
            ChequeDirection.Received => from switch
            {
                ChequeStatus.Registered => to is ChequeStatus.Deposited
                    or ChequeStatus.Cancelled
                    or ChequeStatus.Replaced,
                ChequeStatus.Deposited => to is ChequeStatus.Cleared
                    or ChequeStatus.Bounced,
                _ => false
            },
            _ => false
        };
    }

    public static void EnsureValidTransition(
        ChequeDirection direction,
        ChequeStatus from,
        ChequeStatus to,
        DateOnly maturityDate,
        DateOnly? actionDate = null)
    {
        if (!Enum.IsDefined(direction) || !Enum.IsDefined(from) || !Enum.IsDefined(to))
        {
            throw new TreasuryDomainException(
                InvalidTransitionErrorCode,
                $"Cheque transition from '{from}' to '{to}' for direction '{direction}' uses an undefined enum value.");
        }

        if (IsTerminal(from))
        {
            throw new TreasuryDomainException(
                TerminalStateImmutableErrorCode,
                $"Cheque in terminal status '{from}' is immutable and cannot transition to '{to}'.");
        }

        if (!CanTransition(direction, from, to))
        {
            throw new TreasuryDomainException(
                InvalidTransitionErrorCode,
                $"{direction} cheque cannot transition from '{from}' to '{to}'.");
        }

        if (to == ChequeStatus.Cleared)
        {
            if (maturityDate == default)
            {
                throw new TreasuryDomainException(
                    InvalidChequeErrorCode,
                    "Cheque maturity date is required to clear a cheque.");
            }

            if (!actionDate.HasValue || actionDate.Value == default)
            {
                throw new TreasuryDomainException(
                    EarlyClearingBlockedErrorCode,
                    "Clearing date is required to clear a cheque.");
            }

            if (actionDate.Value < maturityDate)
            {
                throw new TreasuryDomainException(
                    EarlyClearingBlockedErrorCode,
                    $"Cheque cannot be cleared on {actionDate.Value:yyyy-MM-dd} before its maturity date {maturityDate:yyyy-MM-dd}.");
            }
        }
    }
}
