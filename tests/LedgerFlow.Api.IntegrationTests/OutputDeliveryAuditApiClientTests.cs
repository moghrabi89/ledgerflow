using System.Net;
using System.Net.Http.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OutputDeliveryAuditApiClientTests
{
    [Fact]
    public async Task ClientSendsStableDeliveryIdAndStoredEntityRoute()
    {
        var deliveryId =
            Guid.Parse("fb62acff-ac75-4ba4-88f0-3d46ad38826c");
        var handler = new CaptureHandler(deliveryId);
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test", UriKind.Absolute)
        };
        var client = new OutputDeliveryAuditApiClient(httpClient);
        client.SetAccessToken("test-token");

        var request = new OutputDeliveryAuditRequest(
            "Print",
            "Voucher:10:RV-2026-000001",
            "0.1.0",
            null,
            "CLIENT-PC");
        var response = await client.RecordAsync(
            new PrintAuditIdentity(
                "Voucher",
                10,
                "RV-2026-000001"),
            deliveryId,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(deliveryId, response.DeliveryId);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(
            "/api/v1/output-audit/vouchers/10",
            handler.RequestUri?.AbsolutePath);
        Assert.Equal(
            deliveryId.ToString("D"),
            handler.CorrelationId);
        Assert.Equal("Bearer", handler.AuthorizationScheme);
        Assert.Equal("test-token", handler.AuthorizationParameter);
        Assert.Equal(request, handler.RequestBody);
    }

    private sealed class CaptureHandler(Guid expectedDeliveryId)
        : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public Uri? RequestUri { get; private set; }

        public string? CorrelationId { get; private set; }

        public string? AuthorizationScheme { get; private set; }

        public string? AuthorizationParameter { get; private set; }

        public OutputDeliveryAuditRequest? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            RequestUri = request.RequestUri;
            CorrelationId = Assert.Single(
                request.Headers.GetValues("X-Correlation-ID"));
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            RequestBody = await request.Content!
                .ReadFromJsonAsync<OutputDeliveryAuditRequest>(
                    cancellationToken: cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new OutputDeliveryAuditResponse(
                        1,
                        "DOCUMENT_PRINT_SUBMITTED",
                        false,
                        expectedDeliveryId,
                        "Voucher",
                        10,
                        "RV-2026-000001",
                        new DateTime(
                            2026,
                            12,
                            7,
                            10,
                            30,
                            0,
                            DateTimeKind.Utc),
                        "Voucher:10:RV-2026-000001"))
            };
        }
    }
}
