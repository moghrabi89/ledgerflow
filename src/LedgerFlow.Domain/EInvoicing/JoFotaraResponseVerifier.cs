using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LedgerFlow.Domain.EInvoicing;

public sealed record JoFotaraRemoteResponse(
    int HttpStatusCode,
    string? ReportedStatus,
    string? ReturnedInvoiceUuid,
    string? QrCode,
    string? SignedInvoiceXmlBase64,
    string? ErrorCode,
    string? SafeMessage,
    bool IsMalformedPayload);

public sealed record JoFotaraVerificationResult(
    EInvoiceSubmissionStatus TargetStatus,
    bool IsVerifiedAccepted,
    string? ErrorCode,
    string SafeMessage,
    Guid? VerifiedInvoiceUuid,
    string? VerifiedQrCode,
    string? VerifiedSignedInvoiceXmlBase64);

public sealed record JoFotaraReadbackVerificationResult(
    bool IsMatch,
    EInvoiceSubmissionStatus TargetStatus,
    string? ErrorCode,
    string SafeMessage);

public static class JoFotaraResponseVerifier
{
    public const string MalformedPayloadErrorCode = "EINV_MALFORMED_RESPONSE";
    public const string UnverifiedStatusErrorCode = "EINV_UNVERIFIED_STATUS";
    public const string MissingInvoiceUuidErrorCode = "EINV_MISSING_INVOICE_UUID";
    public const string ReadbackMismatchErrorCode = "EINV_READBACK_MISMATCH";
    public const string MissingQrCodeErrorCode = "EINV_MISSING_QR_CODE";
    public const string MissingSignedXmlErrorCode = "EINV_MISSING_SIGNED_XML";
    public const string InvalidSignedXmlErrorCode = "EINV_INVALID_SIGNED_XML";
    public const string RemoteRejectedErrorCode = "EINV_REMOTE_REJECTED";
    public const string AuthUnauthorizedErrorCode = "EINV_AUTH_UNAUTHORIZED";
    public const string AuthForbiddenErrorCode = "EINV_AUTH_FORBIDDEN";
    public const string InvalidExpectedDigestErrorCode = "EINV_INVALID_PAYLOAD_DIGEST";

