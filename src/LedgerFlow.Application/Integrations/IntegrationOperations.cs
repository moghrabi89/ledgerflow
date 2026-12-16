using System.Security.Cryptography;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Integrations;

public sealed class IntegrationOperationsActor
{
    public IntegrationOperationsActor(
        long companyId,
        long userId,
        IEnumerable<string> permissions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(companyId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(userId, 1);
        ArgumentNullException.ThrowIfNull(permissions);

        CompanyId = companyId;
        UserId = userId;
        Permissions = permissions.ToHashSet(StringComparer.Ordinal);
    }

    public long CompanyId { get; }

    public long UserId { get; }

    public IReadOnlySet<string> Permissions { get; }

    public bool HasPermission(string permission) =>
        Permissions.Contains(permission);
}

public sealed class IntegrationWebhookDefinition
{
    public IntegrationWebhookDefinition(
        long companyId,
        string systemKey,
        IntegrationEnvironment environment,
        IntegrationContractVersion contractVersion,
        string credentialReference,
        int maxPayloadBytes,
        TimeSpan allowedClockSkew)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(companyId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPayloadBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            maxPayloadBytes,
            5 * 1024 * 1024);

        if (allowedClockSkew <= TimeSpan.Zero ||
            allowedClockSkew > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(
                nameof(allowedClockSkew),
                "Webhook clock skew must be greater than zero and no more than fifteen minutes.");
        }

        var credential = new IntegrationCredentialRequest(
            systemKey,
            credentialReference,
            environment);

        CompanyId = companyId;
        SystemKey = credential.SystemKey;
        Environment = environment;
        ContractVersion = contractVersion;
        CredentialReference = credential.CredentialReference;
        MaxPayloadBytes = maxPayloadBytes;
        AllowedClockSkew = allowedClockSkew;
    }

    public long CompanyId { get; }

    public string SystemKey { get; }

    public IntegrationEnvironment Environment { get; }

    public IntegrationContractVersion ContractVersion { get; }

    public string CredentialReference { get; }

    public int MaxPayloadBytes { get; }

    public TimeSpan AllowedClockSkew { get; }

    public override string ToString() =>
        $"IntegrationWebhookDefinition {{ CompanyId = {CompanyId}, SystemKey = {SystemKey}, Environment = {Environment}, ContractVersion = {ContractVersion}, CredentialReference = [REDACTED_REFERENCE], MaxPayloadBytes = {MaxPayloadBytes}, AllowedClockSkew = {AllowedClockSkew} }}";
}

public interface IIntegrationWebhookDefinitionResolver
{
    IntegrationWebhookDefinition? Resolve(
        string systemKey,
        IntegrationEnvironment environment);
}

public enum IntegrationOperationStatus
{
    Succeeded = 0,
    Forbidden = 1,
    NotFound = 2,
    NotConfigured = 3,
    Conflict = 4,
    ValidationFailed = 5
}

public sealed record IntegrationOperationResult<T>(
    IntegrationOperationStatus Status,
    T? Value,
    string? FailureCode);

public static class IntegrationOperationResults
{
    public static IntegrationOperationResult<T> Success<T>(
        T value) =>
        new(
            IntegrationOperationStatus.Succeeded,
            value,
            null);

    public static IntegrationOperationResult<T> Failure<T>(
        IntegrationOperationStatus status,
        string failureCode) =>
        new(
            status,
            default,
            failureCode);
}

public sealed record IntegrationRuntimeStatusSnapshot(
    string SystemKey,
    IntegrationEnvironment Environment,
    bool EndpointConfigured,
    Uri? BaseUri,
    int? TimeoutSeconds,
    bool CredentialConfigured,
    bool ConnectorRegistered,
    IntegrationContractVersion? ConnectorContractVersion,
    bool WebhookConfigured,
    IntegrationContractVersion? WebhookContractVersion,
    int? WebhookMaxPayloadBytes,
    int? WebhookAllowedClockSkewSeconds);

