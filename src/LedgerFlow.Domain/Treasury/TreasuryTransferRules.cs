using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public sealed record TreasuryTransferRequest(
    Guid SourceTreasuryAccountId,
    Guid DestinationTreasuryAccountId,
    DateOnly TransferDate,
    decimal SourceAmount,
    CurrencyDefinition SourceCurrency,
    CurrencyDefinition DestinationCurrency,
    CurrencyDefinition BaseCurrency,
    ExchangeRateQuote? SourceToBaseQuote = null,
    ExchangeRateQuote? DestinationToBaseQuote = null);

public sealed record TreasuryTransferLegs(
    Guid SourceTreasuryAccountId,
    Guid DestinationTreasuryAccountId,
    DateOnly TransferDate,
    CurrencyAmount SourceAmount,
    CurrencyAmount DestinationAmount,
    string BaseCurrencyCode,
    decimal DebitAmountBase,
    decimal CreditAmountBase,
    ExchangeRateQuote? SourceToBaseQuote,
    ExchangeRateQuote? DestinationToBaseQuote)
{
    public bool IsCrossCurrency => SourceAmount.CurrencyCode != DestinationAmount.CurrencyCode;

    public bool IsBalanced => DebitAmountBase == CreditAmountBase;
}

public sealed record TreasuryTransferEvaluation(
    TreasuryTransferLegs? Result,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Result is not null && Errors.Count == 0;
}

public static class TreasuryTransferRules
{
    public const string InvalidTransferErrorCode = "TREASURY_INVALID_TRANSFER";
    public const string InvalidTransferTransitionErrorCode = "TREASURY_TRANSFER_INVALID_TRANSITION";

    public static bool CanTransition(TreasuryTransferStatus from, TreasuryTransferStatus to) =>
        from switch
        {
            TreasuryTransferStatus.Draft => to == TreasuryTransferStatus.Posted,
            TreasuryTransferStatus.Posted => to == TreasuryTransferStatus.Reversed,
            TreasuryTransferStatus.Reversed => false,
            _ => false
        };

    public static void EnsureValidTransition(TreasuryTransferStatus from, TreasuryTransferStatus to)
    {
        if (!Enum.IsDefined(from) || !Enum.IsDefined(to) || !CanTransition(from, to))
        {
            throw new TreasuryDomainException(
                InvalidTransferTransitionErrorCode,
                $"Treasury transfer cannot transition from '{from}' to '{to}'.");
        }
    }

    public static TreasuryTransferEvaluation Evaluate(TreasuryTransferRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.SourceCurrency);
        ArgumentNullException.ThrowIfNull(request.DestinationCurrency);
        ArgumentNullException.ThrowIfNull(request.BaseCurrency);

        var errors = new List<string>();

        if (request.SourceTreasuryAccountId == Guid.Empty)
        {
            errors.Add("Source treasury account ID is required.");
        }

        if (request.DestinationTreasuryAccountId == Guid.Empty)
        {
            errors.Add("Destination treasury account ID is required.");
        }

        if (request.SourceTreasuryAccountId != Guid.Empty &&
            request.SourceTreasuryAccountId == request.DestinationTreasuryAccountId)
        {
            errors.Add("Source and destination treasury accounts must be distinct.");
        }

        if (request.TransferDate == default)
        {
            errors.Add("Transfer date is required.");
        }

        var sourceCurrencyErrors = CurrencyRules.Validate(request.SourceCurrency);
        errors.AddRange(sourceCurrencyErrors.Select(error => $"Source currency: {error}"));

        var destinationCurrencyErrors = CurrencyRules.Validate(request.DestinationCurrency);
        errors.AddRange(destinationCurrencyErrors.Select(error => $"Destination currency: {error}"));

        var baseCurrencyErrors = CurrencyRules.Validate(request.BaseCurrency);
        errors.AddRange(baseCurrencyErrors.Select(error => $"Base currency: {error}"));

        if (request.SourceAmount <= 0m)
        {
            errors.Add("Transfer amount must be greater than zero.");
        }
        else if (sourceCurrencyErrors.Count == 0 &&
                 !CurrencyRules.HasScale(request.SourceAmount, request.SourceCurrency.Scale))
        {
            errors.Add(
                $"Transfer amount must not exceed {request.SourceCurrency.Scale} decimal places.");
        }

        if (errors.Count > 0)
        {
            return new TreasuryTransferEvaluation(null, errors);
        }

