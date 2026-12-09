using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PartiesViewModelTests
{
    [Fact]
    public async Task LoadKeepsInactiveHistoricalPartyVisible()
    {
        var client = new RecordingPartiesApiClient();
        var viewModel = new PartiesViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, viewModel.Parties.Count);
        Assert.Contains(viewModel.Parties, party => party.PartyCode == "S001" && !party.IsActive);
        Assert.Contains("including inactive history", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FiltersAreForwardedToServerSearch()
    {
        var client = new RecordingPartiesApiClient();
        var viewModel = new PartiesViewModel(client)
        {
            PartyTypeFilter = "Customer",
            SearchText = "noor"
        };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Customer", client.LastPartyType);
        Assert.Equal("noor", client.LastSearch);
    }

    [Fact]
    public async Task ServerFailureIsRepresentedAsUiStatus()
    {
        var client = new RecordingPartiesApiClient { FailSearch = true };
        var viewModel = new PartiesViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Empty(viewModel.Parties);
        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private sealed class RecordingPartiesApiClient : IPartiesApiClient
    {
        public bool FailSearch { get; init; }

        public string? LastPartyType { get; private set; }

        public string? LastSearch { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<PagedPartyResponse> SearchAsync(
            string? partyType,
            string? search,
            int page,
            int pageSize,
            CancellationToken cancellationToken)
        {
            if (FailSearch)
            {
                throw new PartyApiException(HttpStatusCode.Unauthorized, "{}");
            }

            LastPartyType = partyType;
            LastSearch = search;

            var items = new[]
            {
                Party(1, "C001", "Customer", "Customer", "عميل", true),
                Party(2, "S001", "Supplier", "Historical Supplier", "مورد تاريخي", false)
            };

            return Task.FromResult(new PagedPartyResponse(items, page, pageSize, items.Length));
        }

        public Task<PartyResponse> CreateAsync(
            CreatePartyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowResponse> SubmitForApprovalAsync(
            long partyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> UpdateAsync(
            long partyId,
            UpdatePartyRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> DeactivateAsync(
            long partyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PartyResponse> ReactivateAsync(
            long partyId,
            string rowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static PartyResponse Party(
            long id,
            string code,
            string partyType,
            string nameEn,
            string nameAr,
            bool isActive) =>
            new(
                id,
                code,
                partyType,
                nameEn,
                nameAr,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                isActive,
                null,
                Convert.ToBase64String(BitConverter.GetBytes(id)));
    }
}
