using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Domain.Taxes;

public enum TaxJournalLineRole : byte
{
    Counterparty = 1,
    Base = 2,
    Tax = 3
}

public sealed record TaxDocumentLineDefinition(
    int LineNo,
    long AccountId,
    TaxCodeDefinition TaxCode,
    IReadOnlyList<TaxRateVersion> RateVersions,
    long? TaxAccountId,
    decimal Amount,
    string? Description);

public sealed record TaxDocumentDefinition(
    TaxFlowDirection Direction,
    TaxAdjustmentKind AdjustmentKind,
    TaxPricingBasis PricingBasis,
    DateOnly TaxPointDate,
    DateOnly? OriginalTaxPointDate,
    CurrencyDefinition Currency,
    long CounterpartyAccountId,
    long? CounterpartyPartyId,
    IReadOnlyList<TaxDocumentLineDefinition> Lines);

public sealed record ComposedTaxJournalLine(
    int LineNo,
    TaxJournalLineRole Role,
    int? SourceLineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description);

public sealed record ComposedTaxFact(
    int JournalLineNo,
    int SourceLineNo,
    TaxLineResult Result);

public sealed record TaxDocumentComposition(
    IReadOnlyList<ComposedTaxJournalLine> JournalLines,
    IReadOnlyList<ComposedTaxFact> TaxFacts,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    decimal TaxAmount,
    decimal GrossAmount);

public sealed record TaxDocumentEvaluation(
    TaxDocumentComposition? Composition,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Composition is not null && Errors.Count == 0;
}

public static class TaxDocumentComposer
{
    public const int MaximumDocumentLines = 200;

    public static TaxDocumentEvaluation Compose(TaxDocumentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Lines);
        ArgumentNullException.ThrowIfNull(definition.Currency);

        var errors = ValidateShape(definition);
        if (errors.Count > 0)
        {
            return new TaxDocumentEvaluation(null, errors);
        }

        var results = new List<(TaxDocumentLineDefinition Line, TaxLineResult Result)>();
        foreach (var line in definition.Lines.OrderBy(item => item.LineNo))
        {
            var evaluation = TaxCalculator.Calculate(new TaxCalculationRequest(
                line.TaxCode,
                line.RateVersions,
                definition.Currency,
                definition.PricingBasis,
                line.Amount,
                definition.TaxPointDate,
                definition.AdjustmentKind,
                definition.OriginalTaxPointDate));
            if (!evaluation.IsValid)
            {
                errors.AddRange(evaluation.Errors.Select(error => $"Line {line.LineNo}: {error}"));
                continue;
            }

            var result = evaluation.Result!;
            if (PostedTaxAmount(result) > 0m && line.TaxAccountId is not > 0)
            {
                errors.Add($"Line {line.LineNo}: tax code {line.TaxCode.Code} has no configured tax posting account.");
                continue;
            }

            results.Add((line, result));
        }

        if (errors.Count > 0)
        {
            return new TaxDocumentEvaluation(null, errors);
        }

        var isCreditAdjustment = definition.AdjustmentKind == TaxAdjustmentKind.Credit;
        var counterpartyIsDebit = (definition.Direction == TaxFlowDirection.Output) != isCreditAdjustment;
        var gross = results.Sum(item => item.Result.GrossAmount);

        var journalLines = new List<ComposedTaxJournalLine>
        {
            new(
                1,
                TaxJournalLineRole.Counterparty,
                null,
                definition.CounterpartyAccountId,
                definition.CounterpartyPartyId,
                counterpartyIsDebit ? gross : 0m,
                counterpartyIsDebit ? 0m : gross,
                null)
        };
        var facts = new List<ComposedTaxFact>();
        var nextLineNo = 2;