public sealed class IntegrationOperationsService(
    IIntegrationStateStore stateStore,
    IIntegrationEndpointResolver endpointResolver,
    IIntegrationConnectorResolver connectorResolver,
    IIntegrationWebhookDefinitionResolver webhookDefinitionResolver,
    IntegrationExecutionService executionService)
{
    public IntegrationOperationResult<IntegrationRuntimeStatusSnapshot> GetStatus(
        IntegrationOperationsActor actor,
        string systemKey,
        IntegrationEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.SettingsManage))
        {
            return IntegrationOperationResults.Failure<IntegrationRuntimeStatusSnapshot>(
                IntegrationOperationStatus.Forbidden,
                "INTEGRATION_PERMISSION_DENIED");
        }

        try
        {
            var connector = connectorResolver.Resolve(systemKey);
            IntegrationEndpointDescriptor? endpoint = null;
            try
            {
                endpoint = endpointResolver.Resolve(systemKey, environment);
            }
            catch (KeyNotFoundException)
            {
            }

            var webhook = webhookDefinitionResolver.Resolve(
                systemKey,
                environment);

            if (connector is null &&
                endpoint is null &&
                webhook is null)
            {
                return IntegrationOperationResults.Failure<IntegrationRuntimeStatusSnapshot>(
                    IntegrationOperationStatus.NotFound,
                    "INTEGRATION_NOT_CONFIGURED");
            }

            var normalizedSystemKey =
                endpoint?.SystemKey ??
                webhook?.SystemKey ??
                connector?.SystemKey ??
                throw new InvalidOperationException(
                    "Integration status resolution did not produce a system key.");

            return IntegrationOperationResults.Success<IntegrationRuntimeStatusSnapshot>(
                new IntegrationRuntimeStatusSnapshot(
                    normalizedSystemKey,
                    environment,
                    endpoint is not null,
                    endpoint?.BaseUri,
                    endpoint is null
                        ? null
                        : checked((int)endpoint.Timeout.TotalSeconds),
                    endpoint?.CredentialReference is not null,
                    connector is not null,
                    connector?.ContractVersion,
                    webhook is not null,
                    webhook?.ContractVersion,
                    webhook?.MaxPayloadBytes,
                    webhook is null
                        ? null
                        : checked((int)webhook.AllowedClockSkew.TotalSeconds)));
        }
        catch (ArgumentException)
        {
            return IntegrationOperationResults.Failure<IntegrationRuntimeStatusSnapshot>(
                IntegrationOperationStatus.ValidationFailed,
                "INTEGRATION_SYSTEM_INVALID");
        }
        catch (InvalidOperationException)
        {
            return IntegrationOperationResults.Failure<IntegrationRuntimeStatusSnapshot>(
                IntegrationOperationStatus.ValidationFailed,
                "INTEGRATION_CONFIGURATION_INVALID");
        }
    }

    public async Task<IntegrationOperationResult<IntegrationOutboxSnapshot>> GetOutboxAsync(
        IntegrationOperationsActor actor,
        long outboxMessageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentOutOfRangeException.ThrowIfLessThan(outboxMessageId, 1);

        if (!actor.HasPermission(PermissionKeys.SettingsManage))
        {
            return IntegrationOperationResults.Failure<IntegrationOutboxSnapshot>(
                IntegrationOperationStatus.Forbidden,
                "INTEGRATION_PERMISSION_DENIED");
        }

        var snapshot = await stateStore.GetOutboxAsync(
            actor.CompanyId,
            outboxMessageId,
            cancellationToken);

        return snapshot is null
            ? IntegrationOperationResults.Failure<IntegrationOutboxSnapshot>(
                IntegrationOperationStatus.NotFound,
                "INTEGRATION_OUTBOX_NOT_FOUND")
            : IntegrationOperationResults.Success<IntegrationOutboxSnapshot>(snapshot);
    }

    public async Task<IntegrationOperationResult<IntegrationExecutionResult>> ExecuteOutboxAsync(
        IntegrationOperationsActor actor,
        long outboxMessageId,
        IntegrationEnvironment environment,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentOutOfRangeException.ThrowIfLessThan(outboxMessageId, 1);

        if (!actor.HasPermission(PermissionKeys.SettingsManage))
        {
            return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                IntegrationOperationStatus.Forbidden,
                "INTEGRATION_PERMISSION_DENIED");
        }

        var snapshot = await stateStore.GetOutboxAsync(
            actor.CompanyId,
            outboxMessageId,
            cancellationToken);
        if (snapshot is null)
        {
            return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                IntegrationOperationStatus.NotFound,
                "INTEGRATION_OUTBOX_NOT_FOUND");
        }

        try
        {
            if (connectorResolver.Resolve(snapshot.SystemKey) is null)
            {
                return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                    IntegrationOperationStatus.NotConfigured,
                    "INTEGRATION_CONNECTOR_NOT_CONFIGURED");
            }

            _ = endpointResolver.Resolve(
                snapshot.SystemKey,
                environment);
        }
        catch (KeyNotFoundException)
        {
            return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                IntegrationOperationStatus.NotConfigured,
                "INTEGRATION_ENDPOINT_NOT_CONFIGURED");
        }
        catch (ArgumentException)
        {
            return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                IntegrationOperationStatus.ValidationFailed,
                "INTEGRATION_CONFIGURATION_INVALID");
        }
        catch (InvalidOperationException)
        {
            return IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                IntegrationOperationStatus.ValidationFailed,
                "INTEGRATION_CONFIGURATION_INVALID");
        }

        var execution = await executionService.ExecuteAsync(
            actor.CompanyId,
            outboxMessageId,
            environment,
            cancellationToken);

        return execution.Status switch
        {
            IntegrationExecutionStatus.Delivered or
            IntegrationExecutionStatus.RetryScheduled or
            IntegrationExecutionStatus.DeadLettered =>
                IntegrationOperationResults.Success<IntegrationExecutionResult>(
                    execution),
            IntegrationExecutionStatus.NotFound =>
                IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                    IntegrationOperationStatus.NotFound,
                    "INTEGRATION_OUTBOX_NOT_FOUND"),
            IntegrationExecutionStatus.NotReady or
            IntegrationExecutionStatus.AlreadyTerminal =>
                IntegrationOperationResults.Failure<IntegrationExecutionResult>(
                    IntegrationOperationStatus.Conflict,
                    "INTEGRATION_OUTBOX_NOT_EXECUTABLE"),
            _ => throw new InvalidOperationException(
                "Unknown integration execution status.")
        };
    }
}

