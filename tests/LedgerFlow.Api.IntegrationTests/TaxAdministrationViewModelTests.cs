using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class TaxAdministrationViewModelTests
{
    private static readonly string VersionOne = Convert.ToBase64String(BitConverter.GetBytes(1L));
    private static readonly string VersionTwo = Convert.ToBase64String(BitConverter.GetBytes(2L));

    [Fact]
    public async Task LoadPopulatesPeriodsAndReportsMissingActivation()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Single(viewModel.Periods);
        Assert.False(viewModel.IsActivationConfigured);
        Assert.Contains("not activated", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        client.Activation = Activation(VersionOne);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.IsActivationConfigured);
        Assert.Equal("ISTD-SYNTHETIC-2026", viewModel.AuthorityReference);
        Assert.Equal(new DateTime(2026, 12, 31), viewModel.ReviewValidUntil);
        Assert.Contains("activation is recorded", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PeriodCommandsRequireDatesSelectionAndReasonBeforeTheApiCall()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.CreatePeriodAsync(cancellationToken);
        Assert.Contains("required", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.NewPeriodStartDate = new DateTime(2026, 12, 31);
        viewModel.NewPeriodEndDate = new DateTime(2026, 12, 1);
        await viewModel.CreatePeriodAsync(cancellationToken);
        Assert.Contains("must not precede", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.CreatePeriodCalls);

        viewModel.NewPeriodStartDate = new DateTime(2027, 1, 1);
        viewModel.NewPeriodEndDate = new DateTime(2027, 1, 31);
        await viewModel.CreatePeriodAsync(cancellationToken);
        Assert.Equal(1, client.CreatePeriodCalls);
        Assert.Equal(new CreateTaxPeriodRequest(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)), client.LastCreatePeriod);
        Assert.Null(viewModel.NewPeriodStartDate);

        await viewModel.CloseSelectedPeriodAsync(cancellationToken);
        Assert.Contains("Select a tax period", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.SelectedPeriod = Period(VersionOne, "Open");
        Assert.Equal(new DateTime(2026, 12, 1), viewModel.SubledgerFromDate);
        Assert.Equal(new DateTime(2026, 12, 31), viewModel.SubledgerToDate);

        await viewModel.CloseSelectedPeriodAsync(cancellationToken);
        Assert.Contains("reason is required", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.ChangeStatusCalls);

        viewModel.PeriodChangeReason = " Return prepared ";
        await viewModel.CloseSelectedPeriodAsync(cancellationToken);
        Assert.Equal(1, client.ChangeStatusCalls);
        Assert.Equal(new ChangeTaxPeriodStatusRequest("Closed", VersionOne, "Return prepared"), client.LastChangeStatus);
        Assert.Equal("Closed", viewModel.SelectedPeriod!.Status);
        Assert.Equal(VersionTwo, viewModel.SelectedPeriod.RowVersion);
        Assert.Contains("Closed", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(string.Empty, viewModel.PeriodChangeReason);

        viewModel.PeriodChangeReason = "Return filed";
        await viewModel.FileSelectedPeriodAsync(cancellationToken);
        Assert.Equal("Filed", client.LastChangeStatus!.Status);
        Assert.Equal(VersionTwo, client.LastChangeStatus.RowVersion);

        viewModel.PeriodChangeReason = "Correction";
        await viewModel.ReopenSelectedPeriodAsync(cancellationToken);
        Assert.Equal("Open", client.LastChangeStatus!.Status);
    }

    [Fact]
    public async Task ActivationSaveRequiresEvidenceAndCarriesTheRowVersion()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.SaveActivationAsync(cancellationToken);
        Assert.Contains("are required", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.AuthorityReference = " ISTD-SYNTHETIC-2026 ";
        viewModel.ProfessionalReviewReference = " PR-TAX-SYNTHETIC ";
        viewModel.AuthorityVerifiedOn = new DateTime(2026, 6, 1);
        viewModel.ReviewValidUntil = new DateTime(2026, 5, 31);
        viewModel.ActivationReason = "Initial activation";
        await viewModel.SaveActivationAsync(cancellationToken);
        Assert.Contains("must not precede", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.SetActivationCalls);

        viewModel.ReviewValidUntil = new DateTime(2026, 12, 31);
        await viewModel.SaveActivationAsync(cancellationToken);
        Assert.Equal(1, client.SetActivationCalls);
        Assert.NotNull(client.LastActivation);
        Assert.Equal("ISTD-SYNTHETIC-2026", client.LastActivation.AuthorityReference);
        Assert.Equal("PR-TAX-SYNTHETIC", client.LastActivation.ProfessionalReviewReference);
        Assert.Null(client.LastActivation.RowVersion);
        Assert.True(viewModel.IsActivationConfigured);
        Assert.Contains("active until", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.ActivationIsActive = false;
        viewModel.ActivationReason = "Suspend";
        await viewModel.SaveActivationAsync(cancellationToken);
        Assert.Equal(VersionOne, client.LastActivation.RowVersion);
        Assert.False(client.LastActivation.IsActive);
        Assert.Contains("inactive", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SubledgerAndReversalUseTheSelectedOriginalDocumentLine()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.LoadSubledgerAsync(cancellationToken);
        Assert.Contains("are required", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.SubledgerFromDate = new DateTime(2026, 12, 1);
        viewModel.SubledgerToDate = new DateTime(2026, 12, 31);
        await viewModel.LoadSubledgerAsync(cancellationToken);

        Assert.NotNull(client.LastSubledgerRange);
        Assert.Equal(new DateOnly(2026, 12, 1), client.LastSubledgerRange.Value.From);
        Assert.Equal(new DateOnly(2026, 12, 31), client.LastSubledgerRange.Value.To);
        Assert.Equal(2, viewModel.SubledgerLines.Count);
        Assert.Single(viewModel.SubledgerTotals);
        Assert.Equal(0m, viewModel.OutputTax);
        Assert.Equal(-8.000m, viewModel.NetTaxPayable);
        Assert.Equal(8.000m, viewModel.RecoverableInputTax);

        await viewModel.ReverseSelectedDocumentAsync(cancellationToken);
        Assert.Contains("Select a tax document line", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.SelectedSubledgerLine = viewModel.SubledgerLines.Single(line => line.IsReversal);
        viewModel.ReversalPostingDate = new DateTime(2026, 12, 20);
        viewModel.ReversalReason = "Error";
        await viewModel.ReverseSelectedDocumentAsync(cancellationToken);
        Assert.Contains("cannot be reversed", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.ReverseCalls);

        viewModel.SelectedSubledgerLine = viewModel.SubledgerLines.Single(line => !line.IsReversal);
        viewModel.ReversalReason = " ";
        await viewModel.ReverseSelectedDocumentAsync(cancellationToken);
        Assert.Contains("are required", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.ReverseCalls);

        viewModel.ReversalReason = " Invoice issued in error ";
        await viewModel.ReverseSelectedDocumentAsync(cancellationToken);
        Assert.Equal(1, client.ReverseCalls);
        Assert.Equal(41, client.LastReverseJournalId);
        Assert.Equal("Invoice issued in error", client.LastReverse!.Reason);
        Assert.Equal(new DateOnly(2026, 12, 20), client.LastReverse.PostingDate);
        Assert.NotEqual(Guid.Empty, client.LastReverse.CommandId);
        Assert.Contains("RX-2026-000001", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReconciliationShowsBalancedAndUnbalancedTaxAccounts()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        await viewModel.ReconcileAsync(cancellationToken);
        Assert.Contains("are required", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(0, client.ReconcileCalls);

        viewModel.SubledgerFromDate = new DateTime(2026, 12, 1);
        viewModel.SubledgerToDate = new DateTime(2026, 12, 31);
        await viewModel.ReconcileAsync(cancellationToken);
        Assert.Equal(1, client.ReconcileCalls);
        Assert.Equal(2, viewModel.ReconciliationAccounts.Count);
        Assert.Contains("all 2 tax accounts agree", viewModel.StatusMessage, StringComparison.Ordinal);

        client.ReconciliationBalanced = false;
        await viewModel.ReconcileAsync(cancellationToken);
        Assert.Contains("1 of 2 tax accounts differ", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(viewModel.ReconciliationAccounts, account => !account.IsBalanced && account.Difference == 5.000m);
    }

    [Fact]
    public async Task ServerRejectionShowsTheProblemCodeWithoutEscapingTheViewModel()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient { Reject = true };
        var viewModel = new TaxAdministrationViewModel(client)
        {
            SubledgerFromDate = new DateTime(2026, 12, 1),
            SubledgerToDate = new DateTime(2026, 12, 31)
        };

        await viewModel.LoadSubledgerAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("TAX_ACTIVATION_REQUIRED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task ArabicCultureLocalizesStatusAndPeriodStateNames()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new TaxAdministrationViewModel(client, new LocalizationService("ar-JO"))
        {
            SelectedPeriod = Period(VersionOne, "Open"),
            PeriodChangeReason = "إعداد الإقرار"
        };

        await viewModel.CloseSelectedPeriodAsync(TestContext.Current.CancellationToken);

        Assert.Contains("مغلقة", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    private static TaxPeriodResponse Period(string rowVersion, string status) =>
        new(5, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), status, null, null, null, rowVersion);

    private static TaxActivationResponse Activation(string rowVersion) =>
        new(
            true,
            "ISTD-SYNTHETIC-2026",
            new DateOnly(2026, 1, 1),
            "PR-TAX-SYNTHETIC",
            new DateOnly(2026, 12, 31),
            20,
            new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc),
            rowVersion);

    private sealed class RecordingClient : ITaxAdministrationApiClient
    {
        public bool Reject { get; init; }
        public TaxActivationResponse? Activation { get; set; }
        public int CreatePeriodCalls { get; private set; }
        public int ChangeStatusCalls { get; private set; }
        public int SetActivationCalls { get; private set; }
        public int ReverseCalls { get; private set; }
        public CreateTaxPeriodRequest? LastCreatePeriod { get; private set; }
        public ChangeTaxPeriodStatusRequest? LastChangeStatus { get; private set; }
        public SetTaxActivationRequest? LastActivation { get; private set; }
        public ReverseTaxDocumentRequest? LastReverse { get; private set; }
        public long LastReverseJournalId { get; private set; }
        public (DateOnly From, DateOnly To)? LastSubledgerRange { get; private set; }
        public bool ReconciliationBalanced { get; set; } = true;
        public int ReconcileCalls { get; private set; }

        public Task<TaxReconciliationResponse> GetReconciliationAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            ReconcileCalls++;
            return Task.FromResult(new TaxReconciliationResponse(
                fromDate,
                toDate,
                ReconciliationBalanced,
                [
                    new TaxReconciliationAccountResponse(2210, "2210", -17.600m, ReconciliationBalanced ? -17.600m : -12.600m, ReconciliationBalanced ? 0m : 5.000m, ReconciliationBalanced),
                    new TaxReconciliationAccountResponse(1410, "1410", 8.000m, 8.000m, 0m, true)
                ]));
        }

        public Task<IReadOnlyList<TaxPeriodResponse>> ListPeriodsAsync(CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            return Task.FromResult<IReadOnlyList<TaxPeriodResponse>>([Period(VersionOne, "Open")]);
        }

        public Task<TaxPeriodResponse> CreatePeriodAsync(CreateTaxPeriodRequest request, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            CreatePeriodCalls++;
            LastCreatePeriod = request;
            return Task.FromResult(new TaxPeriodResponse(6, request.StartDate, request.EndDate, "Open", null, null, null, VersionOne));
        }

        public Task<TaxPeriodResponse> ChangePeriodStatusAsync(long taxPeriodId, ChangeTaxPeriodStatusRequest request, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            ChangeStatusCalls++;
            LastChangeStatus = request;
            return Task.FromResult(new TaxPeriodResponse(
                taxPeriodId,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 31),
                request.Status,
                20,
                new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc),
                request.Reason,
                VersionTwo));
        }

        public Task<TaxActivationResponse?> GetActivationAsync(CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            return Task.FromResult(Activation);
        }

        public Task<TaxActivationResponse> SetActivationAsync(SetTaxActivationRequest request, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            SetActivationCalls++;
            LastActivation = request;
            Activation = new TaxActivationResponse(
                request.IsActive,
                request.AuthorityReference,
                request.AuthorityVerifiedOn,
                request.ProfessionalReviewReference,
                request.ReviewValidUntil,
                20,
                new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc),
                VersionOne);
            return Task.FromResult(Activation);
        }

        public Task<TaxSubledgerResponse> GetSubledgerAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            LastSubledgerRange = (fromDate, toDate);
            return Task.FromResult(new TaxSubledgerResponse(
                fromDate,
                toDate,
                "JOD",
                0m,
                8.000m,
                0m,
                -8.000m,
                [new TaxSubledgerCodeTotalResponse("IN-STD", "Input", "Standard", 1, 50.000m, 8.000m, 8.000m, 0m)],
                [
                    new TaxSubledgerLineResponse(1, 41, "TX-2026-000001", fromDate, fromDate, "IN-STD", "Input", "Standard", "Original", false, 1, 50.000m, 8.000m, 8.000m, 0m),
                    new TaxSubledgerLineResponse(2, 42, "RX-2026-000001", toDate, fromDate, "OUT-STD", "Output", "Standard", "Original", true, -1, -110.000m, -17.600m, 0m, 0m)
                ]));
        }

        public Task<TaxDocumentReversalResponse> ReverseDocumentAsync(long journalEntryId, ReverseTaxDocumentRequest request, CancellationToken cancellationToken)
        {
            ThrowIfRejected();
            ReverseCalls++;
            LastReverseJournalId = journalEntryId;
            LastReverse = request;
            return Task.FromResult(new TaxDocumentReversalResponse(
                journalEntryId,
                "TX-2026-000001",
                journalEntryId + 1,
                "RX-2026-000001",
                request.PostingDate,
                58.000m,
                58.000m,
                1,
                request.Reason,
                20,
                new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc)));
        }

        private void ThrowIfRejected()
        {
            if (Reject)
            {
                throw new TaxAdministrationApiException(
                    HttpStatusCode.BadRequest,
                    """{"code":"TAX_ACTIVATION_REQUIRED","title":"Validation failed"}""");
            }
        }
    }
}
