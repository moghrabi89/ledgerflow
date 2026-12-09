using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OrganizationalDimensionEndpointsTests(
    OrganizationalDimensionEndpointsTests.DimensionTestFactory factory)
    : IClassFixture<OrganizationalDimensionEndpointsTests.DimensionTestFactory>
{
    private readonly DimensionTestFactory _factory = factory;

    [Fact]
    public async Task ManagerCanCreateAndSearchDimensionWithDefaultPaging()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/dimensions",
            new CreateOrganizationalDimensionRequest(
                "CostCenter",
                "OPS",
                "Operations",
                "العمليات",
                new DateOnly(2026, 1, 1),
                null),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content
            .ReadFromJsonAsync<OrganizationalDimensionResponse>(
                cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException(
                "Dimension create response was empty.");

        Assert.Equal("OPS", created.Code);
        Assert.Equal("CostCenter", created.DimensionType);

        using var searchResponse = await client.GetAsync(
            "/api/v1/dimensions?type=CostCenter&search=oper",
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, searchResponse.StatusCode);
        var search = await searchResponse.Content
            .ReadFromJsonAsync<PagedOrganizationalDimensionResponse>(
                cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException(
                "Dimension search response was empty.");

        var item = Assert.Single(search.Items);
        Assert.Equal(created.Id, item.Id);
        Assert.Equal(1, search.Page);
        Assert.Equal(100, search.PageSize);
    }

    [Fact]
    public async Task ViewOnlyUserCannotMutateDimensionMaster()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var search = await client.GetAsync(
            "/api/v1/dimensions?type=CostCenter",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);

        using var create = await client.PostAsJsonAsync(
            "/api/v1/dimensions",
            new CreateOrganizationalDimensionRequest(
                "CostCenter",
                "BLOCKED",
                "Blocked",
                null,
                new DateOnly(2026, 1, 1),
                null),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task OpenApiPublishesManagedDimensionLifecycleWithoutDelete()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(
            "/openapi/v1.json",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        var paths = document.RootElement.GetProperty("paths");

        var dimensionPaths = paths
            .EnumerateObject()
            .Where(path =>
                path.Name.StartsWith("/api/v1/dimensions", StringComparison.Ordinal) ||
                path.Name.StartsWith("/api/v1/dimension-policies", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(dimensionPaths);
        Assert.Contains(
            dimensionPaths,
            path => path.Name.StartsWith("/api/v1/dimensions", StringComparison.Ordinal));
        Assert.Contains(
            dimensionPaths,
            path => path.Name.StartsWith("/api/v1/dimension-policies", StringComparison.Ordinal));
        Assert.All(
            dimensionPaths,
            path => Assert.False(
                path.Value.TryGetProperty("delete", out _),
                $"Dimension lifecycle path {path.Name} must not expose DELETE."));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "DIMENSION-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException(
                "Login response was empty.");

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                login.AccessToken);
        return client;
    }

    public sealed class DimensionTestFactory : SecurityTestWebApplicationFactory
    {
        public RecordingDimensionStore DimensionStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IOrganizationalDimensionStore>();
                services.AddSingleton<IOrganizationalDimensionStore>(
                    DimensionStore);
            });
        }
    }

    public sealed class RecordingDimensionStore : IOrganizationalDimensionStore
    {
        private long _nextId = 1;
        private readonly List<OrganizationalDimensionSnapshot> _items = [];

        public Task<OrganizationalDimensionPage> SearchAsync(
            long companyId,
            OrganizationalDimensionSearchCriteria criteria,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var matches = _items
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.DimensionType == criteria.DimensionType)
                .Where(item =>
                    string.IsNullOrWhiteSpace(criteria.Search) ||
                    item.Code.Contains(
                        criteria.Search,
                        StringComparison.OrdinalIgnoreCase) ||
                    item.NameEn.Contains(
                        criteria.Search,
                        StringComparison.OrdinalIgnoreCase))
                .Where(item => !criteria.ActiveOnly || item.IsActive)
                .ToArray();

            return Task.FromResult(new OrganizationalDimensionPage(
                matches,
                criteria.Page,
                criteria.PageSize,
                matches.Length));
        }

        public Task<OrganizationalDimensionSnapshot?> GetAsync(
            long companyId,
            OrganizationalDimensionType dimensionType,
            long dimensionId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                _items.SingleOrDefault(item =>
                    item.CompanyId == companyId &&
                    item.DimensionType == dimensionType &&
                    item.Id == dimensionId));

        public Task<DimensionStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var item = new OrganizationalDimensionSnapshot(
                _nextId++,
                companyId,
                dimensionType,
                mutation.Code,
                mutation.NameEn,
                mutation.NameAr,
                mutation.EffectiveFrom,
                mutation.EffectiveTo,
                true,
                BitConverter.GetBytes(_nextId));

            _items.Add(item);
            return Task.FromResult(new DimensionStoreWriteResult(
                DimensionStoreWriteStatus.Success,
                item));
        }

        public Task<DimensionStoreWriteResult> UpdateAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionStoreWriteResult> SetActiveAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyPage> SearchPoliciesAsync(
            long companyId,
            DimensionPolicySearchCriteria criteria,
            CancellationToken cancellationToken) =>
            Task.FromResult(new DimensionPolicyPage(
                [],
                criteria.Page,
                criteria.PageSize,
                0));

        public Task<IReadOnlyList<DimensionPolicySnapshot>>
            ListEffectivePoliciesAsync(
                long companyId,
                DateOnly effectiveDate,
                CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DimensionPolicySnapshot>>([]);

        public Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
