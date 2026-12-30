using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FixedAssetsDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task FixedAssetsApiClientCoversCategoriesAssetsRegisterReportAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var category = CreateCategoryResponse(101, "MACH");
        var asset = CreateAssetResponse(201, "FA-001", 101);
        var report = CreateRegisterReportResponse(isReconciled: true);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/fixed-assets/categories", new[] { category }),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/fixed-assets/assets", new[] { asset }),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/fixed-assets/register-report", report),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/fixed-assets/register-report?asOfDate=2026-12-31", report),
            5 => CreateProblemResponse(HttpStatusCode.Forbidden, """{"code":"FA_PERMISSION_DENIED"}"""),
            6 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new FixedAssetsApiClient(http);

        client.SetAccessToken("  jwt-fixed-assets-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-fixed-assets-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-fixed-assets-token");
        var categories = await client.ListCategoriesAsync(token);
        Assert.Single(categories);
        Assert.Equal("MACH", categories[0].Code);

        var assets = await client.ListAssetsAsync(token);
        Assert.Single(assets);
        Assert.Equal("FA-001", assets[0].AssetCode);

        var defaultReport = await client.GetRegisterReportAsync(cancellationToken: token);
        Assert.Equal("JOD", defaultReport.BaseCurrencyCode);
        Assert.Equal(12000.000m, defaultReport.SubledgerTotalCostBase);

        var datedReport = await client.GetRegisterReportAsync(new DateOnly(2026, 12, 31), token);
        Assert.True(datedReport.IsReconciled);

        var forbidden = await Assert.ThrowsAsync<FixedAssetsApiException>(() => client.GetRegisterReportAsync(cancellationToken: token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("FA_PERMISSION_DENIED", forbidden.ProblemCode);
        Assert.Contains("403", forbidden.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ListCategoriesAsync(token));

        Assert.Null(new FixedAssetsApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new FixedAssetsApiException(HttpStatusCode.InternalServerError, "not-json").ProblemCode);
    }

    [Fact]
    public async Task WorkspaceViewModelRefreshKpiTotalsAndCultureSwitchWorkEndToEnd()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var category = CreateCategoryResponse(101, "MACH");
        var asset = CreateAssetResponse(201, "FA-001", 101);
        var report = CreateRegisterReportResponse(isReconciled: true);

        var client = new RecordingFixedAssetsApiClient
        {
            Categories = [category],
            Assets = [asset],
            RegisterReport = report
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new FixedAssetsWorkspaceViewModel(client, localization);

        Assert.True(viewModel.RefreshCommand.CanExecute(null));

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Single(viewModel.Categories);
        Assert.Single(viewModel.Assets);
        Assert.Single(viewModel.RegisterItems);
        Assert.Equal(12000.000m, viewModel.SubledgerTotalCostBase);
        Assert.Equal(2000.000m, viewModel.SubledgerTotalAccumulatedDepreciationBase);
        Assert.Equal(10000.000m, viewModel.SubledgerTotalNetBookValueBase);
        Assert.Equal(12000.000m, viewModel.GlAssetCostBalanceBase);
        Assert.Equal(2000.000m, viewModel.GlAccumulatedDepreciationBalanceBase);
        Assert.Equal("JOD", viewModel.BaseCurrencyCode);
        Assert.True(viewModel.IsReconciled);
        Assert.False(viewModel.IsBusy);

        // Culture switch en-US <-> ar-JO re-renders localized StatusMessage
        var englishStatus = viewModel.StatusMessage;
        Assert.Contains("1", englishStatus, StringComparison.Ordinal);

        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);

        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Unreconciled state update on subsequent refresh
        client.RegisterReport = CreateRegisterReportResponse(isReconciled: false);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsReconciled);
        Assert.Equal(11500.000m, viewModel.GlAssetCostBalanceBase);
    }

    [Fact]
    public async Task WorkspaceViewModelHandlesErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingFixedAssetsApiClient();
        var viewModel = new FixedAssetsWorkspaceViewModel(client, new LocalizationService("en-US"));

        // API exception with RFC 9457 problem code
        client.NextException = new FixedAssetsApiException(HttpStatusCode.Conflict, """{"code":"FA_PERIOD_LOCKED"}""");
        await viewModel.RefreshAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("FA_PERIOD_LOCKED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // API exception without problem code
        client.NextException = new FixedAssetsApiException(HttpStatusCode.ServiceUnavailable, "maintenance");
        await viewModel.RefreshAsync(token);
        Assert.Contains("503", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("-", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // Unexpected exception
        client.NextException = new InvalidOperationException("Failure");
        await viewModel.RefreshAsync(token);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        Assert.False(viewModel.IsBusy);

        // Busy guard blocks re-entrant refresh calls
        client.NextException = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BlockingGate = gate;

        var inFlight = viewModel.RefreshAsync(token);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.RefreshCommand.CanExecute(null));

        var listCalls = client.ListCategoriesCalls;
        await viewModel.RefreshAsync(token);
        Assert.Equal(listCalls, client.ListCategoriesCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void MainWindowNavigationRespectsFixedAssetsViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var mainViewModel = new MainWindowViewModel(
            new ServerHealthClient(http),
            new LocalizationService("en-US"));

        Assert.False(mainViewModel.CanViewFixedAssets);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                41,
                "sales-only",
                "Sales User",
                [PermissionKeys.SalesDocumentsView]));

        Assert.False(mainViewModel.CanViewFixedAssets);
        mainViewModel.NavigateCommand.Execute("FixedAssets");
        Assert.Equal("Home", mainViewModel.SelectedDestination);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                42,
                "asset-accountant",
                "Asset Accountant",
                [PermissionKeys.FixedAssetsView]));

        Assert.True(mainViewModel.CanViewFixedAssets);
        mainViewModel.NavigateCommand.Execute("FixedAssets");
        Assert.Equal("FixedAssets", mainViewModel.SelectedDestination);
    }

    private static AssetCategoryResponse CreateCategoryResponse(long id, string code) =>
        new(
            Id: id,
            CompanyId: 1,
            Code: code,
            Name: "Production Machinery",
            DefaultUsefulLifeMonths: 60,
            DefaultDepreciationMethod: "StraightLine",
            DefaultDecliningBalanceRatePercent: null,
            AssetCostAccountId: 1500,
            AccumulatedDepreciationAccountId: 1550,
            DepreciationExpenseAccountId: 6200,
            DisposalGainAccountId: 7100,
            DisposalLossAccountId: 7200,
            ImpairmentLossAccountId: 7300,
            IsActive: true,
            RowVersion: RowVersion);

    private static FixedAssetResponse CreateAssetResponse(long id, string assetCode, long categoryId) =>
        new(
            Id: id,
            CompanyId: 1,
            AssetCode: assetCode,
            Name: "CNC Milling Machine",
            CategoryId: categoryId,
            ParentAssetId: null,
            SerialNumber: "SN-9001",
            Location: "Amman Plant",
            CustodianName: "Operations Lead",
            BranchId: 1,
            DepartmentId: 10,
            CostCenterId: 20,
            ProjectId: null,
            SupplierDocumentLineId: null,
            AcquisitionJournalEntryId: 500,
            AcquisitionDate: new DateOnly(2026, 1, 1),
            InServiceDate: new DateOnly(2026, 1, 1),
            AcquisitionCurrencyCode: "JOD",
            AcquisitionCostTransaction: 12000.000m,
            AcquisitionExchangeRate: 1.000000m,
            AcquisitionCostBase: 12000.000m,
            SalvageValueBase: 1000.000m,
            UsefulLifeMonths: 60,
            DepreciationMethod: "StraightLine",
            DecliningBalanceRatePercent: null,
            AccumulatedDepreciationBase: 2000.000m,
            ImpairmentTotalBase: 0.000m,
            NetBookValueBase: 10000.000m,
            DepreciationPeriodsPosted: 12,
            Status: "Active",
            RowVersion: RowVersion);

    private static FixedAssetRegisterReportResponse CreateRegisterReportResponse(bool isReconciled) =>
        new(
            AsOfDate: new DateOnly(2026, 12, 31),
            BaseCurrencyCode: "JOD",
            TotalAssetCount: 1,
            ActiveAssetCount: 1,
            SubledgerTotalCostBase: 12000.000m,
            SubledgerTotalAccumulatedDepreciationBase: 2000.000m,
            SubledgerTotalNetBookValueBase: 10000.000m,
            GlAssetCostBalanceBase: isReconciled ? 12000.000m : 11500.000m,
            GlAccumulatedDepreciationBalanceBase: 2000.000m,
            CostDifferenceBase: isReconciled ? 0.000m : 500.000m,
            AccumulatedDepreciationDifferenceBase: 0.000m,
            NetBookValueDifferenceBase: isReconciled ? 0.000m : 500.000m,
            IsReconciled: isReconciled,
            Assets:
            [
                new AssetRegisterSummaryItemResponse(
                    FixedAssetId: 201,
                    AssetCode: "FA-001",
                    AssetName: "CNC Milling Machine",
                    CategoryCode: "MACH",
                    Status: "Active",
                    InServiceDate: new DateOnly(2026, 1, 1),
                    AcquisitionCostBase: 12000.000m,
                    AccumulatedDepreciationBase: 2000.000m,
                    ImpairmentTotalBase: 0.000m,
                    NetBookValueBase: 10000.000m,
                    SalvageValueBase: 1000.000m)
            ]);

    private static Task<HttpResponseMessage> AssertRequestAndJsonAsync<T>(
        HttpRequestMessage request,
        HttpMethod expectedMethod,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedMethod, request.Method);
        Assert.Equal(expectedPathAndQuery, request.RequestUri?.PathAndQuery);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload, options: WebJsonOptions)
        });
    }

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string json) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            return responder(request, call, cancellationToken);
        }
    }

    private sealed class RecordingFixedAssetsApiClient : IFixedAssetsApiClient
    {
        public IReadOnlyList<AssetCategoryResponse> Categories { get; set; } = [];
        public IReadOnlyList<FixedAssetResponse> Assets { get; set; } = [];
        public FixedAssetRegisterReportResponse RegisterReport { get; set; } = CreateRegisterReportResponse(isReconciled: true);
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int ListCategoriesCalls { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<IReadOnlyList<AssetCategoryResponse>> ListCategoriesAsync(
            CancellationToken cancellationToken = default)
        {
            ListCategoriesCalls++;
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }

            return Categories;
        }

        public Task<IReadOnlyList<FixedAssetResponse>> ListAssetsAsync(
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Assets);
        }

        public Task<FixedAssetRegisterReportResponse> GetRegisterReportAsync(
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(RegisterReport);
        }
    }
}
