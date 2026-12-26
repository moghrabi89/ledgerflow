using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public sealed record TreasuryAccountBalanceSnapshot(
    Guid TreasuryAccountId,
    string AccountCode,
    string AccountName,
    TreasuryAccountKind Kind,
    CurrencyDefinition Currency,
    decimal NativeBalance,
    ExchangeRateQuote? ExchangeRateToBase = null);

public sealed record ForecastChequeItem(
    Guid ChequeId,
    string ChequeNumber,
    ChequeDirection Direction,
    ChequeStatus Status,
    DateOnly MaturityDate,
    CurrencyDefinition Currency,
    decimal Amount,
    ExchangeRateQuote? ExchangeRateToBase = null);

public sealed record ForecastOpenDocumentItem(
    Guid DocumentId,
    string DocumentNumber,
    bool IsReceivable,
    DateOnly DueDate,
    CurrencyDefinition Currency,
    decimal OpenAmount,
    ExchangeRateQuote? ExchangeRateToBase = null);

public sealed record AccountCashPosition(
    Guid TreasuryAccountId,
    string AccountCode,
    string AccountName,
    TreasuryAccountKind Kind,
    string NativeCurrencyCode,
    decimal NativeBalance,
    string BaseCurrencyCode,
    decimal BaseBalance,
    decimal AppliedExchangeRate);

public sealed record CashForecastBucket(
    int HorizonDays,
    DateOnly BucketEndDate,
    decimal ReceivedPdcInflowsBase,
    decimal OpenArInflowsBase,
    decimal IssuedPdcOutflowsBase,
    decimal OpenApOutflowsBase,
    decimal TotalInflowsBase,
    decimal TotalOutflowsBase,
    decimal NetBucketMovementBase,
    decimal ProjectedClosingBalanceBase);

public sealed record CashPositionAndForecastReport(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    decimal TotalBankBalanceBase,
    decimal TotalCashboxBalanceBase,
    decimal TotalPettyCashBalanceBase,
    decimal TotalConsolidatedBalanceBase,
    IReadOnlyList<AccountCashPosition> AccountPositions,
    IReadOnlyList<CashForecastBucket> ForecastBuckets);

public static class CashPositionAndForecastRules
{
    public const string InvalidForecastInputErrorCode = "TREASURY_INVALID_CASH_FORECAST_INPUT";

    public static readonly IReadOnlyList<int> StandardHorizonDays = [7, 14, 30, 60, 90];