public sealed class IntegrationValidatedWebhook
{
    private readonly byte[] payload;

    public IntegrationValidatedWebhook(
        IntegrationWebhookDefinition definition,
        CanonicalExternalReference externalReference,
        IntegrationContractVersion contractVersion,
        ReadOnlyMemory<byte> payload,
        string payloadHashSha256,
        DateTime receivedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(externalReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadHashSha256);

        Definition = definition;
        ExternalReference = externalReference;
        ContractVersion = contractVersion;
        this.payload = payload.ToArray();
        PayloadHashSha256 = payloadHashSha256;
        ReceivedAtUtc = receivedAtUtc;
    }

    public IntegrationWebhookDefinition Definition { get; }

    public CanonicalExternalReference ExternalReference { get; }

    public IntegrationContractVersion ContractVersion { get; }

    public ReadOnlyMemory<byte> Payload => payload;

    public string PayloadHashSha256 { get; }

    public DateTime ReceivedAtUtc { get; }

    public override string ToString() =>
        $"IntegrationValidatedWebhook {{ SystemKey = {Definition.SystemKey}, ContractVersion = {ContractVersion}, PayloadBytes = {payload.Length}, ExternalReference = [REDACTED_REFERENCE] }}";
}

public enum IntegrationWebhookReceiveStatus
{
    Accepted = 0,
    Duplicate = 1,
    Rejected = 2
}

public sealed record IntegrationWebhookReceiveResult(
    IntegrationWebhookReceiveStatus Status,
    long? InboxMessageId,
    string? FailureCode);

public sealed class IntegrationWebhookReceiverService(
    IIntegrationStateStore stateStore,
    IIntegrationContractCompatibilityPolicy compatibilityPolicy)
{
    public async Task<IntegrationWebhookReceiveResult> ReceiveAsync(
        IntegrationValidatedWebhook webhook,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);

        if (correlationId == Guid.Empty ||
            !string.Equals(
                webhook.Definition.SystemKey,
                webhook.ExternalReference.SystemKey,
                StringComparison.Ordinal) ||
            !compatibilityPolicy.IsCompatible(
                webhook.Definition.ContractVersion,
                webhook.ContractVersion) ||
            webhook.Payload.IsEmpty ||
            webhook.Payload.Length > webhook.Definition.MaxPayloadBytes ||
            !string.Equals(
                webhook.PayloadHashSha256,
                Convert.ToHexString(SHA256.HashData(webhook.Payload.Span)),
                StringComparison.Ordinal))
        {
            return new IntegrationWebhookReceiveResult(
                IntegrationWebhookReceiveStatus.Rejected,
                null,
                "INTEGRATION_WEBHOOK_INVALID");
        }

        var write = await stateStore.TryAddInboxAsync(
            new IntegrationInboxWrite(
                webhook.Definition.CompanyId,
                webhook.Definition.SystemKey,
                webhook.ExternalReference.ExternalId,
                webhook.ExternalReference.IdentityKeySha256,
                correlationId,
                webhook.ContractVersion,
                webhook.Payload.ToArray(),
                webhook.PayloadHashSha256,
                webhook.ReceivedAtUtc),
            cancellationToken);

        var status = write.Status == IntegrationStateWriteStatus.Recorded
            ? IntegrationWebhookReceiveStatus.Accepted
            : IntegrationWebhookReceiveStatus.Duplicate;

        await stateStore.AppendAuditAsync(
            new IntegrationAuditWrite(
                webhook.Definition.CompanyId,
                correlationId,
                webhook.Definition.SystemKey,
                status == IntegrationWebhookReceiveStatus.Accepted
                    ? "WEBHOOK_STAGED"
                    : "WEBHOOK_DUPLICATE",
                "InboxMessage",
                write.Id,
                webhook.PayloadHashSha256,
                null,
                webhook.ReceivedAtUtc),
            cancellationToken);

        return new IntegrationWebhookReceiveResult(
            status,
            write.Id,
            null);
    }
}
