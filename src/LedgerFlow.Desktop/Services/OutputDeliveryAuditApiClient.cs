using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;

namespace LedgerFlow.Desktop.Services;

public interface IOutputDeliveryAuditApiClient
{
    void SetAccessToken(string accessToken);

    Task<OutputDeliveryAuditResponse> RecordAsync(
        PrintAuditIdentity target,
        Guid deliveryId,
        OutputDeliveryAuditRequest request,
        CancellationToken cancellationToken);
}

public sealed class OutputDeliveryAuditApiClient(HttpClient httpClient)
    : IOutputDeliveryAuditApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<OutputDeliveryAuditResponse> RecordAsync(
        PrintAuditIdentity target,
        Guid deliveryId,
        OutputDeliveryAuditRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);

        if (deliveryId == Guid.Empty)
        {
            throw new ArgumentException(
                "DeliveryId must be a non-empty GUID.",
                nameof(deliveryId));
        }

        var route = target.EntityType switch
        {
            "Voucher" => $"/api/v1/output-audit/vouchers/{target.EntityId}",
            "JournalEntry" => $"/api/v1/output-audit/journals/{target.EntityId}",
            _ => throw new InvalidOperationException(
                $"Unsupported output-audit entity type: {target.EntityType}.")
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Add("X-Correlation-ID", deliveryId.ToString("D"));

        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new OutputDeliveryAuditApiException(
                response.StatusCode,
                await response.Content.ReadAsStringAsync(cancellationToken));
        }

        return await response.Content.ReadFromJsonAsync<OutputDeliveryAuditResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "The output-audit API returned an empty response.");
    }
}

public sealed class OutputDeliveryAuditApiException(
    HttpStatusCode statusCode,
    string responseBody)
    : Exception($"Output-audit API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
