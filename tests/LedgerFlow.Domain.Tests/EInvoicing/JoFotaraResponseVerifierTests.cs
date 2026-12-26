using System.Text;
using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Domain.Tests.EInvoicing;

public sealed class JoFotaraResponseVerifierTests
{
    private static readonly Guid ExpectedUuid = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly string ValidPayloadSha256 = new('a', 64);

    [Fact]
    public void Http2xxWithoutQrCodeIsNeverAccepted()
    {
        var response = CreateValidAcceptedResponse() with { QrCode = "   " };

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, response);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, result.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.MissingQrCodeErrorCode, result.ErrorCode);
    }

    [Fact]
    public void Http2xxWithoutSignedXmlIsNeverAccepted()
    {
        var response = CreateValidAcceptedResponse() with { SignedInvoiceXmlBase64 = null };

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, response);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, result.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.MissingSignedXmlErrorCode, result.ErrorCode);
    }

    [Fact]
    public void Http2xxWithInvalidBase64OrNonXmlRoutesToManualReview()
    {
        var invalidBase64 = CreateValidAcceptedResponse() with { SignedInvoiceXmlBase64 = "%%%not-base64%%%" };
        var nonXml = CreateValidAcceptedResponse() with
        {
            SignedInvoiceXmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"not\":\"xml\"}"))
        };

        var resultInvalidBase64 = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, invalidBase64);
        var resultNonXml = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, nonXml);

        Assert.False(resultInvalidBase64.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, resultInvalidBase64.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.InvalidSignedXmlErrorCode, resultInvalidBase64.ErrorCode);

        Assert.False(resultNonXml.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, resultNonXml.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.InvalidSignedXmlErrorCode, resultNonXml.ErrorCode);
    }

    [Fact]
    public void UuidReadbackMismatchRoutesToManualReviewWithReadbackMismatchCode()
    {
        var mismatchedReturnedUuid = CreateValidAcceptedResponse() with
        {
            ReturnedInvoiceUuid = "11111111-2222-3333-4444-555555555555"
        };

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, mismatchedReturnedUuid);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, result.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.ReadbackMismatchErrorCode, result.ErrorCode);

        var mismatchedEmbeddedXmlUuid = CreateValidAcceptedResponse() with
        {
            SignedInvoiceXmlBase64 = EncodeSignedXml(Guid.Parse("11111111-2222-3333-4444-555555555555"))
        };

        var embeddedResult = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, mismatchedEmbeddedXmlUuid);

        Assert.False(embeddedResult.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, embeddedResult.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.ReadbackMismatchErrorCode, embeddedResult.ErrorCode);
    }

    [Theory]
    [InlineData("REPORTED")]
    [InlineData("CLEARED")]
    [InlineData("SUBMITTED_VERIFIED")]
    [InlineData("reported")]
    public void ValidHttp2xxWithMatchingUuidQrAndWellFormedSignedXmlIsVerifiedAccepted(string reportedStatus)
    {
        var response = CreateValidAcceptedResponse() with
        {
            ReportedStatus = reportedStatus,
            ReturnedInvoiceUuid = ExpectedUuid.ToString("D").ToUpperInvariant()
        };

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, response);

        Assert.True(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, result.TargetStatus);
        Assert.Null(result.ErrorCode);
        Assert.Equal(ExpectedUuid, result.VerifiedInvoiceUuid);
        Assert.Equal("QR-BASE64-PAYLOAD", result.VerifiedQrCode);
        Assert.NotNull(result.VerifiedSignedInvoiceXmlBase64);
    }

    [Theory]
    [InlineData(400, null)]
    [InlineData(422, null)]
    [InlineData(200, "REJECTED")]
    public void RejectionStatusCodesOrRejectedReportedStatusRouteToRejected(int httpStatus, string? reportedStatus)
    {
        var response = new JoFotaraRemoteResponse(
            HttpStatusCode: httpStatus,
            ReportedStatus: reportedStatus,
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: "ISTD_SCHEMA_ERROR",
            SafeMessage: "Invoice failed schema validation.",
            IsMalformedPayload: false);

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, response);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Rejected, result.TargetStatus);
        Assert.Equal("ISTD_SCHEMA_ERROR", result.ErrorCode);
    }

    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public void TransientHttpErrorsRouteToRetry(int httpStatus)
    {
        var response = new JoFotaraRemoteResponse(
            HttpStatusCode: httpStatus,
            ReportedStatus: null,
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: null,
            SafeMessage: null,
            IsMalformedPayload: false);

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, response);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Retry, result.TargetStatus);
        Assert.Equal($"EINV_TRANSIENT_HTTP_{httpStatus}", result.ErrorCode);
    }

    [Fact]
    public void AuthFailuresClassifyRefreshable401AsRetryAndForbidden403AsManualReview()
    {
        Assert.Equal(EInvoiceSubmissionStatus.Retry, JoFotaraResponseVerifier.ClassifyAuthFailure(401, canRefreshCredentials: true));
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, JoFotaraResponseVerifier.ClassifyAuthFailure(401, canRefreshCredentials: false));
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, JoFotaraResponseVerifier.ClassifyAuthFailure(403, canRefreshCredentials: true));

        var unauthorized = new JoFotaraRemoteResponse(401, null, null, null, null, null, null, false);
        var retryResult = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, unauthorized, canRefreshCredentials: true);
        var manualResult = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, unauthorized, canRefreshCredentials: false);

        Assert.Equal(EInvoiceSubmissionStatus.Retry, retryResult.TargetStatus);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, manualResult.TargetStatus);
    }

    [Fact]
    public void MalformedPayloadAlwaysRoutesToManualReviewEvenOnHttp200()
    {
        var malformed = CreateValidAcceptedResponse() with { IsMalformedPayload = true };

        var result = JoFotaraResponseVerifier.VerifySubmissionResponse(ExpectedUuid, malformed);

        Assert.False(result.IsVerifiedAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, result.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.MalformedPayloadErrorCode, result.ErrorCode);
    }

    [Fact]
    public void VerifyReadbackMatchValidatesDigestAndReturnsTypedMatchResult()
    {
        var matched = JoFotaraResponseVerifier.VerifyReadbackMatch(
            ExpectedUuid,
            ValidPayloadSha256,
            CreateValidAcceptedResponse());

        Assert.True(matched.IsMatch);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, matched.TargetStatus);
        Assert.Null(matched.ErrorCode);

        var mismatched = JoFotaraResponseVerifier.VerifyReadbackMatch(
            ExpectedUuid,
            ValidPayloadSha256,
            CreateValidAcceptedResponse() with { ReturnedInvoiceUuid = Guid.NewGuid().ToString("D") });

        Assert.False(mismatched.IsMatch);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, mismatched.TargetStatus);
        Assert.Equal(JoFotaraResponseVerifier.ReadbackMismatchErrorCode, mismatched.ErrorCode);

        var ex = Assert.Throws<EInvoicingDomainException>(() =>
            JoFotaraResponseVerifier.VerifyReadbackMatch(ExpectedUuid, "not-a-sha256", CreateValidAcceptedResponse()));
        Assert.Equal(JoFotaraResponseVerifier.InvalidExpectedDigestErrorCode, ex.ErrorCode);
    }

    private static JoFotaraRemoteResponse CreateValidAcceptedResponse() =>
        new(
            HttpStatusCode: 200,
            ReportedStatus: "REPORTED",
            ReturnedInvoiceUuid: ExpectedUuid.ToString("D"),
            QrCode: "QR-BASE64-PAYLOAD",
            SignedInvoiceXmlBase64: EncodeSignedXml(ExpectedUuid),
            ErrorCode: null,
            SafeMessage: null,
            IsMalformedPayload: false);

    private static string EncodeSignedXml(Guid uuid)
    {
        var xml = $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\"><cbc:UUID>{uuid:D}</cbc:UUID></Invoice>";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
    }
}
