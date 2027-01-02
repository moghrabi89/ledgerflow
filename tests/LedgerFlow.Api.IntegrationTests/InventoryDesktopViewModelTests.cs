using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class InventoryDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task InventoryApiClientCoversItemsWarehousesPolicyValuationReportAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var item = CreateItemResponse(101, "SKU-100");
        var warehouse = CreateWarehouseResponse(201, "WH-MAIN");
        var policy = CreateValuationPolicyResponse(301, "WeightedAverage");
        var report = CreateValuationReportResponse(isReconciled: true);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/items", new[] { item }),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/warehouses", new[] { warehouse }),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/valuation-policy", policy),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/valuation-policy?asOfDate=2026-12-31", policy),
            5 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/valuation-report", report),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/inventory/valuation-report?asOfDate=2026-12-31", report),
            8 => CreateProblemResponse(HttpStatusCode.Forbidden, """{"code":"INV_PERMISSION_DENIED"}"""),
            9 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new InventoryApiClient(http);

        client.SetAccessToken("  jwt-inventory-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-inventory-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-inventory-token");
        var items = await client.ListItemsAsync(token);
        Assert.Single(items);
        Assert.Equal("SKU-100", items[0].Sku);

        var warehouses = await client.ListWarehousesAsync(token);
        Assert.Single(warehouses);
        Assert.Equal("WH-MAIN", warehouses[0].Code);

        var activePolicy = await client.GetActiveValuationPolicyAsync(cancellationToken: token);
        Assert.NotNull(activePolicy);
        Assert.Equal("WeightedAverage", activePolicy.ValuationMethod);

        var datedPolicy = await client.GetActiveValuationPolicyAsync(new DateOnly(2026, 12, 31), token);
        Assert.NotNull(datedPolicy);
        Assert.Equal(301, datedPolicy.Id);

        Assert.Null(await client.GetActiveValuationPolicyAsync(new DateOnly(2025, 1, 1), token));

        var defaultReport = await client.GetValuationReportAsync(cancellationToken: token);
        Assert.Equal("JOD", defaultReport.BaseCurrencyCode);
        Assert.Equal(1250.000m, defaultReport.TotalSubledgerValuation);

        var datedReport = await client.GetValuationReportAsync(new DateOnly(2026, 12, 31), token);
        Assert.True(datedReport.IsReconciled);

        var forbidden = await Assert.ThrowsAsync<InventoryApiException>(() => client.GetValuationReportAsync(cancellationToken: token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("INV_PERMISSION_DENIED", forbidden.ProblemCode);
        Assert.Contains("403", forbidden.Message, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ListItemsAsync(token));

        Assert.Null(new InventoryApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new InventoryApiException(HttpStatusCode.InternalServerError, "not-json").ProblemCode);
    }

    [Fact]
    public async Task WorkspaceViewModelRefreshKpiTotalsAndCultureSwitchWorkEndToEnd()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var item = CreateItemResponse(101, "SKU-100");
        var warehouse = CreateWarehouseResponse(201, "WH-MAIN");
        var policy = CreateValuationPolicyResponse(301, "Fifo");
        var report = CreateValuationReportResponse(isReconciled: true, activeValuationMethod: "WeightedAverage");

        var client = new RecordingInventoryApiClient
        {
            Items = [item],
            Warehouses = [warehouse],
            Policy = policy,
            ValuationReport = report
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new InventoryWorkspaceViewModel(client, localization);

        Assert.True(viewModel.RefreshCommand.CanExecute(null));

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Single(viewModel.Items);
        Assert.Single(viewModel.Warehouses);
        Assert.Single(viewModel.ValuationBalances);
        Assert.Equal(1250.000m, viewModel.TotalSubledgerValuation);
        Assert.Equal(1250.000m, viewModel.GlInventoryControlBalance);
        Assert.Equal(0.000m, viewModel.ReconciliationDifference);
        Assert.Equal("WeightedAverage", viewModel.ActiveValuationMethod);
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

        // Fallback to active valuation policy when report method is blank and unreconciled difference
        client.ValuationReport = CreateValuationReportResponse(isReconciled: false, activeValuationMethod: "");
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Fifo", viewModel.ActiveValuationMethod);
        Assert.False(viewModel.IsReconciled);
        Assert.Equal(50.000m, viewModel.ReconciliationDifference);
    }

    [Fact]
    public async Task WorkspaceViewModelHandlesErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingInventoryApiClient();
        var viewModel = new InventoryWorkspaceViewModel(client, new LocalizationService("en-US"));

        // API exception with RFC 9457 problem code
        client.NextException = new InventoryApiException(HttpStatusCode.Conflict, """{"code":"INV_PERIOD_LOCKED"}""");
        await viewModel.RefreshAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("INV_PERIOD_LOCKED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // API exception without problem code
        client.NextException = new InventoryApiException(HttpStatusCode.ServiceUnavailable, "maintenance");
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

        var listCalls = client.ListItemsCalls;
        await viewModel.RefreshAsync(token);
        Assert.Equal(listCalls, client.ListItemsCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public async Task WorkspaceViewModelCreateItemValidatesAndAddsCreatedItem()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var created = CreateItemResponse(102, "SKU-200");
        var client = new RecordingInventoryApiClient { CreatedItem = created };
        var viewModel = new InventoryWorkspaceViewModel(client, new LocalizationService("en-US"));

        // Invalid / empty fields block API call
        await viewModel.CreateItemCommand.ExecuteAsync(null);
        Assert.Equal(0, client.CreateItemCalls);
        Assert.Empty(viewModel.Items);

        viewModel.NewItemCode = " SKU-200 ";
        viewModel.NewItemNameEn = " Hydraulic Pump ";
        viewModel.NewItemNameAr = " مضخة هيدروليك ";
        viewModel.NewBaseUnitOfMeasure = "ea";
        viewModel.NewInventoryAssetAccountIdText = "1200";
        viewModel.NewCogsAccountIdText = "5000";
        viewModel.NewVarianceAccountIdText = "5100";

        await viewModel.CreateItemCommand.ExecuteAsync(null);

        Assert.Equal(1, client.CreateItemCalls);
        Assert.NotNull(client.LastCreateItem);
        Assert.Equal("SKU-200", client.LastCreateItem!.Sku);
        Assert.Equal("Hydraulic Pump / مضخة هيدروليك", client.LastCreateItem.Name);
        Assert.Equal("EA", client.LastCreateItem.BaseUomCode);
        Assert.Equal(1200, client.LastCreateItem.InventoryAssetAccountId);
        Assert.Equal(5000, client.LastCreateItem.CogsAccountId);
        Assert.Equal(5100, client.LastCreateItem.VarianceAccountId);
        Assert.Equal(5100, client.LastCreateItem.GrniAccountId);
        Assert.Single(viewModel.Items);
        Assert.Equal(102, viewModel.Items[0].Id);
        Assert.Equal(string.Empty, viewModel.NewItemCode);
        Assert.Equal(string.Empty, viewModel.NewItemNameEn);
        Assert.Equal(string.Empty, viewModel.NewItemNameAr);
        Assert.False(viewModel.IsBusy);

        // Server error is reported cleanly
        client.NextException = new InventoryApiException(HttpStatusCode.Conflict, """{"code":"INV_DUPLICATE_SKU"}""");
        viewModel.NewItemCode = "SKU-200";
        viewModel.NewItemNameEn = "Duplicate";
        await viewModel.CreateItemCommand.ExecuteAsync(null);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("INV_DUPLICATE_SKU", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public void MainWindowNavigationRespectsInventoryViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var mainViewModel = new MainWindowViewModel(
            new ServerHealthClient(http),
            new LocalizationService("en-US"));

        Assert.False(mainViewModel.CanViewInventory);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                31,
                "sales-only",
                "Sales User",
                [PermissionKeys.SalesDocumentsView]));

        Assert.False(mainViewModel.CanViewInventory);
        mainViewModel.NavigateCommand.Execute("Inventory");
        Assert.Equal("Home", mainViewModel.SelectedDestination);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                32,
                "warehouse-clerk",
                "Warehouse Clerk",
                [PermissionKeys.InventoryView]));

        Assert.True(mainViewModel.CanViewInventory);
        mainViewModel.NavigateCommand.Execute("Inventory");
        Assert.Equal("Inventory", mainViewModel.SelectedDestination);
    }

    private static InventoryItemResponse CreateItemResponse(long id, string sku) =>
        new(
            Id: id,
            CompanyId: 1,
            Sku: sku,
            Name: "Industrial Bearing 6205",
            CategoryCode: "SPARES",
            BaseUomCode: "EA",
            IsStockable: true,
            TrackingMode: "BatchLot",
            InventoryAssetAccountId: 1200,
            CogsAccountId: 5000,
            VarianceAccountId: 5100,
            GrniAccountId: 2150,
            ReorderPoint: 10.000m,
            ReorderQuantity: 50.000m,
            SlowMovingDays: 90,
            NonMovingDays: 180,
            IsActive: true,
            RowVersion: RowVersion);

    private static WarehouseResponse CreateWarehouseResponse(long id, string code) =>
        new(
            Id: id,
            CompanyId: 1,
            Code: code,
            Name: "Amman Central Warehouse",
            BranchId: 1,
            CostCenterId: 10,
            IsActive: true,
            RowVersion: RowVersion);

    private static ValuationPolicyResponse CreateValuationPolicyResponse(long id, string method) =>
        new(
            Id: id,
            CompanyId: 1,
            EffectiveFromDate: new DateOnly(2026, 1, 1),
            ValuationMethod: method,
            AllowNegativeStock: false,
            Notes: "Standard policy",
            CreatedAtUtc: new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero),
            RowVersion: RowVersion);

    private static InventoryValuationReportResponse CreateValuationReportResponse(
        bool isReconciled,
        string activeValuationMethod = "WeightedAverage") =>
        new(
            AsOfDate: new DateOnly(2026, 12, 31),
            BaseCurrencyCode: "JOD",
            ActiveValuationMethod: activeValuationMethod,
            TotalSubledgerValuation: 1250.000m,
            GlInventoryControlBalance: isReconciled ? 1250.000m : 1200.000m,
            ReconciliationDifference: isReconciled ? 0.000m : 50.000m,
            IsReconciled: isReconciled,
            Items:
            [
                new StockBalanceItemResponse(
                    WarehouseId: 201,
                    WarehouseCode: "WH-MAIN",
                    ItemId: 101,
                    Sku: "SKU-100",
                    ItemName: "Industrial Bearing 6205",
                    QuantityOnHand: 50.000m,
                    AverageUnitCost: 25.000m,
                    TotalCostValue: 1250.000m,
                    ReorderPoint: 10.000m,
                    NeedsReorder: false,
                    SlowMovingClassification: "Active")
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

    private sealed class RecordingInventoryApiClient : IInventoryApiClient
    {
        public IReadOnlyList<InventoryItemResponse> Items { get; set; } = [];
        public InventoryItemResponse? CreatedItem { get; set; }
        public IReadOnlyList<WarehouseResponse> Warehouses { get; set; } = [];
        public ValuationPolicyResponse? Policy { get; set; } = CreateValuationPolicyResponse(301, "WeightedAverage");
        public InventoryValuationReportResponse ValuationReport { get; set; } = CreateValuationReportResponse(isReconciled: true);
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int ListItemsCalls { get; private set; }
        public int CreateItemCalls { get; private set; }
        public CreateInventoryItemRequest? LastCreateItem { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<IReadOnlyList<InventoryItemResponse>> ListItemsAsync(
            CancellationToken cancellationToken = default)
        {
            ListItemsCalls++;
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }

            return Items;
        }

        public Task<InventoryItemResponse> CreateItemAsync(
            CreateInventoryItemRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateItemCalls++;
            LastCreateItem = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatedItem ?? CreateItemResponse(101, request.Sku));
        }

        public Task<IReadOnlyList<WarehouseResponse>> ListWarehousesAsync(
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Warehouses);
        }

        public Task<ValuationPolicyResponse?> GetActiveValuationPolicyAsync(
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Policy);
        }

        public Task<InventoryValuationReportResponse> GetValuationReportAsync(
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(ValuationReport);
        }
    }
}
