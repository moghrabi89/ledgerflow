using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class CompanySettingsEndpointsTests : IClassFixture<CompanyTestWebApplicationFactory>
{
    private readonly CompanyTestWebApplicationFactory _factory;

    public CompanySettingsEndpointsTests(CompanyTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AuthenticatedCompanyProfileAndSettingsExposeTheFrozenJodPolicy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var company = await client.GetFromJsonAsync<CompanyResponse>(
            "/api/v1/company",
            cancellationToken);
        var settings = await client.GetFromJsonAsync<CompanySettingsResponse>(
            "/api/v1/company/settings",
            cancellationToken);

        Assert.NotNull(company);
        Assert.Equal("JOD", company.BaseCurrencyCode);
        Assert.Equal((byte)3, company.CurrencyScale);
        Assert.Equal("الشركة التجريبية", company.NameAr);
        Assert.Equal(8, Convert.FromBase64String(company.RowVersion).Length);

        Assert.NotNull(settings);
        Assert.Equal("Asia/Amman", settings.TimeZoneId);
        Assert.Equal(8, Convert.FromBase64String(settings.RowVersion).Length);
    }

    [Fact]
    public async Task SettingsManagePermissionAllowsAuditedOptimisticConcurrencyUpdate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var current = await RequiredSettingsAsync(client, cancellationToken);
        var auditCountBefore = _factory.CompanyStore.AuditCount;
        var expectedRetentionYears = checked((short)(current.RetentionYears + 1));

        using var response = await client.PutAsJsonAsync(
            "/api/v1/company/settings",
            RequestFrom(current, retentionYears: expectedRetentionYears),
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<CompanySettingsResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(updated);
        Assert.Equal(expectedRetentionYears, updated.RetentionYears);
        Assert.NotEqual(current.RowVersion, updated.RowVersion);
        Assert.Equal(auditCountBefore + 1, _factory.CompanyStore.AuditCount);
    }

    [Fact]
    public async Task LimitedUserCannotUpdateSettingsEvenWithAValidRowVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var reader = _factory.CreateClient();
        var readerLogin = await LoginAsync(
            reader,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        reader.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", readerLogin.AccessToken);
        var current = await RequiredSettingsAsync(reader, cancellationToken);

        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "limited1", "Secondary-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var auditCountBefore = _factory.CompanyStore.AuditCount;
        using var response = await client.PutAsJsonAsync(
            "/api/v1/company/settings",
            RequestFrom(current),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(
            "PERMISSION_DENIED",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
        Assert.Equal(auditCountBefore, _factory.CompanyStore.AuditCount);
    }

    [Fact]
    public async Task StaleSettingsRowVersionReturnsConcurrencyConflictWithoutASecondAudit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var stale = await RequiredSettingsAsync(client, cancellationToken);
        var firstRequest = RequestFrom(stale, allowSoftClose: !stale.AllowSoftClose);

        using var first = await client.PutAsJsonAsync(
            "/api/v1/company/settings",
            firstRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var auditCountAfterFirst = _factory.CompanyStore.AuditCount;

        using var second = await client.PutAsJsonAsync(
            "/api/v1/company/settings",
            firstRequest,
            cancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await second.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
        Assert.Equal(auditCountAfterFirst, _factory.CompanyStore.AuditCount);
    }

    [Fact]
    public async Task InvalidSettingsAreRejectedBeforePersistence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        var current = await RequiredSettingsAsync(client, cancellationToken);

        var auditCountBefore = _factory.CompanyStore.AuditCount;
        using var response = await client.PutAsJsonAsync(
            "/api/v1/company/settings",
            new UpdateCompanySettingsRequest(
                13,
                32,
                -1,
                current.LegalHoldEnabled,
                current.AllowSoftClose,
                current.RequireReversalReason,
                " ",
                current.RowVersion),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
        Assert.Equal(auditCountBefore, _factory.CompanyStore.AuditCount);
    }

    [Fact]
    public async Task OpenApiContainsCompanyAndSettingsContracts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/company", out var companyPath));
        Assert.True(companyPath.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/company/settings", out var settingsPath));
        Assert.True(settingsPath.TryGetProperty("get", out _));
        Assert.True(settingsPath.TryGetProperty("put", out _));
    }

    private static async Task<CompanySettingsResponse> RequiredSettingsAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var settings = await client.GetFromJsonAsync<CompanySettingsResponse>(
            "/api/v1/company/settings",
            cancellationToken);
        return settings ?? throw new InvalidOperationException("Company settings response was empty.");
    }

    private static UpdateCompanySettingsRequest RequestFrom(
        CompanySettingsResponse settings,
        short? retentionYears = null,
        bool? allowSoftClose = null) =>
        new(
            settings.DefaultFiscalStartMonth,
            settings.DefaultFiscalStartDay,
            retentionYears ?? settings.RetentionYears,
            settings.LegalHoldEnabled,
            allowSoftClose ?? settings.AllowSoftClose,
            settings.RequireReversalReason,
            settings.TimeZoneId,
            settings.RowVersion);

    private static async Task<LoginResponse> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "COMPANY-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<LoginResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Login response was empty.");
    }
}
