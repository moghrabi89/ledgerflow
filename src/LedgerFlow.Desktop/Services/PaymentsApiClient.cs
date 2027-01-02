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

    Task<VoucherResponse> GetAsync(
        long voucherId,
        CancellationToken cancellationToken);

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
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<VoucherResponse> GetAsync(
        long voucherId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/payments/{voucherId}",
            cancellationToken);
        return await ReadRequiredAsync<VoucherResponse>(
            response,
            cancellationToken);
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

    public Task<VoucherPostResponse> PostAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<VoucherPostResponse>(
                request.CommandId,
                "PostPaymentVoucher",
                "Voucher",
                voucherId,
                "Payment posting",
                token => SendPostAsync(voucherId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PaymentOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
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

    public Task<VoucherReversalResponse> ReverseAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<VoucherReversalResponse>(
                request.CommandId,
                "ReversePaymentVoucher",
                "Voucher",
                voucherId,
                "Payment reversal",
                token => SendReverseAsync(voucherId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PaymentOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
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
