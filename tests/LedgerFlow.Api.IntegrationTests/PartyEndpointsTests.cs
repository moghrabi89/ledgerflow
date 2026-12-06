using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PartyEndpointsTests : IClassFixture<PartyTestWebApplicationFactory>
{
    private readonly PartyTestWebApplicationFactory _factory;

    public PartyEndpointsTests(PartyTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SearchReturnsBilingualAndInactiveHistoricalParties()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var all = await client.GetFromJsonAsync<PagedPartyResponse>(
            "/api/v1/parties?page=1&pageSize=100",
            cancellationToken);

        Assert.NotNull(all);
        Assert.Contains(all.Items, party =>
            party.PartyCode == "C0001" &&
            party.NameAr == "شركة النور للتجارة" &&
            party.IsActive);
        Assert.Contains(all.Items, party =>
            party.PartyCode == "S0001" &&
            !party.IsActive);

        var customers = await client.GetFromJsonAsync<PagedPartyResponse>(
            "/api/v1/parties?type=Customer&search=noor&page=1&pageSize=100",
            cancellationToken);

        Assert.NotNull(customers);
        var customer = Assert.Single(customers.Items);
        Assert.Equal("Customer", customer.PartyType);
        Assert.Equal(120, customer.DefaultReceivableAccountId);
    }

    [Fact]
    public async Task PartyLifecycleEnforcesControlAccountsConcurrencyAndAudit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var auditBefore = _factory.PartyStore.AuditCount;

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/parties",
            NewParty(
                "B0001",
                "Both",
                defaultReceivableAccountId: 120,
                defaultPayableAccountId: 310),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<PartyResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Party create response was empty.");
        Assert.Equal("شركة اختبار", created.NameAr);

        var staleRowVersion = created.RowVersion;
        var updateRequest = new UpdatePartyRequest(
            created.PartyCode,
            created.PartyType,
            "Test Party Updated",
            "شركة اختبار محدثة",
            created.TaxRegistrationNo,
            created.NationalOrCompanyNo,
            created.Address,
            created.Phone,
            created.Email,
            created.DefaultReceivableAccountId,
            created.DefaultPayableAccountId,
            "Updated notes",
            created.RowVersion);

        using var updateResponse = await client.PutAsJsonAsync(
            $"/api/v1/parties/{created.Id}",
            updateRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = await updateResponse.Content.ReadFromJsonAsync<PartyResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Party update response was empty.");
        Assert.NotEqual(staleRowVersion, updated.RowVersion);

        using var staleUpdateResponse = await client.PutAsJsonAsync(
            $"/api/v1/parties/{created.Id}",
            updateRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleUpdateResponse.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await staleUpdateResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var staleDeactivateResponse = await client.PostAsJsonAsync(
            $"/api/v1/parties/{created.Id}/deactivate",
            new PartyStateChangeRequest(staleRowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleDeactivateResponse.StatusCode);

        using var deactivateResponse = await client.PostAsJsonAsync(
            $"/api/v1/parties/{created.Id}/deactivate",
            new PartyStateChangeRequest(updated.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);

        var deactivated = await deactivateResponse.Content.ReadFromJsonAsync<PartyResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Party deactivate response was empty.");
        Assert.False(deactivated.IsActive);

        var search = await client.GetFromJsonAsync<PagedPartyResponse>(
            "/api/v1/parties?search=B0001&page=1&pageSize=100",
            cancellationToken);
        Assert.NotNull(search);
        var historical = Assert.Single(search.Items);
        Assert.False(historical.IsActive);

        using var reactivateResponse = await client.PostAsJsonAsync(
            $"/api/v1/parties/{created.Id}/reactivate",
            new PartyStateChangeRequest(deactivated.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reactivateResponse.StatusCode);

        Assert.Equal(auditBefore + 4, _factory.PartyStore.AuditCount);
    }

    [Fact]
    public async Task InvalidDefaultControlAccountIsRejectedBeforePersistence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/parties",
            NewParty(
                "C0099",
                "Customer",
                defaultReceivableAccountId: 110,
                defaultPayableAccountId: null),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "active posting control account",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CustomerCannotDeclarePayableDefault()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/parties",
            NewParty(
                "C0100",
                "Customer",
                defaultReceivableAccountId: 120,
                defaultPayableAccountId: 310),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "Customer cannot declare a default payable account",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ViewOnlyUserCannotMutateParties()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var view = await client.GetAsync(
            "/api/v1/parties?page=1&pageSize=100",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);

        using var create = await client.PostAsJsonAsync(
            "/api/v1/parties",
            NewParty(
                "C0101",
                "Customer",
                defaultReceivableAccountId: 120,
                defaultPayableAccountId: null),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Contains(
            "PERMISSION_DENIED",
            await create.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApiPublishesPartyLifecycleWithoutHardDelete()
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

        Assert.True(paths.TryGetProperty("/api/v1/parties", out var partiesPath));
        Assert.True(partiesPath.TryGetProperty("get", out _));
        Assert.True(partiesPath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/parties/{id}", out var partyPath));
        Assert.True(partyPath.TryGetProperty("put", out _));
        Assert.False(partyPath.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/parties/{id}/deactivate", out _));
        Assert.True(paths.TryGetProperty("/api/v1/parties/{id}/reactivate", out _));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "PARTY-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static CreatePartyRequest NewParty(
        string partyCode,
        string partyType,
        long? defaultReceivableAccountId,
        long? defaultPayableAccountId) =>
        new(
            partyCode,
            partyType,
            "Test Party",
            "شركة اختبار",
            null,
            null,
            "Amman",
            null,
            null,
            defaultReceivableAccountId,
            defaultPayableAccountId,
            null);
}
