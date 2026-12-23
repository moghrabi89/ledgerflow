using System.Globalization;
using System.Text;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Infrastructure.EInvoicing;

public sealed class JoFotaraExternalSystemConnector(
    IJoFotaraGatewayClient gatewayClient) : IExternalSystemConnector
{
    public const string ConnectorSystemKey = "jofotara";

    private readonly IJoFotaraGatewayClient _gatewayClient =
        gatewayClient ?? throw new ArgumentNullException(nameof(gatewayClient));

    public string SystemKey => ConnectorSystemKey;

    public IntegrationContractVersion ContractVersion { get; } = new(1, 0);

    public async Task<IntegrationConnectorResponse> SendAsync(
        IntegrationConnectorRequest request,
        IntegrationEndpointDescriptor endpoint,
        IntegrationCredential? credential,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(endpoint);

        if (!request.Metadata.TryGetValue("companyId", out var companyIdText) ||
            !long.TryParse(companyIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var companyId))
        {
            return IntegrationConnectorResponse.Failure(
                IntegrationFailureKind.Permanent,
                "EINV_MISSING_COMPANY_ID",
                "JoFotara connector request requires a valid 'companyId' metadata entry.");
        }

        if (!request.Metadata.TryGetValue("invoiceUuid", out var uuidText) ||
            !Guid.TryParse(uuidText, out var invoiceUuid) ||
            invoiceUuid == Guid.Empty)
        {
            return IntegrationConnectorResponse.Failure(
                IntegrationFailureKind.Permanent,
                JoFotaraUbl21XmlBuilder.InvalidInvoiceUuidErrorCode,
                "JoFotara connector request requires a valid 'invoiceUuid' metadata entry.");
        }

        request.Metadata.TryGetValue("payloadSha256Hex", out var payloadSha256Hex);
        var xmlBase64 = request.Payload.IsEmpty
            ? string.Empty
            : Encoding.UTF8.GetString(request.Payload.Span);

        var gatewayRequest = new JoFotaraGatewayRequest(
            companyId,
            endpoint.Environment.ToString(),
            endpoint.BaseUri,
            endpoint.CredentialReference ?? string.Empty,
            invoiceUuid,
            xmlBase64,
            payloadSha256Hex ?? string.Empty,
            request.CorrelationId);

        try
        {
            var isReadback = string.Equals(request.Operation, "readback", StringComparison.OrdinalIgnoreCase);
            var response = isReadback
                ? await _gatewayClient.ReadbackAsync(gatewayRequest, cancellationToken)
                : await _gatewayClient.SubmitAsync(gatewayRequest, cancellationToken);

            var verification = JoFotaraResponseVerifier.VerifySubmissionResponse(
                invoiceUuid,
                new JoFotaraRemoteResponse(
                    response.HttpStatusCode,
                    response.ReportedStatus,
                    response.ReturnedInvoiceUuid,
                    response.QrCode,
                    response.SignedInvoiceXmlBase64,
                    response.ErrorCode,
                    response.SafeMessage,
                    response.IsMalformedPayload));

            if (verification.IsVerifiedAccepted)
            {
                return IntegrationConnectorResponse.Success(
                    new CanonicalExternalReference(SystemKey, invoiceUuid.ToString("D")),
                    remoteAcknowledged: true);
            }

            var failureKind = verification.TargetStatus switch
            {
                EInvoiceSubmissionStatus.Retry => IntegrationFailureKind.TransientTransport,
                EInvoiceSubmissionStatus.Rejected => IntegrationFailureKind.Rejected,
                _ => response.IsMalformedPayload
                    ? IntegrationFailureKind.MalformedResponse
                    : IntegrationFailureKind.Permanent
            };

            return IntegrationConnectorResponse.Failure(
                failureKind,
                verification.ErrorCode,
                verification.SafeMessage);
        }
        catch (TimeoutException)
        {
            return IntegrationConnectorResponse.Failure(
                IntegrationFailureKind.Timeout,
                EInvoicingService.TransientTransportErrorCode,
                "JoFotara gateway request timed out.");
        }
        catch (HttpRequestException)
        {
            return IntegrationConnectorResponse.Failure(
                IntegrationFailureKind.TransientTransport,
                EInvoicingService.TransientTransportErrorCode,
                "Transient HTTP transport error while contacting JoFotara gateway.");
        }
    }
}
