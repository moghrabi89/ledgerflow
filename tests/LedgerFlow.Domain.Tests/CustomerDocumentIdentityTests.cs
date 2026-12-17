using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Domain.Tests;

public sealed class CustomerDocumentIdentityTests
{
    private static readonly DateOnly DocumentDate = new(2026, 12, 1);

    [Theory]
    [InlineData("  si-2026-0001  ", "SI-2026-0001")]
    [InlineData("inv   \t 001", "INV 001")]
    [InlineData("cn\r\n 42 ", "CN 42")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void NormalizationTrimsCollapsesWhitespaceAndUppercasesInvariantly(string? raw, string expected) =>
        Assert.Equal(expected, CustomerDocumentIdentityRules.NormalizeNumber(raw));

    [Fact]
    public void FingerprintIsDeterministicHexSha256SensitiveToAllKeyFields()
    {
        var baseline = CustomerDocumentIdentityRules.Fingerprint(
            1, 42, CustomerDocumentKind.Invoice, "  si   001 ", DocumentDate, "jod", 116.000m);
        var equivalent = CustomerDocumentIdentityRules.Fingerprint(
            1, 42, CustomerDocumentKind.Invoice, "SI 001", DocumentDate, "JOD", 116m);

        Assert.Equal(64, baseline.Length);
        Assert.Equal(baseline, equivalent);

        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(2, 42, CustomerDocumentKind.Invoice, "SI 001", DocumentDate, "JOD", 116m));
        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(1, 43, CustomerDocumentKind.Invoice, "SI 001", DocumentDate, "JOD", 116m));
        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.CreditNote, "SI 001", DocumentDate, "JOD", 116m));
        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "SI 001", DocumentDate.AddDays(1), "JOD", 116m));
        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "SI 001", DocumentDate, "USD", 116m));
        Assert.NotEqual(
            baseline,
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "SI 001", DocumentDate, "JOD", 116.001m));
    }

    [Fact]
    public void EvaluationDistinguishesExactReplayFromSameCustomerKindAndNumberCollision()
    {
        var original = new CustomerDocumentIdentity(
            42,
            CustomerDocumentKind.Invoice,
            "SI-001",
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "SI-001", DocumentDate, "JOD", 116m));

        var replay = new CustomerDocumentIdentity(
            42,
            CustomerDocumentKind.Invoice,
            "SI-001",
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "  si-001 ", DocumentDate, "JOD", 116.000m));

        var collision = new CustomerDocumentIdentity(
            42,
            CustomerDocumentKind.Invoice,
            "SI-001",
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.Invoice, "SI-001", DocumentDate, "JOD", 200m));

        var differentKind = new CustomerDocumentIdentity(
            42,
            CustomerDocumentKind.CreditNote,
            "SI-001",
            CustomerDocumentIdentityRules.Fingerprint(1, 42, CustomerDocumentKind.CreditNote, "SI-001", DocumentDate, "JOD", 116m));

        var differentCustomer = new CustomerDocumentIdentity(
            99,
            CustomerDocumentKind.Invoice,
            "SI-001",
            CustomerDocumentIdentityRules.Fingerprint(1, 99, CustomerDocumentKind.Invoice, "SI-001", DocumentDate, "JOD", 116m));

        CustomerDocumentIdentity[] existing = [original];

        Assert.Equal(DuplicateCustomerDocumentDecision.ExactReplay, CustomerDocumentIdentityRules.Evaluate(replay, existing));
        Assert.Equal(DuplicateCustomerDocumentDecision.SameCustomerKindAndNumber, CustomerDocumentIdentityRules.Evaluate(collision, existing));
        Assert.Equal(DuplicateCustomerDocumentDecision.NotDuplicate, CustomerDocumentIdentityRules.Evaluate(differentKind, existing));
        Assert.Equal(DuplicateCustomerDocumentDecision.NotDuplicate, CustomerDocumentIdentityRules.Evaluate(differentCustomer, existing));
    }
}
