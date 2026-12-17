using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Domain.Tests;

public sealed class CustomerSalesRulesTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly DateOnly OrderDate = new(2026, 12, 1);

    private static CustomerSalesProfile Profile(
        PartyType partyType = PartyType.Customer,
        CustomerOrigin origin = CustomerOrigin.Local,
        string currency = "JOD",
        int netDays = 30,
        decimal? creditLimit = 5000.000m,
        CustomerCreditPolicy policy = CustomerCreditPolicy.EnforceBlock) =>
        new(partyType, origin, currency, netDays, creditLimit, policy);

    private static SalesOrderDefinition Order(
        IReadOnlyList<SalesOrderLineDefinition>? lines = null,
        DateOnly? requestedDeliveryDate = null,
        long customerPartyId = 10) =>
        new(
            customerPartyId,
            OrderDate,
            requestedDeliveryDate,
            Jod,
            lines ?? [new SalesOrderLineDefinition(1, "Consulting services", 4100, 2.5000m, 100.000000m, "OUT-STD")]);

    [Fact]
    public void CustomerAndDualRolePartiesMayHoldASalesProfile()
    {
        Assert.Empty(CustomerSalesProfileRules.Validate(Profile(PartyType.Customer), 3));
        Assert.Empty(CustomerSalesProfileRules.Validate(Profile(PartyType.Both), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(PartyType.Supplier), 3));
    }

    [Fact]
    public void ProfileRejectsInvalidOriginCurrencyTermsCreditLimitAndPolicy()
    {
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(origin: (CustomerOrigin)99), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(currency: "jod"), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(netDays: -1), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(netDays: 366), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(creditLimit: -0.001m), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(creditLimit: 1.0001m), 3));
        Assert.NotEmpty(CustomerSalesProfileRules.Validate(Profile(policy: (CustomerCreditPolicy)99), 3));
        Assert.Empty(CustomerSalesProfileRules.Validate(Profile(creditLimit: null), 3));
        Assert.Empty(CustomerSalesProfileRules.Validate(Profile(creditLimit: 0m), 3));
        Assert.Empty(CustomerSalesProfileRules.Validate(Profile(netDays: 365), 3));
    }

    [Fact]
    public void DueDateIsImmediateForCashAndAddsNetTermsForCredit()
    {
        var invoiceDate = new DateOnly(2026, 12, 1);

        Assert.Equal(invoiceDate, CustomerSalesProfileRules.DueDate(invoiceDate, 30, CustomerDocumentSettlement.Cash));
        Assert.Equal(invoiceDate, CustomerSalesProfileRules.DueDate(invoiceDate, 0, CustomerDocumentSettlement.Credit));
        Assert.Equal(new DateOnly(2026, 12, 31), CustomerSalesProfileRules.DueDate(invoiceDate, 30, CustomerDocumentSettlement.Credit));
        Assert.Equal(new DateOnly(2027, 1, 30), CustomerSalesProfileRules.DueDate(invoiceDate, 60, CustomerDocumentSettlement.Credit));
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerSalesProfileRules.DueDate(invoiceDate, 366, CustomerDocumentSettlement.Credit));
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerSalesProfileRules.DueDate(invoiceDate, 30, (CustomerDocumentSettlement)99));
    }

    [Fact]
    public void CreditLimitAllowsExactBoundaryAndBlocksOneFilsAboveUnderEnforceBlock()
    {
        var exact = CustomerSalesProfileRules.EvaluateCreditLimit(
            currentExposure: 4000.000m,
            documentAmount: 1000.000m,
            creditLimit: 5000.000m,
            policy: CustomerCreditPolicy.EnforceBlock,
            currencyScale: 3);

        Assert.Equal(5000.000m, exact.ProjectedExposure);
        Assert.False(exact.IsExceeded);
        Assert.False(exact.IsBlocked);
        Assert.Equal(0m, exact.ExcessAmount);

        var exceeded = CustomerSalesProfileRules.EvaluateCreditLimit(
            currentExposure: 4000.000m,
            documentAmount: 1000.001m,
            creditLimit: 5000.000m,
            policy: CustomerCreditPolicy.EnforceBlock,
            currencyScale: 3);

        Assert.Equal(5000.001m, exceeded.ProjectedExposure);
        Assert.True(exceeded.IsExceeded);
        Assert.True(exceeded.IsBlocked);
        Assert.Equal(0.001m, exceeded.ExcessAmount);
    }

    [Fact]
    public void CreditLimitAdvisoryFlagsExceededWithoutBlockingAndNullLimitNeverExceeds()
    {
        var advisory = CustomerSalesProfileRules.EvaluateCreditLimit(
            currentExposure: 4500.000m,
            documentAmount: 600.000m,
            creditLimit: 5000.000m,
            policy: CustomerCreditPolicy.Advisory,
            currencyScale: 3);

        Assert.True(advisory.IsExceeded);
        Assert.False(advisory.IsBlocked);
        Assert.Equal(100.000m, advisory.ExcessAmount);

        var unlimited = CustomerSalesProfileRules.EvaluateCreditLimit(
            currentExposure: 100000.000m,
            documentAmount: 50000.000m,
            creditLimit: null,
            policy: CustomerCreditPolicy.EnforceBlock,
            currencyScale: 3);

        Assert.False(unlimited.IsExceeded);
        Assert.False(unlimited.IsBlocked);
        Assert.Equal(0m, unlimited.ExcessAmount);
    }

    [Theory]
    [InlineData(SalesQuotationStatus.Draft, SalesQuotationStatus.Submitted, true)]
    [InlineData(SalesQuotationStatus.Draft, SalesQuotationStatus.Cancelled, true)]
    [InlineData(SalesQuotationStatus.Draft, SalesQuotationStatus.Approved, false)]
    [InlineData(SalesQuotationStatus.Submitted, SalesQuotationStatus.Approved, true)]
    [InlineData(SalesQuotationStatus.Submitted, SalesQuotationStatus.Rejected, true)]
    [InlineData(SalesQuotationStatus.Approved, SalesQuotationStatus.Sent, true)]
    [InlineData(SalesQuotationStatus.Approved, SalesQuotationStatus.Converted, true)]
    [InlineData(SalesQuotationStatus.Sent, SalesQuotationStatus.Converted, true)]
    [InlineData(SalesQuotationStatus.Sent, SalesQuotationStatus.Expired, true)]
    [InlineData(SalesQuotationStatus.Converted, SalesQuotationStatus.Cancelled, false)]
    [InlineData(SalesQuotationStatus.Expired, SalesQuotationStatus.Sent, false)]
    [InlineData(SalesQuotationStatus.Cancelled, SalesQuotationStatus.Draft, false)]
    public void QuotationLifecycleEnforcesAllowedTransitions(
        SalesQuotationStatus from,
        SalesQuotationStatus to,
        bool expected) =>
        Assert.Equal(expected, SalesDocumentLifecycle.CanTransition(from, to));

    [Theory]
    [InlineData(SalesOrderStatus.Draft, SalesOrderStatus.Submitted, true)]
    [InlineData(SalesOrderStatus.Submitted, SalesOrderStatus.Approved, true)]
    [InlineData(SalesOrderStatus.Submitted, SalesOrderStatus.Draft, true)]
    [InlineData(SalesOrderStatus.Approved, SalesOrderStatus.Issued, true)]
    [InlineData(SalesOrderStatus.Issued, SalesOrderStatus.PartiallyInvoiced, true)]
    [InlineData(SalesOrderStatus.Issued, SalesOrderStatus.Invoiced, true)]
    [InlineData(SalesOrderStatus.Issued, SalesOrderStatus.Cancelled, true)]
    [InlineData(SalesOrderStatus.PartiallyInvoiced, SalesOrderStatus.Invoiced, true)]
    [InlineData(SalesOrderStatus.PartiallyInvoiced, SalesOrderStatus.Closed, true)]
    [InlineData(SalesOrderStatus.PartiallyInvoiced, SalesOrderStatus.Cancelled, false)]
    [InlineData(SalesOrderStatus.Invoiced, SalesOrderStatus.Closed, true)]
    [InlineData(SalesOrderStatus.Invoiced, SalesOrderStatus.Cancelled, false)]
    [InlineData(SalesOrderStatus.Closed, SalesOrderStatus.Issued, false)]
    [InlineData(SalesOrderStatus.Cancelled, SalesOrderStatus.Draft, false)]
    public void SalesOrderLifecycleEnforcesAllowedTransitions(
        SalesOrderStatus from,
        SalesOrderStatus to,
        bool expected) =>
        Assert.Equal(expected, SalesDocumentLifecycle.CanTransition(from, to));

    [Fact]
    public void SegregationOfDutiesBlocksSelfApprovalAndSelfRejection()
    {
        Assert.True(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesQuotationAction.Approve));
        Assert.True(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesQuotationAction.Reject));
        Assert.False(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesQuotationAction.Submit));

        Assert.False(SalesDocumentLifecycle.CanPerformAction(SalesQuotationAction.Approve, 10, 10));
        Assert.False(SalesDocumentLifecycle.CanPerformAction(SalesQuotationAction.Reject, 10, 10));
        Assert.True(SalesDocumentLifecycle.CanPerformAction(SalesQuotationAction.Approve, 10, 11));
        Assert.True(SalesDocumentLifecycle.CanPerformAction(SalesQuotationAction.Submit, 10, 10));

        Assert.True(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesOrderAction.Approve));
        Assert.True(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesOrderAction.Reject));
        Assert.False(SalesDocumentLifecycle.RequiresSegregationOfDuties(SalesOrderAction.Issue));

        Assert.False(SalesDocumentLifecycle.CanPerformAction(SalesOrderAction.Approve, 20, 20));
        Assert.False(SalesDocumentLifecycle.CanPerformAction(SalesOrderAction.Reject, 20, 20));
        Assert.True(SalesDocumentLifecycle.CanPerformAction(SalesOrderAction.Approve, 20, 21));
        Assert.True(SalesDocumentLifecycle.CanPerformAction(SalesOrderAction.Issue, 20, 20));
    }

    [Fact]
    public void OrderCancellationIsRejectedWhenAnyQuantityIsInvoiced()
    {
        Assert.True(SalesDocumentLifecycle.CanCancelOrder(0m));
        Assert.False(SalesDocumentLifecycle.CanCancelOrder(0.0001m));
        Assert.False(SalesDocumentLifecycle.CanCancelOrder(5m));
    }

    [Fact]
    public void OrderStatusIsDerivedFromCumulativeInvoicedQuantities()
    {
        Assert.Equal(
            SalesOrderStatus.Issued,
            SalesDocumentLifecycle.StatusAfterInvoicing([new SalesOrderLineProgress(10m, 0m)]));

        Assert.Equal(
            SalesOrderStatus.PartiallyInvoiced,
            SalesDocumentLifecycle.StatusAfterInvoicing([
                new SalesOrderLineProgress(10m, 10m),
                new SalesOrderLineProgress(5m, 2m)
            ]));

        Assert.Equal(
            SalesOrderStatus.Invoiced,
            SalesDocumentLifecycle.StatusAfterInvoicing([
                new SalesOrderLineProgress(10m, 10m),
                new SalesOrderLineProgress(5m, 5m)
            ]));

        Assert.Throws<ArgumentException>(() =>
            SalesDocumentLifecycle.StatusAfterInvoicing([new SalesOrderLineProgress(10m, 10.0001m)]));
    }

    [Fact]
    public void SalesOrderRulesValidateLinesAndRoundWithBankersRounding()
    {
        Assert.Empty(SalesOrderRules.Validate(Order()));
        Assert.Equal(250.000m, SalesOrderRules.Total(Order()));
        Assert.Equal(0.002m, SalesOrderRules.LineAmount(1m, 0.0025m, 3));
        Assert.Equal(0.004m, SalesOrderRules.LineAmount(1m, 0.0035m, 3));

        Assert.NotEmpty(SalesOrderRules.Validate(Order(customerPartyId: 0)));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(requestedDeliveryDate: OrderDate.AddDays(-1))));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [])));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [
            new SalesOrderLineDefinition(1, "A", 4100, 1m, 10m, null),
            new SalesOrderLineDefinition(1, "B", 4100, 1m, 10m, null)
        ])));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [
            new SalesOrderLineDefinition(1, "A", 4100, 0m, 10m, null)
        ])));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [
            new SalesOrderLineDefinition(1, "A", 4100, 1.00001m, 10m, null)
        ])));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [
            new SalesOrderLineDefinition(1, "A", 4100, 1m, -0.01m, null)
        ])));
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: [
            new SalesOrderLineDefinition(1, "A", 4100, 1m, 1.0000001m, null)
        ])));

        var tooManyLines = Enumerable.Range(1, SalesOrderRules.MaximumLines + 1)
            .Select(index => new SalesOrderLineDefinition(index, $"Item {index}", 4100, 1m, 1m, null))
            .ToArray();
        Assert.NotEmpty(SalesOrderRules.Validate(Order(lines: tooManyLines)));
    }
}