        var normalizedSourceAmount = new CurrencyAmount(
            request.SourceCurrency.Code,
            CurrencyRules.RoundMonetary(request.SourceAmount, request.SourceCurrency.Scale));

        decimal baseAmount;
        ExchangeRateQuote? appliedSourceQuote = null;

        if (request.SourceCurrency.Code == request.BaseCurrency.Code)
        {
            baseAmount = CurrencyRules.RoundMonetary(
                normalizedSourceAmount.Amount,
                request.BaseCurrency.Scale);
        }
        else
        {
            if (request.SourceToBaseQuote is null)
            {
                errors.Add(
                    $"An exchange-rate quote from {request.SourceCurrency.Code} to {request.BaseCurrency.Code} is required.");
                return new TreasuryTransferEvaluation(null, errors);
            }

            var conversion = CurrencyMath.ConvertToBase(
                normalizedSourceAmount,
                request.SourceCurrency,
                request.BaseCurrency,
                request.SourceToBaseQuote);

            if (!conversion.IsValid || conversion.Result is null)
            {
                errors.AddRange(conversion.Errors);
                return new TreasuryTransferEvaluation(null, errors);
            }

            baseAmount = conversion.Result.BaseAmount.Amount;
            appliedSourceQuote = request.SourceToBaseQuote;
        }

        if (baseAmount <= 0m)
        {
            errors.Add("Converted base-currency transfer amount must be greater than zero.");
            return new TreasuryTransferEvaluation(null, errors);
        }

        decimal destinationAmountValue;
        ExchangeRateQuote? appliedDestinationQuote = null;

        if (request.DestinationCurrency.Code == request.SourceCurrency.Code)
        {
            destinationAmountValue = normalizedSourceAmount.Amount;
        }
        else if (request.DestinationCurrency.Code == request.BaseCurrency.Code)
        {
            destinationAmountValue = baseAmount;
        }
        else
        {
            if (request.DestinationToBaseQuote is null)
            {
                errors.Add(
                    $"An exchange-rate quote from {request.DestinationCurrency.Code} to {request.BaseCurrency.Code} is required.");
                return new TreasuryTransferEvaluation(null, errors);
            }

            var destinationQuoteErrors = CurrencyRules.Validate(request.DestinationToBaseQuote);
            if (destinationQuoteErrors.Count > 0)
            {
                errors.AddRange(destinationQuoteErrors);
                return new TreasuryTransferEvaluation(null, errors);
            }

            if (request.DestinationToBaseQuote.TransactionCurrencyCode != request.DestinationCurrency.Code ||
                request.DestinationToBaseQuote.BaseCurrencyCode != request.BaseCurrency.Code)
            {
                errors.Add(
                    $"Destination exchange-rate quote must convert {request.DestinationCurrency.Code} to {request.BaseCurrency.Code}.");
                return new TreasuryTransferEvaluation(null, errors);
            }

            try
            {
                destinationAmountValue = CurrencyRules.RoundMonetary(
                    baseAmount / request.DestinationToBaseQuote.Rate,
                    request.DestinationCurrency.Scale);
            }
            catch (OverflowException)
            {
                errors.Add("Destination currency conversion exceeds the supported decimal range.");
                return new TreasuryTransferEvaluation(null, errors);
            }

            if (destinationAmountValue <= 0m)
            {
                errors.Add("Converted destination transfer amount must be greater than zero.");
                return new TreasuryTransferEvaluation(null, errors);
            }

            appliedDestinationQuote = request.DestinationToBaseQuote;
        }

        var legs = new TreasuryTransferLegs(
            request.SourceTreasuryAccountId,
            request.DestinationTreasuryAccountId,
            request.TransferDate,
            normalizedSourceAmount,
            new CurrencyAmount(request.DestinationCurrency.Code, destinationAmountValue),
            request.BaseCurrency.Code,
            baseAmount,
            baseAmount,
            appliedSourceQuote,
            appliedDestinationQuote);

        return new TreasuryTransferEvaluation(legs, []);
    }

    public static TreasuryTransferLegs EnsureValidTransfer(TreasuryTransferRequest request)
    {
        var evaluation = Evaluate(request);
        if (!evaluation.IsValid || evaluation.Result is null)
        {
            throw new TreasuryDomainException(
                InvalidTransferErrorCode,
                string.Join(" ", evaluation.Errors));
        }

        return evaluation.Result;
    }
}
