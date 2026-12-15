using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxDocumentComposerTests
{
    private const long Receivable = 100;
    private const long Revenue = 200;
    private const long SecondRevenue = 201;
    private const long OutputTax = 300;
    private const long Expense = 400;
    private const long InputTax = 500;

    private static readonly CurrencyDefinition Jod = new("JOD", 3);

    private static readonly TaxCodeDefinition StandardOutput = new("OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxCodeDefinition ZeroOutput = new("OUT-ZERO", TaxFlowDirection.Output, TaxTreatment.ZeroRated, TaxSupplyLocation.Export);
    private static readonly TaxCodeDefinition StandardInput = new("IN-STD", TaxFlowDirection.Input, TaxTreatment.Standard, TaxSupplyLocation.Domestic);

    private static readonly TaxRateVersion[] OutputSixteen = [TaxRulesTests.Version(1, 2026, 1, 1, null, 16m)];
    private static readonly TaxRateVersion[] ZeroRate = [TaxRulesTests.Version(1, 2026, 1, 1, null, 0m, code: "OUT-ZERO")];
    private static readonly TaxRateVersion[] InputHalfRecoverable = [TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 50m, code: "IN-STD")];

    [Fact]
    public void OutputDocumentDebitsCounterpartyGrossAndCreditsRevenueAndOutputTax()
    {
        var composition = Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardOutput, OutputSixteen, OutputTax, 100.000m)));

        Assert.Collection(
            composition.JournalLines,
            counterparty =>
            {
                Assert.Equal(TaxJournalLineRole.Counterparty, counterparty.Role);
                Assert.Equal(Receivable, counterparty.AccountId);
                Assert.Equal((long?)7, counterparty.PartyId);
                Assert.Equal(116.000m, counterparty.Debit);
                Assert.Equal(0m, counterparty.Credit);
            },
            revenue =>
            {
                Assert.Equal(TaxJournalLineRole.Base, revenue.Role);
                Assert.Equal(Revenue, revenue.AccountId);
                Assert.Equal(100.000m, revenue.Credit);
            },
            tax =>
            {
                Assert.Equal(TaxJournalLineRole.Tax, tax.Role);
                Assert.Equal(OutputTax, tax.AccountId);
                Assert.Equal(16.000m, tax.Credit);
            });

        var fact = Assert.Single(composition.TaxFacts);
        Assert.Equal(2, fact.JournalLineNo);
        Assert.Equal(1, fact.SourceLineNo);
        Assert.Equal(116.000m, composition.TotalDebit);
        Assert.Equal(116.000m, composition.TotalCredit);
        Assert.Equal(16.000m, composition.TaxAmount);
        Assert.Equal(116.000m, composition.GrossAmount);
    }

    [Fact]
    public void InputDocumentCapitalizesNonRecoverableTaxIntoTheBaseLine()
    {
        var composition = Compose(Document(
            TaxFlowDirection.Input,
            TaxAdjustmentKind.Original,
            Line(1, Expense, StandardInput, InputHalfRecoverable, InputTax, 100.000m)));

        var counterparty = composition.JournalLines[0];
        var expense = composition.JournalLines[1];
        var recoverable = composition.JournalLines[2];

        Assert.Equal(116.000m, counterparty.Credit);
        Assert.Equal(108.000m, expense.Debit);
        Assert.Equal(8.000m, recoverable.Debit);
        Assert.Equal(InputTax, recoverable.AccountId);
        Assert.Equal(108.000m, TaxDocumentComposer.PostedBaseAmount(composition.TaxFacts[0].Result));
        Assert.Equal(8.000m, TaxDocumentComposer.PostedTaxAmount(composition.TaxFacts[0].Result));
        Assert.Equal(composition.TotalDebit, composition.TotalCredit);
    }

    [Fact]
    public void CreditAdjustmentReversesEveryPostingSide()
    {
        var original = Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardOutput, OutputSixteen, OutputTax, 50.000m)));
        var credit = Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Credit,
            Line(1, Revenue, StandardOutput, OutputSixteen, OutputTax, 50.000m)) with
        {
            TaxPointDate = new DateOnly(2026, 10, 1),
            OriginalTaxPointDate = new DateOnly(2026, 9, 1)
        });

        Assert.Equal(original.JournalLines.Count, credit.JournalLines.Count);
        for (var index = 0; index < original.JournalLines.Count; index++)
        {
            Assert.Equal(original.JournalLines[index].Debit, credit.JournalLines[index].Credit);
            Assert.Equal(original.JournalLines[index].Credit, credit.JournalLines[index].Debit);
        }

        Assert.Equal(-8.000m, credit.TaxFacts[0].Result.SignedTaxAmount);
    }

    [Fact]
    public void ZeroRatedLineCarriesTaxEvidenceWithoutATaxPostingLine()
    {
        var composition = Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardOutput, OutputSixteen, OutputTax, 100.000m),
            Line(2, SecondRevenue, ZeroOutput, ZeroRate, null, 40.000m)));

        Assert.Equal(4, composition.JournalLines.Count);
        Assert.Equal(2, composition.TaxFacts.Count);
        Assert.Equal(156.000m, composition.JournalLines[0].Debit);
        Assert.Equal(SecondRevenue, composition.JournalLines[3].AccountId);
        Assert.Equal(TaxJournalLineRole.Base, composition.JournalLines[3].Role);
        Assert.Equal(0m, composition.TaxFacts[1].Result.TaxAmount);
        Assert.Equal(16.000m, composition.TaxAmount);
    }

    [Fact]
    public void TaxBearingLineWithoutTaxPostingAccountFailsClosed()
    {
        var evaluation = TaxDocumentComposer.Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardOutput, OutputSixteen, null, 100.000m)));

        Assert.False(evaluation.IsValid);
        Assert.Contains(evaluation.Errors, error => error.Contains("no configured tax posting account", StringComparison.Ordinal));
    }

    [Fact]
    public void ShapeRulesRejectDirectionMismatchDuplicatesAndMissingIdentities()
    {
        var evaluation = TaxDocumentComposer.Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardInput, InputHalfRecoverable, InputTax, 10.000m),
            Line(1, 0, StandardOutput, OutputSixteen, OutputTax, 10.000m)) with
        {
            CounterpartyAccountId = 0,
            CounterpartyPartyId = -1
        });

        Assert.False(evaluation.IsValid);
        Assert.Contains(evaluation.Errors, error => error.Contains("does not match the document tax direction", StringComparison.Ordinal));
        Assert.Contains(evaluation.Errors, error => error.Contains("line numbers must be unique", StringComparison.Ordinal));
        Assert.Contains(evaluation.Errors, error => error.Contains("an account is required", StringComparison.Ordinal));
        Assert.Contains(evaluation.Errors, error => error.Contains("counterparty account is required", StringComparison.Ordinal));
        Assert.Contains(evaluation.Errors, error => error.Contains("Party must be greater than zero", StringComparison.Ordinal));
    }

    [Fact]
    public void CalculationErrorsAreReportedPerLine()
    {
        var evaluation = TaxDocumentComposer.Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(3, Revenue, StandardOutput, OutputSixteen, OutputTax, 1.2345m)));

        Assert.False(evaluation.IsValid);
        Assert.Contains(evaluation.Errors, error => error.StartsWith("Line 3:", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyDocumentAndExcessivePrecisionAreRejected()
    {
        var empty = TaxDocumentComposer.Compose(Document(TaxFlowDirection.Output, TaxAdjustmentKind.Original));
        var precise = TaxDocumentComposer.Compose(Document(
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            Line(1, Revenue, StandardOutput, OutputSixteen, OutputTax, 1.000m)) with
        {
            Currency = new CurrencyDefinition("KWD", 4)
        });

        Assert.Contains(empty.Errors, error => error.Contains("between 1 and", StringComparison.Ordinal));
        Assert.Contains(precise.Errors, error => error.Contains("Journal posting precision", StringComparison.Ordinal));
    }

    [Fact]
    public void GeneratedDocumentsAlwaysBalanceAndReconcileTaxToTaxLines()
    {
        var random = new Random(0x7AD0);

        for (var caseIndex = 0; caseIndex < 256; caseIndex++)
        {
            var direction = random.Next(2) == 0 ? TaxFlowDirection.Output : TaxFlowDirection.Input;
            var kind = random.Next(2) == 0 ? TaxAdjustmentKind.Original : TaxAdjustmentKind.Credit;
            var code = direction == TaxFlowDirection.Output ? StandardOutput : StandardInput;
            var rate = random.Next(1, 300_001) / 10_000m;
            var recoverable = direction == TaxFlowDirection.Input ? random.Next(0, 1_000_001) / 10_000m : 0m;
            var versions = new[]
            {
                new TaxRateVersion(code.Code, 1, new DateOnly(2026, 1, 1), null, rate, recoverable, TaxRuleVersionStatus.Active, "Synthetic generated authority", null)
            };
            var lineCount = random.Next(1, 6);
            var lines = Enumerable.Range(1, lineCount)
                .Select(lineNo => Line(lineNo, 1000 + lineNo, code, versions, 9000, random.Next(1, 10_000_000) / 1000m))
                .ToArray();
            var definition = Document(direction, kind, lines) with
            {
                PricingBasis = random.Next(2) == 0 ? TaxPricingBasis.Exclusive : TaxPricingBasis.Inclusive,
                TaxPointDate = new DateOnly(2026, 10, 1),
                OriginalTaxPointDate = kind == TaxAdjustmentKind.Credit ? new DateOnly(2026, 9, 1) : null
            };

            var composition = Compose(definition);

            Assert.Equal(composition.TotalDebit, composition.TotalCredit);
            Assert.Equal(composition.GrossAmount, composition.TotalDebit);
            Assert.Equal(
                composition.TaxFacts.Sum(fact => TaxDocumentComposer.PostedTaxAmount(fact.Result)),
                composition.JournalLines
                    .Where(line => line.Role == TaxJournalLineRole.Tax)
                    .Sum(line => line.Debit + line.Credit));
            Assert.All(composition.JournalLines, line => Assert.True(line.Debit > 0m ^ line.Credit > 0m));
        }
    }

    private static TaxDocumentComposition Compose(TaxDocumentDefinition definition)
    {
        var evaluation = TaxDocumentComposer.Compose(definition);
        Assert.True(evaluation.IsValid, string.Join(Environment.NewLine, evaluation.Errors));
        return evaluation.Composition!;
    }

    private static TaxDocumentDefinition Document(
        TaxFlowDirection direction,
        TaxAdjustmentKind kind,
        params TaxDocumentLineDefinition[] lines) =>
        new(
            direction,
            kind,
            TaxPricingBasis.Exclusive,
            new DateOnly(2026, 9, 1),
            kind == TaxAdjustmentKind.Original ? null : new DateOnly(2026, 9, 1),
            Jod,
            Receivable,
            7,
            lines);

    private static TaxDocumentLineDefinition Line(
        int lineNo,
        long accountId,
        TaxCodeDefinition code,
        IReadOnlyList<TaxRateVersion> versions,
        long? taxAccountId,
        decimal amount) =>
        new(lineNo, accountId, code, versions, taxAccountId, amount, null);
}
