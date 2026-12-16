using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierInvoiceFingerprintTests
{
    private static readonly DateOnly Date = new(2026, 12, 1);

    [Fact]
    public void NumberNormalizationIgnoresCaseSpacingAndPunctuation()
    {
        Assert.Equal("INV0012026", SupplierInvoiceFingerprint.NormalizeNumber(" inv-001 / 2026 "));
        Assert.Equal("INV0012026", SupplierInvoiceFingerprint.NormalizeNumber("INV 001.2026"));
        Assert.Equal(string.Empty, SupplierInvoiceFingerprint.NormalizeNumber("  -/  "));
        Assert.Equal(string.Empty, SupplierInvoiceFingerprint.NormalizeNumber(null));
    }

    [Fact]
    public void FingerprintIsDeterministicAndSensitiveToEveryIdentityField()
    {
        var baseline = SupplierInvoiceFingerprint.Compute(1, 10, "INV-1", Date, "JOD", 116.000m);

        Assert.Equal(64, baseline.Length);
        Assert.Equal(baseline, SupplierInvoiceFingerprint.Compute(1, 10, "inv 1", Date, "jod", 116m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(2, 10, "INV-1", Date, "JOD", 116.000m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(1, 11, "INV-1", Date, "JOD", 116.000m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(1, 10, "INV-2", Date, "JOD", 116.000m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(1, 10, "INV-1", Date.AddDays(1), "JOD", 116.000m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(1, 10, "INV-1", Date, "USD", 116.000m));
        Assert.NotEqual(baseline, SupplierInvoiceFingerprint.Compute(1, 10, "INV-1", Date, "JOD", 116.001m));
    }

    [Fact]
    public void FingerprintRequiresAnInvoiceNumber()
    {
        Assert.Throws<ArgumentException>(() => SupplierInvoiceFingerprint.Compute(1, 10, " - ", Date, "JOD", 1m));
        Assert.Throws<ArgumentException>(() => SupplierInvoiceFingerprint.Compute(1, 10, "INV-1", Date, " ", 1m));
    }

    [Fact]
    public void DuplicateDecisionDistinguishesExactReplayFromReusedNumber()
    {
        var existing = new SupplierInvoiceIdentity(10, "INV1", "aaa");
        var other = new SupplierInvoiceIdentity(11, "INV9", "bbb");

        var replay = new SupplierInvoiceIdentity(10, "INV1", "aaa");
        var reusedNumber = new SupplierInvoiceIdentity(10, "INV1", "ccc");
        var otherSupplierSameNumber = new SupplierInvoiceIdentity(12, "INV1", "ddd");

        Assert.Equal(DuplicateInvoiceDecision.SameFingerprint, SupplierInvoiceFingerprint.Evaluate(replay, [existing, other]));
        Assert.Equal(DuplicateInvoiceDecision.SameSupplierAndNumber, SupplierInvoiceFingerprint.Evaluate(reusedNumber, [existing, other]));
        Assert.Equal(DuplicateInvoiceDecision.NotDuplicate, SupplierInvoiceFingerprint.Evaluate(otherSupplierSameNumber, [existing, other]));
        Assert.Equal(DuplicateInvoiceDecision.NotDuplicate, SupplierInvoiceFingerprint.Evaluate(replay, []));
    }
}
