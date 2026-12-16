using System.Buffers;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using LedgerFlow.Application.Integrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace LedgerFlow.Api.Integrations;

public static class IntegrationWebhookAuthenticationDefaults
{
    public const string Scheme = "LedgerFlowIntegrationWebhook";
    public const string Policy = "Integration.Webhook";
    public const string ContextItemKey =
        "LedgerFlow.Integration.ValidatedWebhook";
    public const string EventIdHeader = "X-Integration-Event-ID";
    public const string ContractVersionHeader =
        "X-Integration-Contract-Version";
    public const string TimestampHeader =
        "X-Integration-Timestamp";
    public const string SignatureHeader =
        "X-Integration-Signature";
}

public sealed class IntegrationWebhookAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IntegrationRuntimeEnvironmentContext runtimeEnvironment,
    IIntegrationWebhookDefinitionResolver definitionResolver,
    IIntegrationCredentialProvider credentialProvider,
    TimeProvider timeProvider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(
        options,
        logger,
        encoder)
{
    private WebhookAuthenticationFailure failure =
        WebhookAuthenticationFailure.InvalidCredential;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var systemKey = Request.RouteValues["systemKey"]?.ToString();
        if (string.IsNullOrWhiteSpace(systemKey))
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        IntegrationWebhookDefinition? definition;
        try
        {
            definition = definitionResolver.Resolve(
                systemKey,
                runtimeEnvironment.Environment);
        }
        catch (Exception exception) when (
            exception is ArgumentException or
            InvalidOperationException)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        if (definition is null)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        if (Request.ContentLength is { } contentLength &&
            contentLength > definition.MaxPayloadBytes)
        {
            failure = WebhookAuthenticationFailure.PayloadTooLarge;
            return AuthenticateResult.Fail(
                "Integration webhook payload exceeds the configured limit.");
        }

        if (!TryReadSingleHeader(
                Request.Headers,
                IntegrationWebhookAuthenticationDefaults.EventIdHeader,
                out var eventId) ||
            !TryReadSingleHeader(
                Request.Headers,
                IntegrationWebhookAuthenticationDefaults.ContractVersionHeader,
                out var contractVersionValue) ||
            !TryReadSingleHeader(
                Request.Headers,
                IntegrationWebhookAuthenticationDefaults.TimestampHeader,
                out var timestampValue) ||
            !TryReadSingleHeader(
                Request.Headers,
                IntegrationWebhookAuthenticationDefaults.SignatureHeader,
                out var signatureValue) ||
            !IntegrationContractVersion.TryParse(
                contractVersionValue,
                out var contractVersion) ||
            contractVersion != definition.ContractVersion ||
            !long.TryParse(
                timestampValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var timestampSeconds))
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        DateTimeOffset timestamp;
        try
        {
            timestamp = DateTimeOffset.FromUnixTimeSeconds(
                timestampSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        var now = timeProvider.GetUtcNow();
        var skew = now >= timestamp
            ? now - timestamp
            : timestamp - now;
        if (skew > definition.AllowedClockSkew)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        CanonicalExternalReference externalReference;
        try
        {
            externalReference = new CanonicalExternalReference(
                definition.SystemKey,
                eventId);
        }
        catch (ArgumentException)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        var payload = await ReadPayloadAsync(
            definition.MaxPayloadBytes,
            Context.RequestAborted);
        if (payload is null)
        {
            failure = WebhookAuthenticationFailure.PayloadTooLarge;
            return AuthenticateResult.Fail(
                "Integration webhook payload exceeds the configured limit.");
        }

        if (payload.Length == 0)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        IntegrationCredential? credential;
        try
        {
            credential = await credentialProvider.GetAsync(
                new IntegrationCredentialRequest(
                    definition.SystemKey,
                    definition.CredentialReference,
                    definition.Environment),
                Context.RequestAborted);
        }
        catch (Exception exception) when (
            exception is ArgumentException or
            InvalidOperationException)
        {
            return AuthenticateResult.Fail(
                "Integration webhook authentication failed.");
        }

        using (credential)
        {
            if (credential is null ||
                !string.Equals(
                    credential.Scheme,
                    "HMAC-SHA256",
                    StringComparison.Ordinal))
            {
                return AuthenticateResult.Fail(
                    "Integration webhook authentication failed.");
            }

            if (!VerifySignature(
                    credential.Secret.Span,
                    timestampSeconds,
                    externalReference.ExternalId,
                    contractVersion,
                    payload,
                    signatureValue))
            {
                return AuthenticateResult.Fail(
                    "Integration webhook authentication failed.");
            }
        }

        var validated = new IntegrationValidatedWebhook(
            definition,
            externalReference,
            contractVersion,
            payload,
            Convert.ToHexString(SHA256.HashData(payload)),
            timeProvider.GetUtcNow().UtcDateTime);
        Context.Items[
            IntegrationWebhookAuthenticationDefaults.ContextItemKey] =
            validated;

        var identity = new ClaimsIdentity(
            [
                new Claim(
                    ClaimTypes.NameIdentifier,
                    string.Concat(
                        "integration-webhook:",
                        definition.SystemKey)),
                new Claim(
                    ClaimTypes.Name,
                    definition.SystemKey)
            ],
            Scheme.Name);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(
        AuthenticationProperties properties)
    {
        if (failure == WebhookAuthenticationFailure.PayloadTooLarge)
        {
            Response.StatusCode =
                StatusCodes.Status413PayloadTooLarge;
            return WriteProblemAsync(
                StatusCodes.Status413PayloadTooLarge,
                "Webhook payload too large",
                "The integration webhook payload exceeds the configured limit.",
                "INTEGRATION_WEBHOOK_PAYLOAD_TOO_LARGE");
        }

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return WriteProblemAsync(
            StatusCodes.Status401Unauthorized,
            "Webhook authentication failed",
            "The integration webhook authentication proof is invalid or expired.",
            "INTEGRATION_WEBHOOK_AUTHENTICATION_FAILED");
    }

    protected override Task HandleForbiddenAsync(
        AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return WriteProblemAsync(
            StatusCodes.Status403Forbidden,
            "Webhook authorization failed",
            "The integration webhook is not authorized.",
            "INTEGRATION_WEBHOOK_FORBIDDEN");
    }

    private async Task<byte[]?> ReadPayloadAsync(
        int maxPayloadBytes,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(
            Math.Min(81_920, maxPayloadBytes + 1));
        try
        {
            using var memory = new MemoryStream();
            var total = 0;

            while (true)
            {
                var read = await Request.Body.ReadAsync(
                    buffer.AsMemory(0, buffer.Length),
                    cancellationToken);
                if (read == 0)
                {
                    break;
                }

                total = checked(total + read);
                if (total > maxPayloadBytes)
                {
                    return null;
                }

                await memory.WriteAsync(
                    buffer.AsMemory(0, read),
                    cancellationToken);
            }

            return memory.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(
                buffer,
                clearArray: true);
        }
    }

    private static bool VerifySignature(
        ReadOnlySpan<char> secret,
        long timestampSeconds,
        string externalId,
        IntegrationContractVersion contractVersion,
        byte[] payload,
        string signatureValue)
    {
        const string prefix = "v1=";
        if (!signatureValue.StartsWith(
                prefix,
                StringComparison.Ordinal) ||
            signatureValue.Length != prefix.Length + 64)
        {
            return false;
        }

        byte[] suppliedSignature;
        try
        {
            suppliedSignature = Convert.FromHexString(
                signatureValue[prefix.Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var canonicalPrefix = Encoding.UTF8.GetBytes(
            string.Concat(
                timestampSeconds.ToString(
                    CultureInfo.InvariantCulture),
                "\n",
                externalId,
                "\n",
                contractVersion.ToString(),
                "\n"));
        var signedPayload = new byte[
            canonicalPrefix.Length + payload.Length];
        Buffer.BlockCopy(
            canonicalPrefix,
            0,
            signedPayload,
            0,
            canonicalPrefix.Length);
        Buffer.BlockCopy(
            payload,
            0,
            signedPayload,
            canonicalPrefix.Length,
            payload.Length);

        var key = new byte[
            Encoding.UTF8.GetByteCount(secret)];
        try
        {
            _ = Encoding.UTF8.GetBytes(
                secret,
                key);
            var computed = HMACSHA256.HashData(
                key,
                signedPayload);
            return CryptographicOperations.FixedTimeEquals(
                computed,
                suppliedSignature);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(
                suppliedSignature);
            CryptographicOperations.ZeroMemory(
                signedPayload);
        }
    }

    private static bool TryReadSingleHeader(
        IHeaderDictionary headers,
        string name,
        out string value)
    {
        if (!headers.TryGetValue(
                name,
                out StringValues values) ||
            values.Count != 1 ||
            string.IsNullOrWhiteSpace(values[0]))
        {
            value = string.Empty;
            return false;
        }

        value = values[0]!.Trim();
        return true;
    }

    private Task WriteProblemAsync(
        int statusCode,
        string title,
        string detail,
        string code) =>
        Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = Context.TraceIdentifier
            })
        .ExecuteAsync(Context);

    private enum WebhookAuthenticationFailure
    {
        InvalidCredential = 0,
        PayloadTooLarge = 1
    }
}
