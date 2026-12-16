using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPaymentsApiClient
{
    void SetAccessToken(string accessToken);

    Task<VoucherDocumentPrintModelResponse> GetPrintModelAsync(
        long voucherId,
        CancellationToken cancellationToken);

    Task<VoucherResponse> CreateDraftAsync(
        CreatePaymentDraftRequest request,
        CancellationToken cancellationToken);

    Task<VoucherResponse> ReplaceDraftAsync(
        long voucherId,
        ReplaceVoucherDraftRequest request,
        CancellationToken cancellationToken);

    Task DiscardDraftAsync(
        long voucherId,
        VoucherDraftDiscardRequest request,
        CancellationToken cancellationToken);

    Task<VoucherPostResponse> PostAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken);

    Task<VoucherReversalResponse> ReverseAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken);
}

public sealed class PaymentsApiClient(HttpClient httpClient) : IPaymentsApiClient
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<VoucherDocumentPrintModelResponse> GetPrintModelAsync(
        long voucherId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/payments/{voucherId}/print-model",
            cancellationToken);
        return await ReadRequiredAsync<VoucherDocumentPrintModelResponse>(
            response,
            cancellationToken);
    }

    public async Task<VoucherResponse> CreateDraftAsync(
        CreatePaymentDraftRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/payments",
            request,
            cancellationToken);
        return await ReadRequiredAsync<VoucherResponse>(response, cancellationToken);
    }

    public async Task<VoucherResponse> ReplaceDraftAsync(
        long voucherId,
        ReplaceVoucherDraftRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/vouchers/{voucherId}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<VoucherResponse>(response, cancellationToken);
    }

    public async Task DiscardDraftAsync(
        long voucherId,
        VoucherDraftDiscardRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/vouchers/{voucherId}/discard",
            request,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }
    }

    public async Task<VoucherPostResponse> PostAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await SendPostAsync(voucherId, request, cancellationToken);
        }
        catch (Exception initialFailure) when (FinancialCommandTransportFailure.IsAmbiguous(initialFailure, cancellationToken))
        {
            return await RecoverPostOutcomeAsync(
                voucherId,
                request,
                initialFailure,
                cancellationToken);
        }
    }

    private async Task<VoucherPostResponse> SendPostAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/vouchers/{voucherId}/post",
            request,
            cancellationToken);
        return await ReadRequiredAsync<VoucherPostResponse>(response, cancellationToken);
    }

    private async Task<VoucherPostResponse> RecoverPostOutcomeAsync(
        long voucherId,
        PostVoucherRequest request,
        Exception initialFailure,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage outcomeResponse;
        try
        {
            outcomeResponse = await httpClient.GetAsync(
                $"/api/v1/commands/{request.CommandId}",
                cancellationToken);
        }
        catch (Exception recoveryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(recoveryFailure, cancellationToken))
        {
            throw new PaymentOutcomeUnknownException(
                request.CommandId,
                "The Payment posting response and durable command outcome could not be reached.",
                new AggregateException(initialFailure, recoveryFailure));
        }

        using (outcomeResponse)
        {
            if (outcomeResponse.StatusCode == HttpStatusCode.NotFound)
            {
                try
                {
                    return await SendPostAsync(voucherId, request, cancellationToken);
                }
                catch (Exception retryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(retryFailure, cancellationToken))
                {
                    throw new PaymentOutcomeUnknownException(
                        request.CommandId,
                        "The Payment posting outcome remains unknown after a safe same-command retry.",
                        new AggregateException(initialFailure, retryFailure));
                }
            }

            if (!outcomeResponse.IsSuccessStatusCode)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable Payment command outcome could not be confirmed.",
                    await CreateExceptionAsync(outcomeResponse, cancellationToken));
            }

            var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
                cancellationToken: cancellationToken)
                ?? throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable Payment command outcome response was empty.");

            if (!string.Equals(outcome.CommandType, "PostPaymentVoucher", StringComparison.Ordinal) ||
                !string.Equals(outcome.Status, "Succeeded", StringComparison.Ordinal) ||
                !string.Equals(outcome.TargetEntityType, "Voucher", StringComparison.Ordinal) ||
                outcome.TargetEntityId != voucherId)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable command outcome does not match this Payment posting request.");
            }

            return outcome.Result.Deserialize<VoucherPostResponse>(WebJsonOptions)
                   ?? throw new PaymentOutcomeUnknownException(
                       request.CommandId,
                       "The durable Payment posting result could not be decoded.");
        }
    }

    public async Task<VoucherReversalResponse> ReverseAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await SendReverseAsync(voucherId, request, cancellationToken);
        }
        catch (Exception initialFailure) when (FinancialCommandTransportFailure.IsAmbiguous(initialFailure, cancellationToken))
        {
            return await RecoverReverseOutcomeAsync(
                voucherId,
                request,
                initialFailure,
                cancellationToken);
        }
    }

    private async Task<VoucherReversalResponse> SendReverseAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/vouchers/{voucherId}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<VoucherReversalResponse>(response, cancellationToken);
    }

    private async Task<VoucherReversalResponse> RecoverReverseOutcomeAsync(
        long voucherId,
        ReverseVoucherRequest request,
        Exception initialFailure,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage outcomeResponse;
        try
        {
            outcomeResponse = await httpClient.GetAsync(
                $"/api/v1/commands/{request.CommandId}",
                cancellationToken);
        }
        catch (Exception recoveryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(recoveryFailure, cancellationToken))
        {
            throw new PaymentOutcomeUnknownException(
                request.CommandId,
                "The Payment reversal response and durable command outcome could not be reached.",
                new AggregateException(initialFailure, recoveryFailure));
        }

        using (outcomeResponse)
        {
            if (outcomeResponse.StatusCode == HttpStatusCode.NotFound)
            {
                try
                {
                    return await SendReverseAsync(voucherId, request, cancellationToken);
                }
                catch (Exception retryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(retryFailure, cancellationToken))
                {
                    throw new PaymentOutcomeUnknownException(
                        request.CommandId,
                        "The Payment reversal outcome remains unknown after a safe same-command retry.",
                        new AggregateException(initialFailure, retryFailure));
                }
            }

            if (!outcomeResponse.IsSuccessStatusCode)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable Payment reversal command outcome could not be confirmed.",
                    await CreateExceptionAsync(outcomeResponse, cancellationToken));
            }

            var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
                cancellationToken: cancellationToken)
                ?? throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable Payment reversal command outcome response was empty.");

            if (!string.Equals(outcome.CommandType, "ReversePaymentVoucher", StringComparison.Ordinal) ||
                !string.Equals(outcome.Status, "Succeeded", StringComparison.Ordinal) ||
                !string.Equals(outcome.TargetEntityType, "Voucher", StringComparison.Ordinal) ||
                outcome.TargetEntityId != voucherId)
            {
                throw new PaymentOutcomeUnknownException(
                    request.CommandId,
                    "The durable command outcome does not match this Payment reversal request.");
            }

            return outcome.Result.Deserialize<VoucherReversalResponse>(WebJsonOptions)
                   ?? throw new PaymentOutcomeUnknownException(
                       request.CommandId,
                       "The durable Payment reversal result could not be decoded.");
        }
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The Payment API returned an empty response.");
    }

    private static async Task<PaymentApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new PaymentApiException(
            response.StatusCode,
            code,
            correlationId,
            body);
    }

    private static string? TryProblemExtension(string body, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(propertyName, out var property) &&
                   property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class PaymentApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Payment API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class PaymentOutcomeUnknownException : Exception
{
    public PaymentOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
