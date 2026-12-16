using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Application.Integrations;

public interface IIntegrationConnectorResolver
{
    IExternalSystemConnector? Resolve(string systemKey);
}

public sealed class IntegrationConnectorRegistry : IIntegrationConnectorResolver
{
    private readonly IReadOnlyDictionary<string, IExternalSystemConnector> connectors;

    public IntegrationConnectorRegistry(IEnumerable<IExternalSystemConnector> connectors)
    {
        ArgumentNullException.ThrowIfNull(connectors);

        var resolved = new Dictionary<string, IExternalSystemConnector>(StringComparer.Ordinal);
        foreach (var connector in connectors)
        {
            ArgumentNullException.ThrowIfNull(connector);
            var systemKey = IntegrationIdentifiers.NormalizeSystemKey(connector.SystemKey);
            if (!resolved.TryAdd(systemKey, connector))
            {
                throw new InvalidOperationException(
                    $"More than one integration connector is registered for system '{systemKey}'.");
            }
        }

        this.connectors = resolved;
    }

    public IExternalSystemConnector? Resolve(string systemKey)
    {
        var normalized = IntegrationIdentifiers.NormalizeSystemKey(systemKey);
        return connectors.GetValueOrDefault(normalized);
    }
}

public enum IntegrationExecutionStatus
{
    Delivered = 0,
    RetryScheduled = 1,
    DeadLettered = 2,
    NotFound = 3,
    NotReady = 4,
    AlreadyTerminal = 5
}

public sealed record IntegrationExecutionResult(
    IntegrationExecutionStatus Status,
    long OutboxMessageId,
    int AttemptNumber,
    IntegrationFailureKind? FailureKind,
    string? FailureCode,
    DateTime? NextAttemptAtUtc);

public static class IntegrationExecutionFailureCodes
{
    public const string ConnectorNotRegistered = "CONNECTOR_NOT_REGISTERED";
    public const string EndpointResolutionFailed = "ENDPOINT_RESOLUTION_FAILED";
    public const string EndpointSystemMismatch = "ENDPOINT_SYSTEM_MISMATCH";
    public const string ContractMismatch = "CONTRACT_MISMATCH";
    public const string CredentialUnavailable = "CREDENTIAL_UNAVAILABLE";
    public const string CredentialResolutionFailed = "CREDENTIAL_RESOLUTION_FAILED";
    public const string ConnectorTimeout = "CONNECTOR_TIMEOUT";
    public const string ConnectorException = "CONNECTOR_EXCEPTION";
    public const string MalformedResponse = "MALFORMED_RESPONSE";
    public const string ExecutionCancelled = "EXECUTION_CANCELLED";
    public const string RemoteFailure = "REMOTE_FAILURE";
}