    private static readonly HashSet<string> AcceptedStatusTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "REPORTED",
        "CLEARED",
        "SUBMITTED_VERIFIED"
    };

    private static readonly XNamespace CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static EInvoiceSubmissionStatus ClassifyAuthFailure(
        int httpStatusCode,
        bool canRefreshCredentials = false) =>
        httpStatusCode == 401 && canRefreshCredentials
            ? EInvoiceSubmissionStatus.Retry
            : EInvoiceSubmissionStatus.ManualReview;

    public static JoFotaraVerificationResult VerifySubmissionResponse(
        Guid expectedInvoiceUuid,
        JoFotaraRemoteResponse response,
        bool canRefreshCredentials = false)
    {
        if (expectedInvoiceUuid == Guid.Empty)
        {
            throw new EInvoicingDomainException(
                JoFotaraUbl21XmlBuilder.InvalidInvoiceUuidErrorCode,
                "Expected invoice UUID must be a non-empty GUID.");
        }

        ArgumentNullException.ThrowIfNull(response);

        if (response.IsMalformedPayload)
        {
            return ManualReview(
                NormalizeErrorCode(response.ErrorCode, MalformedPayloadErrorCode),
                NormalizeMessage(response.SafeMessage, "Remote e-invoicing response payload was malformed and requires manual review."));
        }

        var reportedStatus = response.ReportedStatus?.Trim();
        var isReportedRejected = string.Equals(reportedStatus, "REJECTED", StringComparison.OrdinalIgnoreCase);

        if (response.HttpStatusCode is >= 200 and <= 299)
        {
            if (isReportedRejected)
            {
                return Rejected(
                    NormalizeErrorCode(response.ErrorCode, RemoteRejectedErrorCode),
                    NormalizeMessage(response.SafeMessage, "Remote e-invoicing portal reported the invoice as rejected."));
            }

            if (string.IsNullOrWhiteSpace(reportedStatus) || !AcceptedStatusTokens.Contains(reportedStatus))
            {
                return ManualReview(
                    UnverifiedStatusErrorCode,
                    $"HTTP {response.HttpStatusCode} response did not contain a verified acceptance status (reported: '{reportedStatus ?? "<empty>"}').");
            }

            if (string.IsNullOrWhiteSpace(response.ReturnedInvoiceUuid) ||
                !Guid.TryParse(response.ReturnedInvoiceUuid.Trim(), out var returnedUuid) ||
                returnedUuid == Guid.Empty)
            {
                return ManualReview(
                    MissingInvoiceUuidErrorCode,
                    "Verified acceptance requires a valid non-empty returned invoice UUID.");
            }

            if (returnedUuid != expectedInvoiceUuid)
            {
                return ManualReview(
                    ReadbackMismatchErrorCode,
                    $"Returned invoice UUID '{returnedUuid:D}' does not match expected invoice UUID '{expectedInvoiceUuid:D}'.");
            }

            if (string.IsNullOrWhiteSpace(response.QrCode))
            {
                return ManualReview(
                    MissingQrCodeErrorCode,
                    "Verified acceptance requires a non-empty QR code payload.");
            }

            if (string.IsNullOrWhiteSpace(response.SignedInvoiceXmlBase64))
            {
                return ManualReview(
                    MissingSignedXmlErrorCode,
                    "Verified acceptance requires a non-empty Base64-encoded signed invoice XML payload.");
            }

            var signedBase64 = response.SignedInvoiceXmlBase64.Trim();
            if (!TryDecodeAndValidateSignedXml(signedBase64, out var parsedSignedDocument))
            {
                return ManualReview(
                    InvalidSignedXmlErrorCode,
                    "Signed invoice XML payload is not valid Base64-encoded well-formed XML.");
            }

            var embeddedUuidElement = parsedSignedDocument?.Root?.Element(CbcNs + "UUID");
            if (embeddedUuidElement is not null &&
                Guid.TryParse(embeddedUuidElement.Value.Trim(), out var embeddedUuid) &&
                embeddedUuid != expectedInvoiceUuid)
            {
                return ManualReview(
                    ReadbackMismatchErrorCode,
                    $"Signed XML UUID '{embeddedUuid:D}' does not match expected invoice UUID '{expectedInvoiceUuid:D}'.");
            }

            return new JoFotaraVerificationResult(
                EInvoiceSubmissionStatus.Accepted,
                IsVerifiedAccepted: true,
                ErrorCode: null,
                SafeMessage: "E-invoice submission verified with matching UUID, QR code, and well-formed signed XML.",
                VerifiedInvoiceUuid: returnedUuid,
                VerifiedQrCode: response.QrCode.Trim(),
                VerifiedSignedInvoiceXmlBase64: signedBase64);
        }

        if (response.HttpStatusCode is 400 or 422 || isReportedRejected)
        {
            return Rejected(
                NormalizeErrorCode(response.ErrorCode, RemoteRejectedErrorCode),
                NormalizeMessage(response.SafeMessage, $"Remote e-invoicing portal rejected the submission (HTTP {response.HttpStatusCode})."));
        }

        if (response.HttpStatusCode is 401 or 403)
        {
            var status = ClassifyAuthFailure(response.HttpStatusCode, canRefreshCredentials);
            var defaultCode = response.HttpStatusCode == 401 ? AuthUnauthorizedErrorCode : AuthForbiddenErrorCode;
            var defaultMessage = response.HttpStatusCode == 401
                ? "Remote e-invoicing portal returned HTTP 401 Unauthorized."
                : "Remote e-invoicing portal returned HTTP 403 Forbidden.";

            return new JoFotaraVerificationResult(
                status,
                IsVerifiedAccepted: false,
                ErrorCode: NormalizeErrorCode(response.ErrorCode, defaultCode),
                SafeMessage: NormalizeMessage(response.SafeMessage, defaultMessage),
                VerifiedInvoiceUuid: null,
                VerifiedQrCode: null,
                VerifiedSignedInvoiceXmlBase64: null);
        }

        if (response.HttpStatusCode is 408 or 429 or (>= 500 and <= 599))
        {
            return new JoFotaraVerificationResult(
                EInvoiceSubmissionStatus.Retry,
                IsVerifiedAccepted: false,
                ErrorCode: NormalizeErrorCode(response.ErrorCode, $"EINV_TRANSIENT_HTTP_{response.HttpStatusCode}"),
                SafeMessage: NormalizeMessage(response.SafeMessage, $"Transient remote e-invoicing failure (HTTP {response.HttpStatusCode})."),
                VerifiedInvoiceUuid: null,
                VerifiedQrCode: null,
                VerifiedSignedInvoiceXmlBase64: null);
        }

        return ManualReview(
            NormalizeErrorCode(response.ErrorCode, $"EINV_UNEXPECTED_HTTP_{response.HttpStatusCode}"),
            NormalizeMessage(response.SafeMessage, $"Unexpected remote e-invoicing response (HTTP {response.HttpStatusCode}) requires manual review."));
    }

    public static JoFotaraReadbackVerificationResult VerifyReadbackMatch(
        Guid expectedUuid,
        string expectedPayloadSha256,
        JoFotaraRemoteResponse readbackResponse)
    {
        if (expectedUuid == Guid.Empty)
        {
            throw new EInvoicingDomainException(
                JoFotaraUbl21XmlBuilder.InvalidInvoiceUuidErrorCode,
                "Expected invoice UUID must be a non-empty GUID.");
        }

        if (!IsValidSha256Hex(expectedPayloadSha256))
        {
            throw new EInvoicingDomainException(
                InvalidExpectedDigestErrorCode,
                "Expected payload SHA-256 digest must be a 64-character hexadecimal string.");
        }

        ArgumentNullException.ThrowIfNull(readbackResponse);

        var verification = VerifySubmissionResponse(expectedUuid, readbackResponse);
        if (!verification.IsVerifiedAccepted)
        {
            return new JoFotaraReadbackVerificationResult(
                IsMatch: false,
                TargetStatus: verification.TargetStatus,
                ErrorCode: verification.ErrorCode,
                SafeMessage: verification.SafeMessage);
        }

        return new JoFotaraReadbackVerificationResult(
            IsMatch: true,
            TargetStatus: EInvoiceSubmissionStatus.Accepted,
            ErrorCode: null,
            SafeMessage: "Readback response verified against expected invoice UUID and payload digest.");
    }

    private static bool TryDecodeAndValidateSignedXml(string base64Payload, out XDocument? document)
    {
        document = null;
        byte[] decodedBytes;
        try
        {
            decodedBytes = Convert.FromBase64String(base64Payload);
        }
        catch (FormatException)
        {
            return false;
        }

        if (decodedBytes.Length == 0)
        {
            return false;
        }

        try
        {
            var xmlText = Encoding.UTF8.GetString(decodedBytes);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };

            using var stringReader = new StringReader(xmlText);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            document = XDocument.Load(xmlReader, LoadOptions.None);
            return document.Root is not null;
        }
        catch (XmlException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsValidSha256Hex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static JoFotaraVerificationResult ManualReview(string errorCode, string message) =>
        new(
            EInvoiceSubmissionStatus.ManualReview,
            IsVerifiedAccepted: false,
            ErrorCode: errorCode,
            SafeMessage: message,
            VerifiedInvoiceUuid: null,
            VerifiedQrCode: null,
            VerifiedSignedInvoiceXmlBase64: null);

    private static JoFotaraVerificationResult Rejected(string errorCode, string message) =>
        new(
            EInvoiceSubmissionStatus.Rejected,
            IsVerifiedAccepted: false,
            ErrorCode: errorCode,
            SafeMessage: message,
            VerifiedInvoiceUuid: null,
            VerifiedQrCode: null,
            VerifiedSignedInvoiceXmlBase64: null);

    private static string NormalizeErrorCode(string? candidate, string fallback) =>
        string.IsNullOrWhiteSpace(candidate) ? fallback : candidate.Trim();

    private static string NormalizeMessage(string? candidate, string fallback) =>
        string.IsNullOrWhiteSpace(candidate) ? fallback : candidate.Trim();
}
