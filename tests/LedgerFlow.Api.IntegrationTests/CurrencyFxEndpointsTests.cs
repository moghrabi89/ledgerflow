using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class CurrencyFxEndpointsTests
    : IClassFixture<FxAdministrationTestWebApplicationFactory>
{
    private readonly FxAdministrationTestWebApplicationFactory _factory;

    public CurrencyFxEndpointsTests(FxAdministrationTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DedicatedPermissionsExposeCurrencyRateAndRevaluationAdministration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var currencies = await client.GetFromJsonAsync<CurrencyResponse[]>(
            "/api/v1/currencies",
            cancellationToken);
        Assert.NotNull(currencies);
        Assert.Contains(currencies, item => item.Code == "JOD" && item.Scale == 3);
        Assert.Contains(currencies, item => item.Code == "USD" && item.Scale == 2);

        using var create = await client.PostAsJsonAsync(
            "/api/v1/currencies",
            new CreateCurrencyRequest("EUR", 2),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<CurrencyResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(created);
        Assert.Equal("EUR", created.Code);

        using var deactivate = await client.PutAsJsonAsync(
            "/api/v1/currencies/EUR/state",
            new SetCurrencyStateRequest(false, created.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        var deactivated = await deactivate.Content.ReadFromJsonAsync<CurrencyResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(deactivated);
        Assert.False(deactivated.IsActive);

        using var rateWrite = await client.PostAsJsonAsync(
            "/api/v1/exchange-rates",
            new RecordExchangeRateRequest(
                "USD",
                "JOD",
                0.720m,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                "CBJ-2026-12-31"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, rateWrite.StatusCode);

        var rates = await client.GetFromJsonAsync<ExchangeRateResponse[]>(
            "/api/v1/exchange-rates?transactionCurrencyCode=USD&limit=20",
            cancellationToken);
        Assert.NotNull(rates);
        Assert.Contains(rates, item => item.Rate == 0.720m);

        var runs = await client.GetFromJsonAsync<FxRevaluationPageResponse>(
            "/api/v1/fx/revaluations?pageSize=20",
            cancellationToken);
        Assert.NotNull(runs);
        var run = Assert.Single(runs.Items);
        Assert.Equal("FXR-2026-000001", run.JournalNo);
        Assert.Single(run.Lines);
    }

    [Fact]
    public async Task RevaluationPostAndReverseUseSeparateGovernedRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var post = await client.PostAsJsonAsync(
            "/api/v1/fx/revaluations",
            new PostFxRevaluationRequest(
                Guid.Parse("45636251-9861-4ca5-b89e-33d3b9f78501"),
                "FY2026-USD-AR-API",
                new DateOnly(2026, 12, 31),
                new DateOnly(2026, 12, 31),
                "USD",
                "JOD",
                0.720m,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                "CBJ-2026-12-31",
                10,
                400,
                500,
                [
                    new FxRevaluationExposureRequest(
                        55,
                        "Receivable",
                        "USD",
                        100m,
                        "JOD",
                        70m)
                ]),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        Assert.Equal(1, _factory.RevaluationStore.PostCalls);
        var posted = await post.Content.ReadFromJsonAsync<FxRevaluationMutationResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(posted);
        Assert.Equal(42, posted.RunId);
        Assert.Equal("Posted", posted.Status);

        using var reverse = await client.PostAsJsonAsync(
            "/api/v1/fx/revaluations/42/reverse",
            new ReverseFxRevaluationRequest(
                Guid.Parse("45636251-9861-4ca5-b89e-33d3b9f78502"),
                new DateOnly(2027, 1, 1),
                "Reverse period-end FX",
                Convert.ToBase64String(BitConverter.GetBytes(1L))),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, reverse.StatusCode);
        Assert.Equal(1, _factory.RevaluationStore.ReverseCalls);
        var reversed = await reverse.Content.ReadFromJsonAsync<FxRevaluationMutationResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(reversed);
        Assert.Equal("Reversed", reversed.Status);
        Assert.Equal("RX-2027-000001", reversed.ReversalJournalNo);
    }

    [Fact]
    public async Task LimitedUserCannotCrossFxAdministrationPermissionBoundary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var currencies = await client.GetAsync(
            "/api/v1/currencies",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, currencies.StatusCode);

        using var post = await client.PostAsJsonAsync(
            "/api/v1/exchange-rates",
            new RecordExchangeRateRequest(
                "USD",
                "JOD",
                0.72m,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                null),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);

        using var runs = await client.GetAsync(
            "/api/v1/fx/revaluations",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, runs.StatusCode);
    }

    [Fact]
    public async Task OpenApiPublishesFxAdministrationSurface()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/currencies", out var currencies));
        Assert.True(currencies.TryGetProperty("get", out _));
        Assert.True(currencies.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/v1/exchange-rates", out var rates));
        Assert.True(rates.TryGetProperty("get", out _));
        Assert.True(rates.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/v1/fx/revaluations", out var runs));
        Assert.True(runs.TryGetProperty("get", out _));
        Assert.True(runs.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/v1/fx/revaluations/{runId}/reverse", out var reverse));
        Assert.True(reverse.TryGetProperty("post", out _));
    }

    private async Task<HttpClient> AuthenticatedAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "COMPANY-TEST"),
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