        foreach (var (line, result) in results)
        {
            var baseAmount = PostedBaseAmount(result);
            var baseLineNo = nextLineNo++;
            journalLines.Add(new ComposedTaxJournalLine(
                baseLineNo,
                TaxJournalLineRole.Base,
                line.LineNo,
                line.AccountId,
                null,
                counterpartyIsDebit ? 0m : baseAmount,
                counterpartyIsDebit ? baseAmount : 0m,
                line.Description));
            facts.Add(new ComposedTaxFact(baseLineNo, line.LineNo, result));

            var taxAmount = PostedTaxAmount(result);
            if (taxAmount > 0m)
            {
                journalLines.Add(new ComposedTaxJournalLine(
                    nextLineNo++,
                    TaxJournalLineRole.Tax,
                    line.LineNo,
                    line.TaxAccountId!.Value,
                    null,
                    counterpartyIsDebit ? 0m : taxAmount,
                    counterpartyIsDebit ? taxAmount : 0m,
                    line.Description));
            }
        }

        var totalDebit = journalLines.Sum(item => item.Debit);
        var totalCredit = journalLines.Sum(item => item.Credit);
        var postingErrors = JournalRules.ValidateForPosting(new JournalDraftDefinition(
            JournalType.TaxDocument,
            definition.TaxPointDate,
            definition.TaxPointDate,
            null,
            "Tax document",
            journalLines
                .Select(item => new JournalLineDefinition(
                    item.LineNo,
                    item.AccountId,
                    item.PartyId,
                    item.Debit,
                    item.Credit,
                    item.Description,
                    null))
                .ToArray()));
        if (postingErrors.Count > 0)
        {
            return new TaxDocumentEvaluation(null, postingErrors);
        }

        return new TaxDocumentEvaluation(
            new TaxDocumentComposition(
                journalLines,
                facts,
                totalDebit,
                totalCredit,
                results.Sum(item => item.Result.NetAmount),
                results.Sum(item => item.Result.TaxAmount),
                gross),
            []);
    }

    public static decimal PostedBaseAmount(TaxLineResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Direction == TaxFlowDirection.Input
            ? result.NetAmount + result.NonRecoverableTaxAmount
            : result.NetAmount;
    }

    public static decimal PostedTaxAmount(TaxLineResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Direction == TaxFlowDirection.Input
            ? result.RecoverableTaxAmount
            : result.TaxAmount;
    }

    private static List<string> ValidateShape(TaxDocumentDefinition definition)
    {
        var errors = new List<string>();

        if (!Enum.IsDefined(definition.Direction))
        {
            errors.Add("Tax document direction is not supported.");
        }

        if (definition.Currency.Scale > JournalRules.CurrencyScale)
        {
            errors.Add("Tax document currency precision exceeds the Journal posting precision.");
        }

        if (definition.CounterpartyAccountId <= 0)
        {
            errors.Add("Tax document counterparty account is required.");
        }

        if (definition.CounterpartyPartyId is <= 0)
        {
            errors.Add("Tax document counterparty Party must be greater than zero when supplied.");
        }

        if (definition.Lines.Count == 0 || definition.Lines.Count > MaximumDocumentLines)
        {
            errors.Add($"A tax document must contain between 1 and {MaximumDocumentLines} lines.");
        }

        if (definition.Lines.Select(line => line.LineNo).Distinct().Count() != definition.Lines.Count)
        {
            errors.Add("Tax document line numbers must be unique.");
        }

        foreach (var line in definition.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(line.TaxCode);

            if (line.LineNo <= 0)
            {
                errors.Add("Tax document line numbers must be greater than zero.");
            }

            if (line.AccountId <= 0)
            {
                errors.Add($"Line {line.LineNo}: an account is required.");
            }

            if (line.TaxCode.Direction != definition.Direction)
            {
                errors.Add($"Line {line.LineNo}: tax code {line.TaxCode.Code} does not match the document tax direction.");
            }

            if (line.Description?.Trim().Length > 500)
            {
                errors.Add($"Line {line.LineNo}: description must not exceed 500 characters.");
            }
        }

        return errors;
    }
}
