using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FiscalPeriodEndpointsTests : IClassFixture<FiscalPeriodTestWebApplicationFactory>
{
    private readonly FiscalPeriodTestWebApplicationFactory _factory;

    public FiscalPeriodEndpointsTests(FiscalPeriodTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task FiscalLifecycleCreatesGeneratesLocksReopensAndAudits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var auditBefore = _factory.FiscalStore.AuditCount;

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            new CreateFiscalYearRequest(
                "FY2026",
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                true),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var year = await createResponse.Content.ReadFromJsonAsync<FiscalYearResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Fiscal-year response was empty.");
        Assert.Equal("Open", year.Status);
        Assert.True(year.IsCurrent);

        using var generateResponse = await client.PostAsync(
            $"/api/v1/fiscal-years/{year.Id}/periods",
            null,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, generateResponse.StatusCode);

        var periods = await generateResponse.Content.ReadFromJsonAsync<AccountingPeriodResponse[]>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Period-generation response was empty.");
        Assert.Equal(12, periods.Length);
        Assert.Equal(new DateOnly(2026, 1, 1), periods[0].StartDate);
        Assert.Equal(new DateOnly(2026, 12, 31), periods[^1].EndDate);

        var december = periods[^1];
        var staleRowVersion = december.RowVersion;

        using var lockResponse = await client.PostAsJsonAsync(
            $"/api/v1/periods/{december.Id}/lock",
            new PeriodStateChangeRequest(december.RowVersion, "December close complete"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, lockResponse.StatusCode);

        var locked = await lockResponse.Content.ReadFromJsonAsync<AccountingPeriodResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Period-lock response was empty.");
        Assert.Equal("Locked", locked.Status);
        Assert.Equal("December close complete", locked.LockReason);

        using var staleReopen = await client.PostAsJsonAsync(
            $"/api/v1/periods/{december.Id}/reopen",
            new PeriodStateChangeRequest(staleRowVersion, "Correction required"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleReopen.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await staleReopen.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var reopenResponse = await client.PostAsJsonAsync(
            $"/api/v1/periods/{december.Id}/reopen",
            new PeriodStateChangeRequest(locked.RowVersion, "Correction required"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reopenResponse.StatusCode);

        var reopened = await reopenResponse.Content.ReadFromJsonAsync<AccountingPeriodResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Period-reopen response was empty.");
        Assert.Equal("Open", reopened.Status);
        Assert.Null(reopened.LockReason);

        Assert.Equal(auditBefore + 4, _factory.FiscalStore.AuditCount);
    }

    [Fact]
    public async Task OverlappingFiscalYearIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        using var first = await client.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            new CreateFiscalYearRequest(
                $"A{suffix}",
                new DateOnly(2030, 1, 1),
                new DateOnly(2030, 12, 31),
                false),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var overlap = await client.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            new CreateFiscalYearRequest(
                $"B{suffix}",
                new DateOnly(2030, 7, 1),
                new DateOnly(2031, 6, 30),
                false),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Contains(
            "FISCAL_YEAR_CONFLICT",
            await overlap.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ViewOnlyUserCannotPerformStructuralOrPeriodStateChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var list = await limited.GetAsync("/api/v1/fiscal-years", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        using var create = await limited.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            new CreateFiscalYearRequest(
                "FY2040",
                new DateOnly(2040, 1, 1),
                new DateOnly(2040, 12, 31),
                false),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Contains(
            "PERMISSION_DENIED",
            await create.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PeriodAdministrationEnforcesAuthenticationPermissionAndCompanyScope()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var companyTwo = await AuthenticatedClientAsync(
            "period-admin2",
            "Company2-Period-2026!",
            cancellationToken);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        using var create = await companyTwo.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            new CreateFiscalYearRequest(
                $"C2{suffix}",
                new DateOnly(2050, 1, 1),
                new DateOnly(2050, 12, 31),
                false),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var year = await create.Content.ReadFromJsonAsync<FiscalYearResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Company-two fiscal-year response was empty.");

        using var generate = await companyTwo.PostAsync(
            $"/api/v1/fiscal-years/{year.Id}/periods",
            null,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, generate.StatusCode);

        var periods = await generate.Content.ReadFromJsonAsync<AccountingPeriodResponse[]>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Company-two period response was empty.");
        var period = periods[0];

        using var anonymous = _factory.CreateClient();
        using var anonymousLock = await anonymous.PostAsJsonAsync(
            $"/api/v1/periods/{period.Id}/lock",
            new PeriodStateChangeRequest(period.RowVersion, "Anonymous attempt"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousLock.StatusCode);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        using var forbiddenLock = await limited.PostAsJsonAsync(
            $"/api/v1/periods/{period.Id}/lock",
            new PeriodStateChangeRequest(period.RowVersion, "No permission"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenLock.StatusCode);

        using var companyOne = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        using var crossCompanyLock = await companyOne.PostAsJsonAsync(
            $"/api/v1/periods/{period.Id}/lock",
            new PeriodStateChangeRequest(period.RowVersion, "Cross-company attempt"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, crossCompanyLock.StatusCode);

        using var validLock = await companyTwo.PostAsJsonAsync(
            $"/api/v1/periods/{period.Id}/lock",
            new PeriodStateChangeRequest(period.RowVersion, "Company two month close"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, validLock.StatusCode);
    }

    [Fact]
    public async Task OpenApiMatchesDocumentedFiscalPeriodSurface()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        AssertPath(paths, "/api/v1/fiscal-years", "get", "post");
        AssertPath(paths, "/api/v1/fiscal-years/{id}/periods", "get", "post");
        AssertPath(paths, "/api/v1/periods/{id}/lock", "post");
        AssertPath(paths, "/api/v1/periods/{id}/reopen", "post");
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "FISCAL-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static void AssertPath(
        JsonElement paths,
        string path,
        params string[] methods)
    {
        Assert.True(paths.TryGetProperty(path, out var pathItem));
        foreach (var method in methods)
        {
            Assert.True(pathItem.TryGetProperty(method, out _));
        }
    }
}
