using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Infrastructure.EInvoicing;

public sealed class JoFotaraHttpGatewayClient(
    HttpClient httpClient,
    IIntegrationCredentialProvider credentialProvider) : IJoFotaraGatewayClient
{
    public const string SystemKey = "jofotara";

    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly IIntegrationCredentialProvider _credentialProvider =
        credentialProvider ?? throw new ArgumentNullException(nameof(credentialProvider));

    public Task<JoFotaraGatewayResponse> SubmitAsync(
        JoFotaraGatewayRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendInternalAsync(request, HttpMethod.Post, isReadback: false, cancellationToken);
    }

    public Task<JoFotaraGatewayResponse> ReadbackAsync(
        JoFotaraGatewayRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendInternalAsync(request, HttpMethod.Get, isReadback: true, cancellationToken);
    }

    private async Task<JoFotaraGatewayResponse> SendInternalAsync(
        JoFotaraGatewayRequest request,
        HttpMethod method,
        bool isReadback,
        CancellationToken cancellationToken)
    {
        var environment = ParseEnvironment(request.EnvironmentKey);
        var endpointDescriptor = new IntegrationEndpointDescriptor(
            SystemKey,
            environment,
            request.EndpointUri,
            request.CredentialKey,
            TimeSpan.FromSeconds(30));

        var credentialRequest = new IntegrationCredentialRequest(
            SystemKey,
            request.CredentialKey,
            environment);

        using var credential = await _credentialProvider.GetAsync(credentialRequest, cancellationToken);
        if (credential is null)
        {
            return new JoFotaraGatewayResponse(
                HttpStatusCode: 401,
                ReportedStatus: null,
                ReturnedInvoiceUuid: null,
                QrCode: null,
                SignedInvoiceXmlBase64: null,
                ErrorCode: JoFotaraResponseVerifier.AuthUnauthorizedErrorCode,
                SafeMessage: "JoFotara credentials could not be resolved from the configured credential provider.",
                IsMalformedPayload: false);
        }

        var (clientId, secretKey) = SplitCredentials(credential.Secret.Span);
        var secretsToRedact = new List<ReadOnlyMemory<char>> { credential.Secret };
        if (!string.IsNullOrEmpty(secretKey))
        {
            secretsToRedact.Add(secretKey.AsMemory());
        }

        var targetUri = isReadback
            ? new Uri(endpointDescriptor.BaseUri, $"invoices/{request.InvoiceUuid:D}")
            : endpointDescriptor.BaseUri;

        using var httpRequest = new HttpRequestMessage(method, targetUri);
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        httpRequest.Headers.TryAddWithoutValidation("Client-Id", clientId);
        httpRequest.Headers.TryAddWithoutValidation("Secret-Key", secretKey);
        httpRequest.Headers.TryAddWithoutValidation("X-Correlation-Id", request.CorrelationId.ToString("D"));

        if (!isReadback)
        {
            var bodyJson = JsonSerializer.Serialize(new { invoice = request.InvoiceXmlBase64 });
            httpRequest.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        }

        using var httpResponse = await _httpClient.SendAsync(httpRequest, cancellationToken);
        var statusCode = (int)httpResponse.StatusCode;
        var rawBody = await httpResponse.Content.ReadAsStringAsync(cancellationToken);

        return ParseGatewayResponse(statusCode, rawBody, secretsToRedact);
    }

    private static JoFotaraGatewayResponse ParseGatewayResponse(
        int statusCode,
        string rawBody,
        IReadOnlyList<ReadOnlyMemory<char>> secretsToRedact)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return new JoFotaraGatewayResponse(
                statusCode,
                ReportedStatus: null,
                ReturnedInvoiceUuid: null,
                QrCode: null,
                SignedInvoiceXmlBase64: null,
                ErrorCode: statusCode is >= 200 and <= 299 ? JoFotaraResponseVerifier.MalformedPayloadErrorCode : null,
                SafeMessage: $"JoFotara gateway returned HTTP {statusCode} with an empty response body.",
                IsMalformedPayload: statusCode is >= 200 and <= 299);
        }

        try
        {
            using var document = JsonDocument.Parse(rawBody);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new JoFotaraGatewayResponse(
                    statusCode,
                    ReportedStatus: null,
                    ReturnedInvoiceUuid: null,
                    QrCode: null,
                    SignedInvoiceXmlBase64: null,
                    ErrorCode: JoFotaraResponseVerifier.MalformedPayloadErrorCode,
                    SafeMessage: "JoFotara gateway response was not a JSON object.",
                    IsMalformedPayload: true);
            }

            var root = document.RootElement;
            var reportedStatus = ReadStringProperty(root, "EINV_STATUS", "status", "reportedStatus");
            var returnedUuid = ReadStringProperty(root, "EINV_NUM", "invoiceUuid", "uuid", "returnedInvoiceUuid");
            var qrCode = ReadStringProperty(root, "EINV_QR", "qrCode", "qr");
            var signedXml = ReadStringProperty(root, "EINV_SINGED_INVOICE", "EINV_SIGNED_INVOICE", "signedInvoiceXml", "signedInvoiceXmlBase64");
            var errorCode = ReadStringProperty(root, "errorCode", "code");
            var rawMessage = ReadStringProperty(root, "message", "safeMessage", "error");
            var safeMessage = rawMessage is null
                ? null
                : IntegrationSecretRedactor.RedactKnownSecrets(rawMessage, secretsToRedact);

            return new JoFotaraGatewayResponse(
                statusCode,
                reportedStatus,
                returnedUuid,
                qrCode,
                signedXml,
                errorCode,
                safeMessage,
                IsMalformedPayload: false);
        }
        catch (JsonException)
        {
            return new JoFotaraGatewayResponse(
                statusCode,
                ReportedStatus: null,
                ReturnedInvoiceUuid: null,
                QrCode: null,
                SignedInvoiceXmlBase64: null,
                ErrorCode: JoFotaraResponseVerifier.MalformedPayloadErrorCode,
                SafeMessage: $"JoFotara gateway returned malformed JSON (HTTP {statusCode}).",
                IsMalformedPayload: true);
        }
    }

    private static string? ReadStringProperty(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString();
                }
            }
        }

        return null;
    }

    private static (string ClientId, string SecretKey) SplitCredentials(ReadOnlySpan<char> secret)
    {
        var separatorIndex = secret.IndexOf(':');
        if (separatorIndex <= 0 || separatorIndex >= secret.Length - 1)
        {
            throw new EInvoicingDomainException(
                JoFotaraResponseVerifier.AuthUnauthorizedErrorCode,
                "JoFotara credential must be formatted as 'Client-Id:Secret-Key'.");
        }

        var clientId = new string(secret[..separatorIndex]).Trim();
        var secretKey = new string(secret[(separatorIndex + 1)..]).Trim();
        return (clientId, secretKey);
    }

    private static IntegrationEnvironment ParseEnvironment(string environmentKey) =>
        environmentKey.Trim().ToLowerInvariant() switch
        {
            "development" or "dev" => IntegrationEnvironment.Development,
            "test" => IntegrationEnvironment.Test,
            "staging" or "sandbox" => IntegrationEnvironment.Staging,
            "production" or "prod" => IntegrationEnvironment.Production,
            _ => IntegrationEnvironment.Production
        };
}
