using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DimensionsViewModelTests
{
    [Fact]
    public async Task WorkspaceLoadsCreatesUpdatesAndChangesLifecycle()
    {
        var client = new RecordingDimensionsApiClient();
        var viewModel = new DimensionsViewModel(client)
        {
            SearchText = "OPS"
        };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Single(viewModel.Dimensions);
        Assert.Equal("OPS", client.LastSearch);
        Assert.False(viewModel.IsBusy);

        viewModel.BeginNew();
        viewModel.Code = "FIN";
        viewModel.NameEn = "Finance";
        viewModel.NameAr = "المالية";
        viewModel.EffectiveFrom = new DateTime(2026, 1, 1);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.CreateCalls);
        Assert.NotNull(viewModel.SelectedDimension);
        Assert.Equal("FIN", viewModel.SelectedDimension.Code);

        viewModel.NameEn = "Finance Department";
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.UpdateCalls);
        Assert.Equal("Finance Department", viewModel.SelectedDimension?.NameEn);

        await viewModel.DeactivateSelectedAsync(TestContext.Current.CancellationToken);
        Assert.False(viewModel.SelectedDimension!.IsActive);

        await viewModel.ReactivateSelectedAsync(TestContext.Current.CancellationToken);
        Assert.True(viewModel.SelectedDimension!.IsActive);
    }

    [Fact]
    public async Task MissingRequiredEditorFieldsStayLocal()
    {
        var client = new RecordingDimensionsApiClient();
        var viewModel = new DimensionsViewModel(client);

        viewModel.BeginNew();
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, client.CreateCalls);
        Assert.Contains("required", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RecordingDimensionsApiClient : IOrganizationalDimensionsApiClient
    {
        private long _nextId = 10;
        private readonly List<OrganizationalDimensionResponse> _items =
        [
            Item(1, "CostCenter", "OPS", "Operations", true)
        ];

        public string? LastSearch { get; private set; }
        public int CreateCalls { get; private set; }
        public int UpdateCalls { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<PagedOrganizationalDimensionResponse> SearchAsync(
            string dimensionType,
            string? search,
            bool activeOnly,
            DateOnly? effectiveOn,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastSearch = search;
            var items = _items
                .Where(item => item.DimensionType == dimensionType)
                .Where(item => !activeOnly || item.IsActive)
                .Where(item =>
                    string.IsNullOrWhiteSpace(search) ||
                    item.Code.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    item.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return Task.FromResult(new PagedOrganizationalDimensionResponse(
                items,
                page,
                pageSize,
                items.Length));
        }

        public Task<OrganizationalDimensionResponse> CreateAsync(
            CreateOrganizationalDimensionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateCalls++;
            var item = new OrganizationalDimensionResponse(
                _nextId++,
                request.DimensionType,
                request.Code,
                request.NameEn,
                request.NameAr,
                request.EffectiveFrom,
                request.EffectiveTo,
                true,
                RowVersion(_nextId));
            _items.Add(item);
            return Task.FromResult(item);
        }

        public Task<OrganizationalDimensionResponse> UpdateAsync(
            string dimensionType,
            long dimensionId,
            UpdateOrganizationalDimensionRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateCalls++;
            var index = _items.FindIndex(item => item.Id == dimensionId);
            var updated = _items[index] with
            {
                Code = request.Code,
                NameEn = request.NameEn,
                NameAr = request.NameAr,
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                RowVersion = RowVersion(dimensionId + 100)
            };
            _items[index] = updated;
            return Task.FromResult(updated);
        }

        public Task<OrganizationalDimensionResponse> DeactivateAsync(
            string dimensionType,
            long dimensionId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            SetStateAsync(dimensionId, false, cancellationToken);

        public Task<OrganizationalDimensionResponse> ReactivateAsync(
            string dimensionType,
            long dimensionId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            SetStateAsync(dimensionId, true, cancellationToken);

        public Task<PagedDimensionPolicyResponse> SearchPoliciesAsync(
            string? dimensionType,
            bool activeOnly,
            DateOnly? effectiveOn,
            int page,
            int pageSize,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PagedDimensionPolicyResponse([], page, pageSize, 0));

        public Task<DimensionPolicyResponse> CreatePolicyAsync(
            CreateDimensionPolicyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyResponse> UpdatePolicyAsync(
            long policyId,
            UpdateDimensionPolicyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyResponse> DeactivatePolicyAsync(
            long policyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionPolicyResponse> ReactivatePolicyAsync(
            long policyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DimensionAssignmentValidationResponse> ValidateAssignmentAsync(
            DimensionAssignmentValidationRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new DimensionAssignmentValidationResponse(true, []));

        private Task<OrganizationalDimensionResponse> SetStateAsync(
            long id,
            bool active,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = _items.FindIndex(item => item.Id == id);
            var updated = _items[index] with
            {
                IsActive = active,
                RowVersion = RowVersion(id + (active ? 300 : 200))
            };
            _items[index] = updated;
            return Task.FromResult(updated);
        }

        private static OrganizationalDimensionResponse Item(
            long id,
            string type,
            string code,
            string name,
            bool active) =>
            new(
                id,
                type,
                code,
                name,
                null,
                new DateOnly(2026, 1, 1),
                null,
                active,
                RowVersion(id));

        private static string RowVersion(long value) =>
            Convert.ToBase64String(BitConverter.GetBytes(value));
    }
}
