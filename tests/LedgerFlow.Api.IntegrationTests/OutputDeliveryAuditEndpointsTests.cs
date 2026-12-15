using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Printing;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OutputDeliveryAuditEndpointsTests
{
    [Fact]
    public async Task SameDeliveryIdIsIdempotentAndNextPrintBecomesReprint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OutputDeliveryAuditTestWebApplicationFactory();
        using var client = await AuthenticatedClientAsync(factory, cancellationToken);
        var request = new OutputDeliveryAuditRequest(
            "Print",
            "Journal:20:JV-2026-000020",
            "0.1.0",
            null,
            "AUDIT-PC");
        var firstDeliveryId =
            Guid.Parse("63a70d71-cf26-49de-babe-d01593bdca52");

        var first = await RecordAsync(
            client,
            firstDeliveryId,
            request,
            cancellationToken);
        Assert.Equal(OutputDeliveryAuditEventTypes.PrintSubmitted, first.EventType);
        Assert.False(first.IsReprint);

        var retry = await RecordAsync(
            client,
            firstDeliveryId,
            request,
            cancellationToken);
        Assert.Equal(first.AuditEventId, retry.AuditEventId);
        Assert.Equal(first.EventType, retry.EventType);
        Assert.Single(factory.OutputAuditStore.Writes);

        var second = await RecordAsync(
            client,
            Guid.Parse("de52eca8-d1d6-477c-8d29-b3a16e69dd87"),
            request,
            cancellationToken);
        Assert.Equal(OutputDeliveryAuditEventTypes.ReprintSubmitted, second.EventType);
        Assert.True(second.IsReprint);
        Assert.Equal(2, factory.OutputAuditStore.Writes.Count);

        var model = await client.GetFromJsonAsync<JournalDocumentPrintModelResponse>(
            "/api/v1/journals/20/print-model",
            cancellationToken);
        Assert.NotNull(model);
        Assert.True(model.Context.IsReprint);
        Assert.Equal("JV-2026-000020", model.JournalNo);
        Assert.Equal(100.000m, model.TotalDebit);
        Assert.Equal(100.000m, model.TotalCredit);
    }

    [Fact]
    public async Task DeliveryIdReuseWithDifferentMaterialIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OutputDeliveryAuditTestWebApplicationFactory();
        using var client = await AuthenticatedClientAsync(factory, cancellationToken);
        var deliveryId = Guid.Parse("78c21718-5f98-49a6-9c62-d50e7daf7b21");

        await RecordAsync(
            client,
            deliveryId,
            new OutputDeliveryAuditRequest(
                "Print",
                "Journal:20:JV-2026-000020",
                "0.1.0",
                null,
                "AUDIT-PC"),
            cancellationToken);

        using var message = Request(
            deliveryId,
            new OutputDeliveryAuditRequest(
                "PdfExport",
                "Journal:20:JV-2026-000020",
                "0.1.0",
                new string('A', 64),
                "AUDIT-PC"));
        using var response = await client.SendAsync(message, cancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            OutputDeliveryAuditIssueCodes.DeliveryIdReuseMismatch,
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeliveryAuditRequiresGuidCorrelationAndOpenApiPublishesRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OutputDeliveryAuditTestWebApplicationFactory();
        using var client = await AuthenticatedClientAsync(factory, cancellationToken);

        using (var missingDeliveryId = await client.PostAsJsonAsync(
                   "/api/v1/output-audit/journals/20",
                   new OutputDeliveryAuditRequest(
                       "Print",
                       "Journal:20:JV-2026-000020",
                       "0.1.0",
                       null,
                       "AUDIT-PC"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingDeliveryId.StatusCode);
        }

        using var anonymous = factory.CreateClient();
        using var openApi = await anonymous.GetAsync(
            "/openapi/v1.json",
            cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/api/v1/output-audit/vouchers/{id}",
            out var voucher));
        Assert.True(voucher.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty(
            "/api/v1/output-audit/journals/{id}",
            out var journal));
        Assert.True(journal.TryGetProperty("post", out _));
    }

    private static async Task<HttpClient> AuthenticatedClientAsync(
        OutputDeliveryAuditTestWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(
                "accountant1",
                "Correct-Horse-2026!",
                "OUTPUT-AUDIT-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static async Task<OutputDeliveryAuditResponse> RecordAsync(
        HttpClient client,
        Guid deliveryId,
        OutputDeliveryAuditRequest request,
        CancellationToken cancellationToken)
    {
        using var message = Request(deliveryId, request);
        using var response = await client.SendAsync(message, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OutputDeliveryAuditResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "Output-delivery audit response was empty.");
    }

    private static HttpRequestMessage Request(
        Guid deliveryId,
        OutputDeliveryAuditRequest request)
    {
        var message = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/output-audit/journals/20")
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Add("X-Correlation-ID", deliveryId.ToString("D"));
        return message;
    }
}
