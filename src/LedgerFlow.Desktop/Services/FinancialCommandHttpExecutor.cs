using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

internal sealed record FinancialCommandRecoverySpec<TResponse>(
    Guid CommandId,
    string ExpectedCommandType,
    string? ExpectedTargetEntityType,
    long? ExpectedTargetEntityId,
    string OperationDescription,
    Func<CancellationToken, Task<TResponse>> SendAsync,
    Func<HttpResponseMessage, CancellationToken, Task<Exception>> CreateApiExceptionAsync,
    Func<Guid, string, Exception?, Exception> CreateOutcomeUnknownException);

internal static class FinancialCommandHttpExecutor
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<TResponse> ExecuteAsync<TResponse>(
        HttpClient httpClient,
        FinancialCommandRecoverySpec<TResponse> spec,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(spec);

        try
        {
            return await spec.SendAsync(cancellationToken);
        }
        catch (Exception initialFailure) when (FinancialCommandTransportFailure.IsAmbiguous(initialFailure, cancellationToken))
        {
            return await RecoverOutcomeAsync(
                httpClient,
                spec,
                initialFailure,
                cancellationToken);
        }
    }

    private static async Task<TResponse> RecoverOutcomeAsync<TResponse>(
        HttpClient httpClient,
        FinancialCommandRecoverySpec<TResponse> spec,
        Exception initialFailure,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage outcomeResponse;
        try
        {
            outcomeResponse = await httpClient.GetAsync(
                $"/api/v1/commands/{spec.CommandId}",
                cancellationToken);
        }
        catch (Exception recoveryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(recoveryFailure, cancellationToken))
        {
            throw spec.CreateOutcomeUnknownException(
                spec.CommandId,
                $"The {spec.OperationDescription} response and durable command outcome could not be reached.",
                new AggregateException(initialFailure, recoveryFailure));
        }

        using (outcomeResponse)
        {
            if (outcomeResponse.StatusCode == HttpStatusCode.NotFound)
            {
                try
                {
                    return await spec.SendAsync(cancellationToken);
                }
                catch (Exception retryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(retryFailure, cancellationToken))
                {
                    throw spec.CreateOutcomeUnknownException(
                        spec.CommandId,
                        $"The {spec.OperationDescription} outcome remains unknown after a safe same-command retry.",
                        new AggregateException(initialFailure, retryFailure));
                }
            }

            if (!outcomeResponse.IsSuccessStatusCode)
            {
                throw spec.CreateOutcomeUnknownException(
                    spec.CommandId,
                    $"The durable {spec.OperationDescription} command outcome could not be confirmed.",
                    await spec.CreateApiExceptionAsync(outcomeResponse, cancellationToken));
            }

            var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
                cancellationToken: cancellationToken)
                ?? throw spec.CreateOutcomeUnknownException(
                    spec.CommandId,
                    $"The durable {spec.OperationDescription} command outcome response was empty.",
                    null);

            var commandTypeMatches = string.Equals(
                outcome.CommandType,
                spec.ExpectedCommandType,
                StringComparison.Ordinal);
            var statusMatches = string.Equals(
                outcome.Status,
                "Succeeded",
                StringComparison.Ordinal);
            var targetTypeMatches = spec.ExpectedTargetEntityType is null ||
                string.Equals(
                    outcome.TargetEntityType,
                    spec.ExpectedTargetEntityType,
                    StringComparison.Ordinal);
            var targetIdMatches = spec.ExpectedTargetEntityId is null ||
                outcome.TargetEntityId == spec.ExpectedTargetEntityId;

            if (!commandTypeMatches || !statusMatches || !targetTypeMatches || !targetIdMatches)
            {
                throw spec.CreateOutcomeUnknownException(
                    spec.CommandId,
                    $"The durable command outcome does not match this {spec.OperationDescription} request.",
                    null);
            }

            return outcome.Result.Deserialize<TResponse>(WebJsonOptions)
                   ?? throw spec.CreateOutcomeUnknownException(
                       spec.CommandId,
                       $"The durable {spec.OperationDescription} result could not be decoded.",
                       null);
        }
    }
}