    public static CashPositionAndForecastReport Calculate(
        DateOnly asOfDate,
        CurrencyDefinition baseCurrency,
        IReadOnlyList<TreasuryAccountBalanceSnapshot> accountBalances,
        IReadOnlyList<ForecastChequeItem> postDatedCheques,
        IReadOnlyList<ForecastOpenDocumentItem> openDocuments)
    {
        ArgumentNullException.ThrowIfNull(baseCurrency);
        ArgumentNullException.ThrowIfNull(accountBalances);
        ArgumentNullException.ThrowIfNull(postDatedCheques);
        ArgumentNullException.ThrowIfNull(openDocuments);

        if (asOfDate == default)
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                "As-of date is required for cash position and forecast calculation.");
        }

        var baseCurrencyErrors = CurrencyRules.Validate(baseCurrency);
        if (baseCurrencyErrors.Count > 0)
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                string.Join(" ", baseCurrencyErrors));
        }

        var positions = new List<AccountCashPosition>(accountBalances.Count);
        var totalBank = 0m;
        var totalCashbox = 0m;
        var totalPettyCash = 0m;

        foreach (var account in accountBalances.OrderBy(a => a.Kind).ThenBy(a => a.AccountCode, StringComparer.Ordinal))
        {
            var (baseBalance, appliedRate) = ConvertAmountToBase(
                account.NativeBalance,
                account.Currency,
                baseCurrency,
                account.ExchangeRateToBase,
                $"Treasury account '{account.AccountCode}'");

            positions.Add(new AccountCashPosition(
                account.TreasuryAccountId,
                account.AccountCode,
                account.AccountName,
                account.Kind,
                account.Currency.Code,
                account.NativeBalance,
                baseCurrency.Code,
                baseBalance,
                appliedRate));

            switch (account.Kind)
            {
                case TreasuryAccountKind.BankAccount:
                    totalBank += baseBalance;
                    break;
                case TreasuryAccountKind.Cashbox:
                    totalCashbox += baseBalance;
                    break;
                case TreasuryAccountKind.PettyCashFund:
                    totalPettyCash += baseBalance;
                    break;
                default:
                    throw new TreasuryDomainException(
                        InvalidForecastInputErrorCode,
                        $"Treasury account kind '{account.Kind}' is not supported.");
            }
        }

        var consolidatedBalance = CurrencyRules.RoundMonetary(
            totalBank + totalCashbox + totalPettyCash,
            baseCurrency.Scale);

        var receivedPdcByBucket = new decimal[StandardHorizonDays.Count];
        var issuedPdcByBucket = new decimal[StandardHorizonDays.Count];
        var openArByBucket = new decimal[StandardHorizonDays.Count];
        var openApByBucket = new decimal[StandardHorizonDays.Count];

        foreach (var cheque in postDatedCheques)
        {
            if (ChequeLifecycleRules.IsTerminal(cheque.Status))
            {
                continue;
            }

            if (cheque.Amount <= 0m)
            {
                throw new TreasuryDomainException(
                    InvalidForecastInputErrorCode,
                    $"Forecast cheque '{cheque.ChequeNumber}' must have a positive amount.");
            }

            var bucketIndex = ResolveBucketIndex(asOfDate, cheque.MaturityDate);
            if (bucketIndex < 0)
            {
                continue;
            }

            var (baseAmount, _) = ConvertAmountToBase(
                cheque.Amount,
                cheque.Currency,
                baseCurrency,
                cheque.ExchangeRateToBase,
                $"Cheque '{cheque.ChequeNumber}'");

            if (cheque.Direction == ChequeDirection.Received)
            {
                receivedPdcByBucket[bucketIndex] += baseAmount;
            }
            else if (cheque.Direction == ChequeDirection.Issued)
            {
                issuedPdcByBucket[bucketIndex] += baseAmount;
            }
            else
            {
                throw new TreasuryDomainException(
                    InvalidForecastInputErrorCode,
                    $"Cheque '{cheque.ChequeNumber}' has an unsupported direction '{cheque.Direction}'.");
            }
        }

        foreach (var document in openDocuments)
        {
            if (document.OpenAmount <= 0m)
            {
                throw new TreasuryDomainException(
                    InvalidForecastInputErrorCode,
                    $"Open document '{document.DocumentNumber}' must have a positive open amount.");
            }

            var bucketIndex = ResolveBucketIndex(asOfDate, document.DueDate);
            if (bucketIndex < 0)
            {
                continue;
            }

            var (baseAmount, _) = ConvertAmountToBase(
                document.OpenAmount,
                document.Currency,
                baseCurrency,
                document.ExchangeRateToBase,
                $"Open document '{document.DocumentNumber}'");

            if (document.IsReceivable)
            {
                openArByBucket[bucketIndex] += baseAmount;
            }
            else
            {
                openApByBucket[bucketIndex] += baseAmount;
            }
        }

        var buckets = new List<CashForecastBucket>(StandardHorizonDays.Count);
        var runningBalance = consolidatedBalance;

        for (var i = 0; i < StandardHorizonDays.Count; i++)
        {
            var horizon = StandardHorizonDays[i];
            var receivedPdc = CurrencyRules.RoundMonetary(receivedPdcByBucket[i], baseCurrency.Scale);
            var openAr = CurrencyRules.RoundMonetary(openArByBucket[i], baseCurrency.Scale);
            var issuedPdc = CurrencyRules.RoundMonetary(issuedPdcByBucket[i], baseCurrency.Scale);
            var openAp = CurrencyRules.RoundMonetary(openApByBucket[i], baseCurrency.Scale);

            var totalInflows = CurrencyRules.RoundMonetary(receivedPdc + openAr, baseCurrency.Scale);
            var totalOutflows = CurrencyRules.RoundMonetary(issuedPdc + openAp, baseCurrency.Scale);
            var netMovement = CurrencyRules.RoundMonetary(totalInflows - totalOutflows, baseCurrency.Scale);
            runningBalance = CurrencyRules.RoundMonetary(runningBalance + netMovement, baseCurrency.Scale);

            buckets.Add(new CashForecastBucket(
                horizon,
                asOfDate.AddDays(horizon),
                receivedPdc,
                openAr,
                issuedPdc,
                openAp,
                totalInflows,
                totalOutflows,
                netMovement,
                runningBalance));
        }

        return new CashPositionAndForecastReport(
            asOfDate,
            baseCurrency.Code,
            CurrencyRules.RoundMonetary(totalBank, baseCurrency.Scale),
            CurrencyRules.RoundMonetary(totalCashbox, baseCurrency.Scale),
            CurrencyRules.RoundMonetary(totalPettyCash, baseCurrency.Scale),
            consolidatedBalance,
            positions,
            buckets);
    }

    private static int ResolveBucketIndex(DateOnly asOfDate, DateOnly targetDate)
    {
        for (var i = 0; i < StandardHorizonDays.Count; i++)
        {
            if (targetDate <= asOfDate.AddDays(StandardHorizonDays[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static (decimal BaseAmount, decimal AppliedRate) ConvertAmountToBase(
        decimal nativeAmount,
        CurrencyDefinition currency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote? quote,
        string itemContext)
    {
        var currencyErrors = CurrencyRules.Validate(currency);
        if (currencyErrors.Count > 0)
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                $"{itemContext}: {string.Join(" ", currencyErrors)}");
        }

        if (!CurrencyRules.HasScale(nativeAmount, currency.Scale))
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                $"{itemContext}: amount exceeds {currency.Scale} decimal places.");
        }

        if (currency.Code == baseCurrency.Code)
        {
            return (CurrencyRules.RoundMonetary(nativeAmount, baseCurrency.Scale), 1m);
        }

        if (quote is null)
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                $"{itemContext}: an exchange-rate quote from {currency.Code} to {baseCurrency.Code} is required.");
        }

        var conversion = CurrencyMath.ConvertToBase(
            new CurrencyAmount(currency.Code, nativeAmount),
            currency,
            baseCurrency,
            quote);

        if (!conversion.IsValid || conversion.Result is null)
        {
            throw new TreasuryDomainException(
                InvalidForecastInputErrorCode,
                $"{itemContext}: {string.Join(" ", conversion.Errors)}");
        }

        return (conversion.Result.BaseAmount.Amount, quote.Rate);
    }
}