public sealed class IntegrationExecutionService(
    IIntegrationStateStore stateStore,
    IIntegrationConnectorResolver connectorResolver,
    IIntegrationEndpointResolver endpointResolver,
    IIntegrationCredentialProvider credentialProvider,
    IIntegrationContractCompatibilityPolicy compatibilityPolicy,
    IntegrationRetryPolicy retryPolicy,
    TimeProvider timeProvider)
{
    public async Task<IntegrationExecutionResult> ExecuteAsync(
        long companyId,
        long outboxMessageId,
        IntegrationEnvironment environment,
        CancellationToken cancellationToken)
    {
        var startedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var start = await stateStore.TryStartOutboxAttemptAsync(
            companyId,
            outboxMessageId,
            startedAtUtc,
            cancellationToken);

        if (start.Status != IntegrationOutboxStartStatus.Started)
        {
            return start.Status switch
            {
                IntegrationOutboxStartStatus.NotFound =>
                    new IntegrationExecutionResult(
                        IntegrationExecutionStatus.NotFound,
                        outboxMessageId,
                        0,
                        null,
                        null,
                        null),
                IntegrationOutboxStartStatus.NotReady =>
                    new IntegrationExecutionResult(
                        IntegrationExecutionStatus.NotReady,
                        outboxMessageId,
                        0,
                        null,
                        null,
                        null),
                IntegrationOutboxStartStatus.Terminal =>
                    new IntegrationExecutionResult(
                        IntegrationExecutionStatus.AlreadyTerminal,
                        outboxMessageId,
                        0,
                        null,
                        null,
                        null),
                _ => throw new InvalidOperationException(
                    "Unknown integration outbox start status.")
            };
        }

        var dispatch = start.Dispatch
            ?? throw new InvalidOperationException(
                "Started integration outbox attempt did not include dispatch state.");

        IExternalSystemConnector? connector;
        try
        {
            connector = connectorResolver.Resolve(dispatch.SystemKey);
        }
        catch (Exception)
        {
            return await CompleteFailureAsync(
                dispatch,
                IntegrationFailureKind.Permanent,
                IntegrationExecutionFailureCodes.ConnectorNotRegistered,
                responseHashSha256: null,
                remoteExternalId: null,
                forcePermanent: true,
                cancellationToken);
        }

        if (connector is null)
        {
            return await CompleteFailureAsync(
                dispatch,
                IntegrationFailureKind.Permanent,
                IntegrationExecutionFailureCodes.ConnectorNotRegistered,
                responseHashSha256: null,
                remoteExternalId: null,
                forcePermanent: true,
                cancellationToken);
        }

        if (!compatibilityPolicy.IsCompatible(
                dispatch.ContractVersion,
                connector.ContractVersion))
        {
            return await CompleteFailureAsync(
                dispatch,
                IntegrationFailureKind.ContractMismatch,
                IntegrationExecutionFailureCodes.ContractMismatch,
                responseHashSha256: null,
                remoteExternalId: null,
                forcePermanent: true,
                cancellationToken);
        }

        IntegrationEndpointDescriptor endpoint;
        try
        {
            endpoint = endpointResolver.Resolve(dispatch.SystemKey, environment);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CompleteCancellationAsync(dispatch);
            throw;
        }
        catch (Exception)
        {
            return await CompleteFailureAsync(
                dispatch,
                IntegrationFailureKind.Permanent,
                IntegrationExecutionFailureCodes.EndpointResolutionFailed,
                responseHashSha256: null,
                remoteExternalId: null,
                forcePermanent: true,
                cancellationToken);
        }

        if (!string.Equals(
                endpoint.SystemKey,
                dispatch.SystemKey,
                StringComparison.Ordinal))
        {
            return await CompleteFailureAsync(
                dispatch,
                IntegrationFailureKind.ContractMismatch,
                IntegrationExecutionFailureCodes.EndpointSystemMismatch,
                responseHashSha256: null,
                remoteExternalId: null,
                forcePermanent: true,
                cancellationToken);
        }

        IntegrationCredential? credential = null;
        try
        {
            if (endpoint.CredentialReference is not null)
            {
                try
                {
                    credential = await credentialProvider.GetAsync(
                        new IntegrationCredentialRequest(
                            dispatch.SystemKey,
                            endpoint.CredentialReference,
                            environment),
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await CompleteCancellationAsync(dispatch);
                    throw;
                }
                catch (Exception)
                {
                    return await CompleteFailureAsync(
                        dispatch,
                        IntegrationFailureKind.Authentication,
                        IntegrationExecutionFailureCodes.CredentialResolutionFailed,
                        responseHashSha256: null,
                        remoteExternalId: null,
                        forcePermanent: true,
                        cancellationToken);
                }

                if (credential is null)
                {
                    return await CompleteFailureAsync(
                        dispatch,
                        IntegrationFailureKind.Authentication,
                        IntegrationExecutionFailureCodes.CredentialUnavailable,
                        responseHashSha256: null,
                        remoteExternalId: null,
                        forcePermanent: true,
                        cancellationToken);
                }
            }

            var request = new IntegrationConnectorRequest(
                dispatch.Operation,
                dispatch.CorrelationId,
                dispatch.ContractVersion,
                externalReference: null,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["IDEMPOTENCY_KEY_SHA256"] = dispatch.IdempotencyKeySha256,
                    ["PAYLOAD_SHA256"] = dispatch.PayloadHashSha256,
                    ["ATTEMPT_NUMBER"] = dispatch.AttemptNumber.ToString(
                        System.Globalization.CultureInfo.InvariantCulture)
                },
                dispatch.Payload);

            IntegrationConnectorResponse response;
            using var timeout = new CancellationTokenSource(endpoint.Timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);

            try
            {
                response = await connector.SendAsync(
                    request,
                    endpoint,
                    credential,
                    linked.Token);
            }
            catch (OperationCanceledException) when (
                !cancellationToken.IsCancellationRequested &&
                timeout.IsCancellationRequested)
            {
                return await CompleteFailureAsync(
                    dispatch,
                    IntegrationFailureKind.Timeout,
                    IntegrationExecutionFailureCodes.ConnectorTimeout,
                    responseHashSha256: null,
                    remoteExternalId: null,
                    forcePermanent: false,
                    CancellationToken.None);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await CompleteCancellationAsync(dispatch);
                throw;
            }
            catch (Exception)
            {
                return await CompleteFailureAsync(
                    dispatch,
                    IntegrationFailureKind.Permanent,
                    IntegrationExecutionFailureCodes.ConnectorException,
                    responseHashSha256: null,
                    remoteExternalId: null,
                    forcePermanent: true,
                    CancellationToken.None);
            }

            var responseHash = ComputeResponseHash(response);
            if (!IsResponseContractValid(dispatch, response))
            {
                return await CompleteFailureAsync(
                    dispatch,
                    IntegrationFailureKind.MalformedResponse,
                    IntegrationExecutionFailureCodes.MalformedResponse,
                    responseHash,
                    remoteExternalId: null,
                    forcePermanent: true,
                    cancellationToken);
            }

            if (response.Succeeded)
            {
                var remoteExternalId = response.ExternalReference?.ExternalId;
                var completion = new IntegrationOutboxCompletion(
                    dispatch.CompanyId,
                    dispatch.Id,
                    dispatch.AttemptNumber,
                    timeProvider.GetUtcNow().UtcDateTime,
                    IntegrationOutboxCompletionKind.Delivered,
                    null,
                    null,
                    RemoteAcknowledged: true,
                    remoteExternalId,
                    responseHash,
                    NextAttemptAtUtc: null);

                await RequireAppliedCompletionAsync(
                    completion,
                    cancellationToken);

                return new IntegrationExecutionResult(
                    IntegrationExecutionStatus.Delivered,
                    dispatch.Id,
                    dispatch.AttemptNumber,
                    null,
                    null,
                    null);
            }

            return await CompleteFailureAsync(
                dispatch,
                response.FailureKind,
                response.FailureCode ?? FailureCodeFor(response.FailureKind),
                responseHash,
                response.ExternalReference?.ExternalId,
                forcePermanent: false,
                cancellationToken);
        }
        finally
        {
            credential?.Dispose();
        }
    }

    private async Task<IntegrationExecutionResult> CompleteFailureAsync(
        IntegrationOutboxDispatch dispatch,
        IntegrationFailureKind failureKind,
        string failureCode,
        string? responseHashSha256,
        string? remoteExternalId,
        bool forcePermanent,
        CancellationToken cancellationToken)
    {
        var completedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var canRetry =
            !forcePermanent &&
            dispatch.AttemptNumber < dispatch.MaxAttempts &&
            retryPolicy.ShouldRetry(failureKind, dispatch.AttemptNumber);

        DateTime? nextAttemptAtUtc = null;
        var completionKind = IntegrationOutboxCompletionKind.PermanentFailure;
        var resultStatus = IntegrationExecutionStatus.DeadLettered;

        if (canRetry)
        {
            var delay = retryPolicy.DelayBeforeAttempt(
                dispatch.AttemptNumber + 1);
            nextAttemptAtUtc = completedAtUtc.Add(delay);
            completionKind = IntegrationOutboxCompletionKind.RetryableFailure;
            resultStatus = IntegrationExecutionStatus.RetryScheduled;
        }

        var completion = new IntegrationOutboxCompletion(
            dispatch.CompanyId,
            dispatch.Id,
            dispatch.AttemptNumber,
            completedAtUtc,
            completionKind,
            failureKind,
            failureCode,
            RemoteAcknowledged: false,
            remoteExternalId,
            responseHashSha256,
            nextAttemptAtUtc);

        await RequireAppliedCompletionAsync(
            completion,
            cancellationToken);

        return new IntegrationExecutionResult(
            resultStatus,
            dispatch.Id,
            dispatch.AttemptNumber,
            failureKind,
            failureCode,
            nextAttemptAtUtc);
    }

    private async Task CompleteCancellationAsync(
        IntegrationOutboxDispatch dispatch)
    {
        await CompleteFailureAsync(
            dispatch,
            IntegrationFailureKind.TransientTransport,
            IntegrationExecutionFailureCodes.ExecutionCancelled,
            responseHashSha256: null,
            remoteExternalId: null,
            forcePermanent: false,
            CancellationToken.None);
    }

    private async Task RequireAppliedCompletionAsync(
        IntegrationOutboxCompletion completion,
        CancellationToken cancellationToken)
    {
        var status = await stateStore.CompleteOutboxAttemptAsync(
            completion,
            cancellationToken);

        if (status != IntegrationOutboxCompletionStatus.Applied)
        {
            throw new InvalidOperationException(
                $"Integration outbox completion failed with state '{status}'.");
        }
    }

    private static bool IsResponseContractValid(
        IntegrationOutboxDispatch dispatch,
        IntegrationConnectorResponse response)
    {
        if (response.Succeeded != response.RemoteAcknowledged)
        {
            return false;
        }

        return response.ExternalReference is null ||
            string.Equals(
                response.ExternalReference.SystemKey,
                dispatch.SystemKey,
                StringComparison.Ordinal);
    }

    private static string ComputeResponseHash(
        IntegrationConnectorResponse response)
    {
        var externalIdentity = response.ExternalReference?.IdentityKeySha256 ?? string.Empty;
        var canonical = string.Join(
            "|",
            response.Succeeded ? "1" : "0",
            response.RemoteAcknowledged ? "1" : "0",
            ((byte)response.FailureKind).ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            response.FailureCode ?? string.Empty,
            externalIdentity);

        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string FailureCodeFor(
        IntegrationFailureKind failureKind) =>
        failureKind switch
        {
            IntegrationFailureKind.Timeout => "REMOTE_TIMEOUT",
            IntegrationFailureKind.TransientTransport => "REMOTE_TRANSPORT",
            IntegrationFailureKind.RemoteUnavailable => "REMOTE_UNAVAILABLE",
            IntegrationFailureKind.RateLimited => "REMOTE_RATE_LIMITED",
            IntegrationFailureKind.Authentication => "REMOTE_AUTHENTICATION",
            IntegrationFailureKind.Authorization => "REMOTE_AUTHORIZATION",
            IntegrationFailureKind.ContractMismatch => "REMOTE_CONTRACT_MISMATCH",
            IntegrationFailureKind.MalformedResponse => "REMOTE_MALFORMED_RESPONSE",
            IntegrationFailureKind.Rejected => "REMOTE_REJECTED",
            IntegrationFailureKind.Duplicate => "REMOTE_DUPLICATE",
            IntegrationFailureKind.Permanent => "REMOTE_PERMANENT_FAILURE",
            _ => IntegrationExecutionFailureCodes.RemoteFailure
        };
}
