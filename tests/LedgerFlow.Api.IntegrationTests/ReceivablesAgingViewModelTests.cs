using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ReceivablesAgingViewModelTests
{
    [Fact]
    public async Task LoadRequiresDateAndPositiveCustomerBeforeTheApiCall()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new ReceivablesAgingViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.LoadAsync(cancellationToken);
        Assert.Contains("as-of date", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.AsOfDate = new DateTime(2026, 12, 31);
        viewModel.CustomerPartyIdText = "-4";
        await viewModel.LoadAsync(cancellationToken);
        Assert.Contains("positive number", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.Calls);
        Assert.False(viewModel.HasReport);
    }

    [Fact]
    public async Task LoadPopulatesRowsAndReportsReconciliation()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient { Response = Aging(isReconciled: true, difference: 0m) };
        var viewModel = new ReceivablesAgingViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        viewModel.AsOfDate = new DateTime(2026, 12, 31);
        viewModel.CustomerPartyIdText = " 3 ";
        await viewModel.LoadAsync(cancellationToken);

        Assert.Equal(1, client.Calls);
        Assert.Equal(new DateOnly(2026, 12, 31), client.LastAsOf);
        Assert.Equal(3, client.LastCustomer);
        Assert.Single(viewModel.Rows);
        Assert.True(viewModel.HasReport);
        Assert.True(viewModel.IsReconciled);
        Assert.Equal("Reconciled to GL", viewModel.ReconciliationBadgeText);
        Assert.Equal(116.000m, viewModel.Totals!.Total);
        Assert.Equal(116.000m, viewModel.LedgerBalance);
        Assert.Equal(0m, viewModel.Difference);
        Assert.Contains("reconciles to the ledger", viewModel.StatusMessage, StringComparison.Ordinal);

        client.Response = Aging(isReconciled: false, difference: 5.000m);
        viewModel.CustomerPartyIdText = string.Empty;
        await viewModel.LoadAsync(cancellationToken);

        Assert.Null(client.LastCustomer);
        Assert.False(viewModel.IsReconciled);
        Assert.Equal("Out of balance", viewModel.ReconciliationBadgeText);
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
            Failure = new SalesApiException(
                HttpStatusCode.Forbidden,
                "{\"code\":\"PERMISSION_DENIED\"}")
        };
        var viewModel = new ReceivablesAgingViewModel(client) { AsOfDate = new DateTime(2026, 12, 31) };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Contains("403", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("PERMISSION_DENIED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Empty(viewModel.Rows);
        Assert.False(viewModel.IsBusy);
    }

    private static ReceivablesAgingResponse Aging(bool isReconciled, decimal difference)
    {
        var totals = new ReceivablesAgingTotalsResponse(116.000m, 0m, 0m, 0m, 0m, 116.000m);
        var row = new ReceivablesAgingRowResponse(
            3,
            "CUS-003",
            "Synthetic Customer",
            totals,
            0m,
            0m,
            116.000m,
            116.000m,
            0m,
            []);
        return new ReceivablesAgingResponse(
            new DateOnly(2026, 12, 31),
            null,
            totals,
            0m,
            0m,
            116.000m,
            116.000m + difference,
            difference,
            isReconciled,
            [row]);
    }

    private sealed class RecordingClient : ISalesApiClient
    {
        public ReceivablesAgingResponse? Response { get; set; }

        public Exception? Failure { get; set; }

        public int Calls { get; private set; }

        public DateOnly? LastAsOf { get; private set; }

        public long? LastCustomer { get; private set; }

        public Task<ReceivablesAgingResponse> GetReceivablesAgingAsync(
            DateOnly asOfDate,
            long? customerPartyId,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastAsOf = asOfDate;
            LastCustomer = customerPartyId;
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(Response!);
        }

        public Task<IReadOnlyList<CustomerDocumentResponse>> ListDocumentsAsync(
            long? customerPartyId = null,
            string? status = null,
            int take = 100,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CustomerDocumentResponse> CreateDraftAsync(
            CreateCustomerDocumentRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CustomerDocumentResponse?> GetCustomerDocumentAsync(
            long customerDocumentId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TaxDocumentPostResponse> PostCustomerDocumentAsync(
            long customerDocumentId,
            PostCustomerDocumentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TaxDocumentReversalResponse> ReverseCustomerDocumentAsync(
            long customerDocumentId,
            ReverseCustomerDocumentRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
