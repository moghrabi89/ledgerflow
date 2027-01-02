using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PayablesAgingViewModelTests
{
    [Fact]
    public async Task LoadRequiresDateAndPositiveSupplierBeforeTheApiCall()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new PayablesAgingViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.LoadAsync(cancellationToken);
        Assert.Contains("as-of date", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.AsOfDate = new DateTime(2026, 12, 31);
        viewModel.SupplierPartyIdText = "-4";
        await viewModel.LoadAsync(cancellationToken);
        Assert.Contains("positive number", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task LoadPopulatesRowsAndReportsReconciliation()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient { Response = Aging(isReconciled: true, difference: 0m) };
        var viewModel = new PayablesAgingViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        viewModel.AsOfDate = new DateTime(2026, 12, 31);
        viewModel.SupplierPartyIdText = " 3 ";
        await viewModel.LoadAsync(cancellationToken);

        Assert.Equal(1, client.Calls);
        Assert.Equal(new DateOnly(2026, 12, 31), client.LastAsOf);
        Assert.Equal(3, client.LastSupplier);
        Assert.Single(viewModel.Rows);
        Assert.True(viewModel.IsReconciled);
        Assert.Equal(116.000m, viewModel.Totals!.Total);
        Assert.Contains("reconciles to the ledger", viewModel.StatusMessage, StringComparison.Ordinal);

        client.Response = Aging(isReconciled: false, difference: 5.000m);
        viewModel.SupplierPartyIdText = string.Empty;
        await viewModel.LoadAsync(cancellationToken);

        Assert.Null(client.LastSupplier);
        Assert.False(viewModel.IsReconciled);
        Assert.Equal(5.000m, viewModel.Difference);
        Assert.Contains("does NOT reconcile", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task ServerRejectionIsReportedWithStatusAndCode()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient
        {
            Failure = new PurchasingApiException(
                HttpStatusCode.Forbidden,
                "{\"code\":\"PERMISSION_DENIED\"}")
        };
        var viewModel = new PayablesAgingViewModel(client) { AsOfDate = new DateTime(2026, 12, 31) };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Contains("403", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("PERMISSION_DENIED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Empty(viewModel.Rows);
        Assert.False(viewModel.IsBusy);
    }

    private static PayablesAgingResponse Aging(bool isReconciled, decimal difference)
    {
        var totals = new PayablesAgingTotalsResponse(116.000m, 0m, 0m, 0m, 0m, 116.000m);
        var row = new PayablesAgingRowResponse(
            3,
            "SUP-003",
            "Synthetic Supplier",
            totals,
            0m,
            0m,
            116.000m,
            116.000m,
            0m,
            []);
        return new PayablesAgingResponse(
            new DateOnly(2026, 12, 31),
            totals,
            0m,
            0m,
            116.000m,
            116.000m + difference,
            difference,
            isReconciled,
            [row]);
    }

    private sealed class RecordingClient : IPurchasingApiClient
    {
        public PayablesAgingResponse? Response { get; set; }

        public Exception? Failure { get; set; }

        public int Calls { get; private set; }

        public DateOnly? LastAsOf { get; private set; }

        public long? LastSupplier { get; private set; }

        public Task<PayablesAgingResponse> GetPayablesAgingAsync(
            DateOnly asOfDate,
            long? supplierPartyId,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastAsOf = asOfDate;
            LastSupplier = supplierPartyId;
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(Response!);
        }

        public Task<IReadOnlyList<SupplierDocumentResponse>> ListDocumentsAsync(
            long? supplierPartyId = null,
            string? status = null,
            int take = 100,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SupplierDocumentResponse> CreateDraftAsync(
            CreateSupplierDocumentRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SupplierDocumentResponse?> GetSupplierDocumentAsync(
            long supplierDocumentId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TaxDocumentPostResponse> PostSupplierDocumentAsync(
            long supplierDocumentId,
            PostSupplierDocumentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TaxDocumentReversalResponse> ReverseSupplierDocumentAsync(
            long supplierDocumentId,
            ReverseSupplierDocumentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
