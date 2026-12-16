using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ChartOfAccountsViewModelTests
{
    [Fact]
    public async Task LoadBuildsTheAccountTreeForDesktopPresentation()
    {
        var client = new RecordingAccountsApiClient();
        var viewModel = new ChartOfAccountsViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        var root = Assert.Single(viewModel.Roots);
        Assert.Equal(100, root.Account.Id);
        Assert.Equal("الأصول", root.Account.NameAr);
        Assert.Single(root.Children);
        Assert.Contains("Loaded 2 account", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerFailureIsRepresentedAsUiStatusInsteadOfCrashing()
    {
        var client = new RecordingAccountsApiClient { FailTreeLoad = true };
        var viewModel = new ChartOfAccountsViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Empty(viewModel.Roots);
        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private sealed class RecordingAccountsApiClient : IAccountsApiClient
    {
        public bool FailTreeLoad { get; init; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<PagedAccountResponse> SearchAsync(
            string? search,
            bool postingOnly,
            bool activeOnly,
            int page,
            int pageSize,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PagedAccountResponse([], page, pageSize, 0));

        public Task<IReadOnlyList<AccountTreeNodeResponse>> GetTreeAsync(
            CancellationToken cancellationToken)
        {
            if (FailTreeLoad)
            {
                throw new AccountApiException(System.Net.HttpStatusCode.Unauthorized, "{}");
            }

            IReadOnlyList<AccountTreeNodeResponse> result =
            [
                new AccountTreeNodeResponse(
                    Account(100, "1000", "Assets", "الأصول", null, false),
                    [
                        new AccountTreeNodeResponse(
                            Account(110, "1110", "Cash", "النقدية", 100, true),
                            [])
                    ])
            ];

            return Task.FromResult(result);
        }

        public Task<AccountResponse> CreateAsync(
            CreateAccountRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> UpdateAsync(
            long accountId,
            UpdateAccountRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> DeactivateAsync(
            long accountId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountResponse> ReactivateAsync(
            long accountId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static AccountResponse Account(
            long id,
            string code,
            string nameEn,
            string nameAr,
            long? parentId,
            bool isPosting) =>
            new(
                id,
                code,
                nameEn,
                nameAr,
                parentId,
                "Asset",
                "Debit",
                isPosting,
                true,
                false,
                "None",
                false,
                false,
                false,
                "None",
                Convert.ToBase64String(BitConverter.GetBytes(id)));
    }
}
