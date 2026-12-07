using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AccountingDocumentPrintAuthorizationTests
{
    [Fact]
    public async Task VoucherPrintRoutesRequireDedicatedPrintPermissions()
    {
        using var factory = new SecurityTestWebApplicationFactory();
        using var client = await AuthenticatedClientAsync(
            factory,
            "receipt-drafter",
            "Secondary-2026!",
            TestContext.Current.CancellationToken);

        using var receipt = await client.GetAsync(
            "/api/v1/receipts/1/print-model",
            TestContext.Current.CancellationToken);
        using var payment = await client.GetAsync(
            "/api/v1/payments/1/print-model",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, receipt.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, payment.StatusCode);
    }

    [Fact]
    public async Task JournalPrintRouteRequiresJournalView()
    {
        using var factory = new SecurityTestWebApplicationFactory();
        using var client = await AuthenticatedClientAsync(
            factory,
            "receipt-drafter",
            "Secondary-2026!",
            TestContext.Current.CancellationToken);

        using var response = await client.GetAsync(
            "/api/v1/journals/1/print-model",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OpenApiPublishesAccountingDocumentPrintRoutes()
    {
        using var factory = new SecurityTestWebApplicationFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/openapi/v1.json",
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(
            TestContext.Current.CancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: TestContext.Current.CancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/receipts/{id}/print-model", out var receipt));
        Assert.True(receipt.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/payments/{id}/print-model", out var payment));
        Assert.True(payment.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/journals/{id}/print-model", out var journal));
        Assert.True(journal.TryGetProperty("get", out _));
    }

    private static async Task<HttpClient> AuthenticatedClientAsync(
        SecurityTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "PRINT-AUTH-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
