using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierInvoiceIdentityTests
{
    private static readonly DateOnly Date = new(2026, 12, 1);

    [Fact]
    public void NumberNormalizationIgnoresCaseSpacingAndPunctuation()
    {
        Assert.Equal("INV0012026", SupplierInvoiceIdentityRules.NormalizeNumber(" inv-001 / 2026 "));
        Assert.Equal("INV0012026", SupplierInvoiceIdentityRules.NormalizeNumber("INV 001.2026"));
        Assert.Equal(string.Empty, SupplierInvoiceIdentityRules.NormalizeNumber(" -/ "));
        Assert.Equal(string.Empty, SupplierInvoiceIdentityRules.NormalizeNumber(null));
    }

    [Fact]
    public void FingerprintIsDeterministicAndSensitiveToEachIdentityField()
    {
        var baseline = SupplierInvoiceIdentityRules.Fingerprint(1, 10, "INV-1", Date, "JOD", 116.000m);

        Assert.Equal(64, baseline.Length);
        Assert.Equal(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 10, "inv 1", Date, "jod", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(2, 10, "INV-1", Date, "JOD", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 11, "INV-1", Date, "JOD", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 10, "INV-2", Date, "JOD", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 10, "INV-1", Date.AddDays(1), "JOD", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 10, "INV-1", Date, "USD", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceIdentityRules.Fingerprint(1, 10, "INV-1", Date, "JOD", 116.001m));
        Assert.Throws<ArgumentException>(() => SupplierInvoiceIdentityRules.Fingerprint(1, 10, " - ", Date, "JOD", 1m));
    }

    [Fact]
    public void DuplicateDecisionSeparatesExactReplayFromReusedNumber()
    {
        var existing = new SupplierInvoiceIdentity(10, "INV1", "aaa");
        var other = new SupplierInvoiceIdentity(11, "INV9", "bbb");

        Assert.Equal(DuplicateSupplierInvoiceDecision.ExactReplay, SupplierInvoiceIdentityRules.Evaluate(new SupplierInvoiceIdentity(10, "INV1", "aaa"), [existing, other]));
        Assert.Equal(DuplicateSupplierInvoiceDecision.SameSupplierAndNumber, SupplierInvoiceIdentityRules.Evaluate(new SupplierInvoiceIdentity(10, "INV1", "ccc"), [existing, other]));
        Assert.Equal(DuplicateSupplierInvoiceDecision.NotDuplicate, SupplierInvoiceIdentityRules.Evaluate(new SupplierInvoiceIdentity(12, "INV1", "ddd"), [existing, other]));
        Assert.Equal(DuplicateSupplierInvoiceDecision.NotDuplicate, SupplierInvoiceIdentityRules.Evaluate(existing, []));
    }
}
