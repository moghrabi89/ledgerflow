using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AccountEndpointsTests : IClassFixture<AccountTestWebApplicationFactory>
{
    private readonly AccountTestWebApplicationFactory _factory;

    public AccountEndpointsTests(AccountTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TreeAndSearchReturnBilingualHierarchy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var tree = await client.GetFromJsonAsync<AccountTreeNodeResponse[]>(
            "/api/v1/accounts/tree",
            cancellationToken);
        Assert.NotNull(tree);

        var assets = Assert.Single(tree, node => node.Account.Id == 100);
        Assert.Equal("الأصول", assets.Account.NameAr);
        Assert.Contains(assets.Children, node => node.Account.Id == 110);
        Assert.Contains(assets.Children, node => node.Account.Id == 120);

        var search = await client.GetFromJsonAsync<PagedAccountResponse>(
            "/api/v1/accounts?search=Cash&postingOnly=true&activeOnly=true&page=1&pageSize=100",
            cancellationToken);
        Assert.NotNull(search);
        Assert.Contains(search.Items, account => account.Id == 110);
        Assert.All(search.Items, account => Assert.True(account.IsPostingAccount));
    }

    [Fact]
    public async Task PostingAccountCannotBecomeAParent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/accounts",
            NewAccount("1135", parentAccountId: 110),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "posting account cannot have child",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateUpdateConcurrencyDeactivateAndReactivateAreControlledAndAudited()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var auditBefore = _factory.AccountStore.AuditCount;

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/accounts",
            NewAccount("1130", parentAccountId: 100),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<AccountResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Account create response was empty.");
        Assert.Equal("حساب اختبار", created.NameAr);

        var staleRowVersion = created.RowVersion;
        var updateRequest = new UpdateAccountRequest(
            created.Code,
            "Test Account Updated",
            "حساب اختبار محدث",
            created.ParentAccountId,
            created.AccountClass,
            created.NormalBalance,
            created.IsPostingAccount,
            created.RequiresParty,
            created.PartyRoleRequirement,
            created.IsCashAccount,
            created.IsBankAccount,
            created.IsControlAccount,
            created.ControlAccountType,
            created.RowVersion);

        using var updateResponse = await client.PutAsJsonAsync(
            $"/api/v1/accounts/{created.Id}",
            updateRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = await updateResponse.Content.ReadFromJsonAsync<AccountResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Account update response was empty.");
        Assert.NotEqual(staleRowVersion, updated.RowVersion);
        Assert.Equal("حساب اختبار محدث", updated.NameAr);

        using var staleResponse = await client.PutAsJsonAsync(
            $"/api/v1/accounts/{created.Id}",
            updateRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await staleResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var deactivateResponse = await client.PostAsync(
            $"/api/v1/accounts/{created.Id}/deactivate",
            null,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);
        var deactivated = await deactivateResponse.Content.ReadFromJsonAsync<AccountResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Account deactivate response was empty.");
        Assert.False(deactivated.IsActive);

        using var reactivateResponse = await client.PostAsync(
            $"/api/v1/accounts/{created.Id}/reactivate",
            null,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reactivateResponse.StatusCode);
        var reactivated = await reactivateResponse.Content.ReadFromJsonAsync<AccountResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Account reactivate response was empty.");
        Assert.True(reactivated.IsActive);

        Assert.Equal(auditBefore + 4, _factory.AccountStore.AuditCount);
    }

    [Fact]
    public async Task LimitedUserCanViewAccountsButCannotMutateThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var view = await client.GetAsync("/api/v1/accounts/tree", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);

        using var create = await client.PostAsJsonAsync(
            "/api/v1/accounts",
            NewAccount("1199", parentAccountId: 100),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Contains(
            "PERMISSION_DENIED",
            await create.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApiPublishesAccountLifecycleWithoutHardDelete()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/accounts", out var accountsPath));
        Assert.True(accountsPath.TryGetProperty("get", out _));
        Assert.True(accountsPath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/accounts/tree", out var treePath));
        Assert.True(treePath.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/accounts/{id}", out var accountPath));
        Assert.True(accountPath.TryGetProperty("get", out _));
        Assert.True(accountPath.TryGetProperty("put", out _));
        Assert.False(accountPath.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/accounts/{id}/deactivate", out _));
        Assert.True(paths.TryGetProperty("/api/v1/accounts/{id}/reactivate", out _));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "ACCOUNT-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static CreateAccountRequest NewAccount(
        string code,
        long? parentAccountId) =>
        new(
            code,
            "Test Account",
            "حساب اختبار",
            parentAccountId,
            "Asset",
            "Debit",
            true,
            false,
            "None",
            false,
            false,
            false,
            "None");
}
