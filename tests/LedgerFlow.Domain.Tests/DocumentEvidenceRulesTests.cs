using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class DocumentEvidenceRulesTests
{
    private const long MaximumContentLengthBytes = 10 * 1024 * 1024;

    [Fact]
    public void LinkedEvidenceCannotDowngradeParentPrivacyClassification()
    {
        var policy = DocumentEvidenceRules.ResolveInheritedPolicy(
            DataClassification.SensitivePersonal,
            DataClassification.Internal,
            2_555,
            365);

        Assert.Equal(DataClassification.SensitivePersonal, policy.Classification);
        Assert.Equal(2_555, policy.RetentionDays);
    }

    [Fact]
    public void LinkedEvidenceCanRaiseClassificationAndRetention()
    {
        var policy = DocumentEvidenceRules.ResolveInheritedPolicy(
            DataClassification.Internal,
            DataClassification.Restricted,
            365,
            2_555);

        Assert.Equal(DataClassification.Restricted, policy.Classification);
        Assert.Equal(2_555, policy.RetentionDays);
    }

    [Fact]
    public void ValidVersionRequiresVerifiableHashAndConfiguredSizeLimit()
    {
        var definition = ValidVersion();

        Assert.Empty(DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes));
    }

    [Fact]
    public void InvalidHashAndOversizedPayloadAreRejected()
    {
        var definition = ValidVersion() with
        {
            ContentLengthBytes = MaximumContentLengthBytes + 1,
            ContentHashSha256 = "not-a-sha256"
        };

        var errors = DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes);

        Assert.Contains(
            $"ContentLengthBytes must not exceed {MaximumContentLengthBytes} bytes.",
            errors);
        Assert.Contains(
            "ContentHashSha256 must be a 64-character hexadecimal SHA-256 value.",
            errors);
    }

    [Fact]
    public void VersionLineageMustAdvanceExactlyOneStep()
    {
        Assert.True(DocumentEvidenceRules.IsValidNextVersion(3, 4));
        Assert.False(DocumentEvidenceRules.IsValidNextVersion(3, 5));
        Assert.False(DocumentEvidenceRules.IsValidNextVersion(0, 1));
    }

    [Fact]
    public void ActiveLegalHoldAlwaysBlocksDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2025, 1, 1),
            true,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.BlockedByLegalHold,
            decision);
    }

    [Fact]
    public void UnexpiredRetentionBlocksDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2027, 1, 1),
            false,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.BlockedByRetention,
            decision);
    }

    [Fact]
    public void ExpiredRetentionOnlyMakesEvidenceEligibleForControlledDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2026, 12, 9),
            false,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.EligibleForControlledDeletion,
            decision);
    }

    [Fact]
    public void LinkedRecordMustHaveStableTypeAndPositiveIdentifier()
    {
        Assert.Empty(DocumentEvidenceRules.ValidateLinkedRecord(
            "Journal",
            42));

        var errors = DocumentEvidenceRules.ValidateLinkedRecord(
            " ",
            0);

        Assert.Contains("RecordType is required.", errors);
        Assert.Contains("RecordId must be positive.", errors);
    }

    [Theory]
    [InlineData("payload.exe", "application/octet-stream")]
    [InlineData("page.html", "text/html")]
    [InlineData("script.js", "application/javascript")]
    public void DisallowedFileExtensionsAreRejected(string fileName, string contentType)
    {
        var definition = ValidVersion() with
        {
            FileName = fileName,
            ContentType = contentType
        };

        var errors = DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, error => error.Contains("not permitted", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExtensionAndMimeMismatchIsRejected()
    {
        var definition = ValidVersion() with
        {
            FileName = "invoice.pdf",
            ContentType = "text/plain"
        };

        var errors = DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, error => error.Contains("ContentType", StringComparison.Ordinal));
    }

    [Fact]
    public void MismatchedMagicBytesAreRejectedWhileValidSignaturesPass()
    {
        var htmlBytes = "<html><body>evil</body></html>"u8.ToArray();
        var pdfMismatch = DocumentEvidenceRules.ValidateContentSignature(
            "invoice.pdf",
            "application/pdf",
            htmlBytes);
        Assert.NotEmpty(pdfMismatch);
        Assert.Contains(pdfMismatch, error => error.Contains("signature", StringComparison.OrdinalIgnoreCase));

        var validPdfBytes = "%PDF-1.7\nbody"u8.ToArray();
        Assert.Empty(DocumentEvidenceRules.ValidateContentSignature(
            "invoice.pdf",
            "application/pdf",
            validPdfBytes));

        var validPngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        Assert.Empty(DocumentEvidenceRules.ValidateContentSignature(
            "scan.png",
            "image/png",
            validPngBytes));

        var validCsvBytes = "Account,Amount\r\n1000,50.00\r\n"u8.ToArray();
        Assert.Empty(DocumentEvidenceRules.ValidateContentSignature(
            "ledger.csv",
            "text/csv",
            validCsvBytes));
    }

    private static DocumentEvidenceVersionDefinition ValidVersion() =>
        new(
            1,
            "SupportingEvidence",
            "invoice.pdf",
            "application/pdf",
            1_024,
            new string('A', 64),
            DataClassification.Confidential,
            365);
}
