using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FixedAssetsEndpointsTests
{
    [Fact]
    public async Task FixedAssetsRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FixedAssetsTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        var unauthenticatedResponses = new List<HttpResponseMessage>
        {
            await anonymous.GetAsync("/api/v1/fixed-assets/categories", cancellationToken),
            await anonymous.GetAsync("/api/v1/fixed-assets/assets", cancellationToken),
            await anonymous.GetAsync("/api/v1/fixed-assets/assets/1", cancellationToken),
            await anonymous.GetAsync("/api/v1/fixed-assets/register-report?asOfDate=2026-12-31", cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/fixed-assets/categories",
                new CreateAssetCategoryRequest(
                    "IT-EQ",
                    "IT Equipment",
                    36,
                    "StraightLine",
                    null,
                    1510,
                    1590,
                    6110,
                    4910,
                    6910,
                    6920),
                cancellationToken)
        };

        try
        {
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var rowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));
        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/fixed-assets/categories", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/categories",
                new CreateAssetCategoryRequest(
                    "IT-EQ",
                    "IT Equipment",
                    36,
                    "StraightLine",
                    null,
                    1510,
                    1590,
                    6110,
                    4910,
                    6910,
                    6920),
                cancellationToken),
            await accountant.GetAsync("/api/v1/fixed-assets/assets", cancellationToken),
            await accountant.GetAsync("/api/v1/fixed-assets/assets/1", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets",
                new CapitalizeFixedAssetRequest(
                    Guid.NewGuid(),
                    "FA-001",
                    "Server Rack",
                    1,
                    null,
                    "SN-001",
                    "HQ",
                    "Ops Lead",
                    null,
                    null,
                    null,
                    null,
                    null,
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 1, 1),
                    "JOD",
                    3600.000m,
                    1m,
                    0m,
                    null,
                    null,
                    null,
                    2110,
                    "Initial capitalization"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets/1/reverse-capitalization",
                new ReverseFixedAssetEventRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 1, 15),
                    "Entered in error",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets/1/transfers",
                new TransferFixedAssetRequest(
                    new DateOnly(2026, 2, 1),
                    "Branch 2",
                    "Branch Manager",
                    2,
                    null,
                    null,
                    null,
                    "Relocation",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets/1/dispose",
                new DisposeFixedAssetRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    "Sale",
                    2000.000m,
                    1110,
                    "Sold to third party",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets/1/disposals/1/reverse",
                new ReverseFixedAssetEventRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 7, 1),
                    "Sale cancelled",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/assets/1/impair",
                new ImpairFixedAssetRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 5, 1),
                    300.000m,
                    "Damaged hardware",
                    rowVersion),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/depreciation-runs",
                new RunPeriodDepreciationRequest(
                    Guid.NewGuid(),
                    1,
                    new DateOnly(2026, 1, 31),
                    "Jan 2026 depreciation"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/fixed-assets/depreciation-runs/1/reverse",
                new ReverseFixedAssetEventRequest(
                    Guid.NewGuid(),
                    new DateOnly(2026, 2, 1),
                    "Recalculate Jan 2026",
                    rowVersion),
                cancellationToken),
            await accountant.GetAsync("/api/v1/fixed-assets/register-report?asOfDate=2026-12-31", cancellationToken)
        };

        try
        {
            Assert.Equal(13, forbidden.Count);
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbidden)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task DomainValidationConflictAndNotFoundErrorsReturnRfc9457ProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FixedAssetsTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "fixed-assets-admin", "FixedAssets-Admin-2026!", cancellationToken);

        // 404 when asset does not exist
        using (var notFound = await admin.GetAsync("/api/v1/fixed-assets/assets/9999", cancellationToken))
        {
            await AssertProblemAsync(
                notFound,
                HttpStatusCode.NotFound,
                FixedAssetsService.AssetNotFoundErrorCode,
                cancellationToken);
        }

        // 400 for invalid depreciation method on category
        using (var badCategoryMethod = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "BAD-METH",
                       "Bad Method",
                       36,
                       "SumOfYears",
                       null,
                       1510,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            await AssertProblemAsync(
                badCategoryMethod,
                HttpStatusCode.BadRequest,
                "FA_INVALID_DEPRECIATION_METHOD",
                cancellationToken);
        }

        // 400 for invalid depreciation method override on asset capitalization
        using (var badAssetMethod = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "FA-BAD-METH",
                       "Bad Method Asset",
                       1,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       new DateOnly(2026, 1, 1),
                       new DateOnly(2026, 1, 1),
                       "JOD",
                       1200.000m,
                       1m,
                       0m,
                       null,
                       "UnitsOfProduction",
                       null,
                       2110,
                       "Invalid method"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                badAssetMethod,
                HttpStatusCode.BadRequest,
                "FA_INVALID_DEPRECIATION_METHOD",
                cancellationToken);
        }

        // 400 for invalid disposal kind
        using (var badDisposalKind = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets/1/dispose",
                   new DisposeFixedAssetRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 6, 30),
                       "Donation",
                       0m,
                       null,
                       "Invalid kind",
                       Convert.ToBase64String(BitConverter.GetBytes(1L))),
                   cancellationToken))
        {
            await AssertProblemAsync(
                badDisposalKind,
                HttpStatusCode.BadRequest,
                "FA_INVALID_DISPOSAL_KIND",
                cancellationToken);
        }

        // 422 for missing GL account
        using (var missingGl = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "NO-GL",
                       "Missing GL Category",
                       36,
                       "StraightLine",
                       null,
                       9999,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            await AssertProblemAsync(
                missingGl,
                HttpStatusCode.UnprocessableEntity,
                FixedAssetsService.GlAccountNotFoundErrorCode,
                cancellationToken);
        }

        // Create category and verify 409 for duplicate code
        AssetCategoryResponse category;
        using (var createdCategory = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "VEHICLES",
                       "Fleet Vehicles",
                       60,
                       "StraightLine",
                       null,
                       1510,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createdCategory.StatusCode);
            category = await createdCategory.Content.ReadFromJsonAsync<AssetCategoryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Category response was empty.");
        }

        using (var duplicateCategory = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "VEHICLES",
                       "Duplicate Fleet",
                       60,
                       "StraightLine",
                       null,
                       1510,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            await AssertProblemAsync(
                duplicateCategory,
                HttpStatusCode.Conflict,
                "FA_DUPLICATE_CATEGORY_CODE",
                cancellationToken);
        }

        // Capitalize asset and verify 409 for duplicate asset code
        FixedAssetResponse asset;
        using (var createdAsset = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "VEH-001",
                       "Delivery Van",
                       category.Id,
                       null,
                       "VIN-001",
                       "Amman Depot",
                       "Fleet Manager",
                       null,
                       null,
                       null,
                       null,
                       null,
                       new DateOnly(2026, 1, 1),
                       new DateOnly(2026, 1, 1),
                       "JOD",
                       6000.000m,
                       1m,
                       0m,
                       null,
                       null,
                       null,
                       2110,
                       "Van capitalization"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createdAsset.StatusCode);
            asset = await createdAsset.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Asset response was empty.");
        }

        using (var duplicateAsset = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "VEH-001",
                       "Duplicate Van",
                       category.Id,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       new DateOnly(2026, 1, 1),
                       new DateOnly(2026, 1, 1),
                       "JOD",
                       6000.000m,
                       1m,
                       0m,
                       null,
                       null,
                       null,
                       2110,
                       "Duplicate van"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                duplicateAsset,
                HttpStatusCode.Conflict,
                "FA_DUPLICATE_ASSET_CODE",
                cancellationToken);
        }

        // 409 for stale rowVersion concurrency conflict on transfer
        using (var staleTransfer = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{asset.Id}/transfers",
                   new TransferFixedAssetRequest(
                       new DateOnly(2026, 2, 1),
                       "Zarqa Depot",
                       "Ops Lead",
                       null,
                       null,
                       null,
                       null,
                       "Stale transfer",
                       Convert.ToBase64String(BitConverter.GetBytes(999L))),
                   cancellationToken))
        {
            await AssertProblemAsync(
                staleTransfer,
                HttpStatusCode.Conflict,
                "FA_CONCURRENCY_CONFLICT",
                cancellationToken);
        }

        // 409 for LIFO depreciation reversal violation
        DepreciationRunResponse run1;
        using (var r1 = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/depreciation-runs",
                   new RunPeriodDepreciationRequest(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Period 1"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
            run1 = await r1.Content.ReadFromJsonAsync<DepreciationRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Run 1 response was empty.");
        }

        using (var r2 = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/depreciation-runs",
                   new RunPeriodDepreciationRequest(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Period 2"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        }

        using (var lifoViolation = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/depreciation-runs/{run1.Id}/reverse",
                   new ReverseFixedAssetEventRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 3, 1),
                       "Out-of-order reversal",
                       run1.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(
                lifoViolation,
                HttpStatusCode.Conflict,
                "FA_DEPRECIATION_REVERSAL_LIFO_VIOLATION",
                cancellationToken);
        }

        // 404 from KeyNotFoundException path
        factory.FixedAssetsStore.ThrowKeyNotFoundOnNextTransfer = true;
        using (var keyNotFound = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{asset.Id}/transfers",
                   new TransferFixedAssetRequest(
                       new DateOnly(2026, 3, 2),
                       "Irbid Depot",
                       "Branch Lead",
                       null,
                       null,
                       null,
                       null,
                       "Trigger KeyNotFoundException",
                       asset.RowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(
                keyNotFound,
                HttpStatusCode.NotFound,
                "FA_RESOURCE_NOT_FOUND",
                cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksMutatingFixedAssetsRoutesWith503()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FixedAssetsTestWebApplicationFactory(maintenanceModeEnabled: true);
        using var admin = await AuthenticatedAsync(factory, "fixed-assets-admin", "FixedAssets-Admin-2026!", cancellationToken);

        using (var createCategory = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "MAINT-CAT",
                       "Blocked Category",
                       36,
                       "StraightLine",
                       null,
                       1510,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            await AssertProblemAsync(
                createCategory,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var capitalize = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "FA-MAINT",
                       "Blocked Asset",
                       1,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       null,
                       new DateOnly(2026, 1, 1),
                       new DateOnly(2026, 1, 1),
                       "JOD",
                       1000.000m,
                       1m,
                       0m,
                       null,
                       null,
                       null,
                       2110,
                       "Blocked"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                capitalize,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var runDepr = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/depreciation-runs",
                   new RunPeriodDepreciationRequest(
                       Guid.NewGuid(),
                       1,
                       new DateOnly(2026, 1, 31),
                       "Blocked run"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                runDepr,
                HttpStatusCode.ServiceUnavailable,
                "MAINTENANCE_MODE_ACTIVE",
                cancellationToken);
        }

        using (var listCategories = await admin.GetAsync("/api/v1/fixed-assets/categories", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listCategories.StatusCode);
        }

        using (var listAssets = await admin.GetAsync("/api/v1/fixed-assets/assets", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listAssets.StatusCode);
        }

        using (var report = await admin.GetAsync("/api/v1/fixed-assets/register-report?asOfDate=2026-12-31", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        }
    }

    [Fact]
    public async Task FixedAssetsEndToEndLifecycleWorks()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new FixedAssetsTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "fixed-assets-admin", "FixedAssets-Admin-2026!", cancellationToken);

        // 1. Create & list categories
        AssetCategoryResponse category;
        using (var createCat = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/categories",
                   new CreateAssetCategoryRequest(
                       "MACHINERY",
                       "Plant Machinery",
                       12,
                       "StraightLine",
                       null,
                       1510,
                       1590,
                       6110,
                       4910,
                       6910,
                       6920),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createCat.StatusCode);
            category = await createCat.Content.ReadFromJsonAsync<AssetCategoryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Category response was empty.");
        }

        Assert.Equal("MACHINERY", category.Code);
        Assert.Equal("StraightLine", category.DefaultDepreciationMethod);

        using (var listCats = await admin.GetAsync("/api/v1/fixed-assets/categories", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listCats.StatusCode);
            var cats = await listCats.Content.ReadFromJsonAsync<AssetCategoryResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(cats);
            Assert.Single(cats);
        }

        // 2. Capitalize primary asset (1,200.000 JOD, 12 months SL -> 100.000/month) and a secondary asset to reverse
        FixedAssetResponse primaryAsset;
        using (var cap1 = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "MACH-001",
                       "CNC Lathe",
                       category.Id,
                       null,
                       "SN-CNC-001",
                       "Plant A",
                       "Shop Supervisor",
                       1,
                       10,
                       100,
                       null,
                       null,
                       new DateOnly(2026, 1, 1),
                       new DateOnly(2026, 1, 1),
                       "JOD",
                       1200.000m,
                       1m,
                       0m,
                       12,
                       "StraightLine",
                       null,
                       2110,
                       "Capitalize CNC Lathe"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cap1.StatusCode);
            primaryAsset = await cap1.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Primary asset response was empty.");
        }

        Assert.Equal("MACH-001", primaryAsset.AssetCode);
        Assert.Equal(1200.000m, primaryAsset.AcquisitionCostBase);
        Assert.Equal(1200.000m, primaryAsset.NetBookValueBase);
        Assert.Equal("Active", primaryAsset.Status);

        FixedAssetResponse tempAsset;
        using (var cap2 = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/assets",
                   new CapitalizeFixedAssetRequest(
                       Guid.NewGuid(),
                       "MACH-002",
                       "Mistaken Entry",
                       category.Id,
                       null,
                       null,
                       "Plant A",
                       "Shop Supervisor",
                       1,
                       null,
                       null,
                       null,
                       null,
                       new DateOnly(2026, 1, 2),
                       new DateOnly(2026, 1, 2),
                       "JOD",
                       500.000m,
                       1m,
                       0m,
                       null,
                       null,
                       null,
                       2110,
                       "Duplicate entry to reverse"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cap2.StatusCode);
            tempAsset = await cap2.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Secondary asset response was empty.");
        }

        // List & Get asset
        using (var listAssets = await admin.GetAsync("/api/v1/fixed-assets/assets", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listAssets.StatusCode);
            var assets = await listAssets.Content.ReadFromJsonAsync<FixedAssetResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(assets);
            Assert.Equal(2, assets.Length);
        }

        using (var getAsset = await admin.GetAsync($"/api/v1/fixed-assets/assets/{primaryAsset.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getAsset.StatusCode);
            var fetched = await getAsset.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(primaryAsset.Id, fetched.Id);
        }

        // 3. Reverse capitalization on tempAsset
        using (var revCap = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{tempAsset.Id}/reverse-capitalization",
                   new ReverseFixedAssetEventRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 1, 3),
                       "Created in error",
                       tempAsset.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revCap.StatusCode);
            var reversedAsset = await revCap.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversedAsset);
            Assert.Equal("Reversed", reversedAsset.Status);
        }

        // 4. Transfer primaryAsset to Plant B
        using (var transferResp = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{primaryAsset.Id}/transfers",
                   new TransferFixedAssetRequest(
                       new DateOnly(2026, 1, 10),
                       "Plant B",
                       "Plant B Lead",
                       2,
                       20,
                       200,
                       null,
                       "Moved to Plant B",
                       primaryAsset.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, transferResp.StatusCode);
            var transfer = await transferResp.Content.ReadFromJsonAsync<AssetTransferResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(transfer);
            Assert.Equal("Plant A", transfer.FromLocation);
            Assert.Equal("Plant B", transfer.ToLocation);
            Assert.Equal("Shop Supervisor", transfer.FromCustodianName);
            Assert.Equal("Plant B Lead", transfer.ToCustodianName);
        }

        // 5. Run period depreciation (Period 1 -> 100.000 JOD)
        DepreciationRunResponse run1;
        using (var runResp = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/depreciation-runs",
                   new RunPeriodDepreciationRequest(
                       Guid.NewGuid(),
                       1,
                       new DateOnly(2026, 1, 31),
                       "Jan 2026 depreciation"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, runResp.StatusCode);
            run1 = await runResp.Content.ReadFromJsonAsync<DepreciationRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Depreciation run response was empty.");
        }

        Assert.Equal("Posted", run1.Status);
        Assert.Equal(1, run1.AssetCount);
        Assert.Equal(100.000m, run1.TotalDepreciationBase);
        Assert.Single(run1.Lines);

        // 6. Reverse depreciation run
        using (var revRunResp = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/depreciation-runs/{run1.Id}/reverse",
                   new ReverseFixedAssetEventRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 2, 1),
                       "Reverse Jan run",
                       run1.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revRunResp.StatusCode);
            var reversedRun = await revRunResp.Content.ReadFromJsonAsync<DepreciationRunResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversedRun);
            Assert.Equal("Reversed", reversedRun.Status);
        }

        // 7. Re-run period depreciation (Period 1 -> 100.000 JOD, NBV becomes 1100.000)
        using (var rerunResp = await admin.PostAsJsonAsync(
                   "/api/v1/fixed-assets/depreciation-runs",
                   new RunPeriodDepreciationRequest(
                       Guid.NewGuid(),
                       1,
                       new DateOnly(2026, 1, 31),
                       "Re-post Jan 2026 depreciation"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rerunResp.StatusCode);
        }

        // Reload primaryAsset to get latest RowVersion
        primaryAsset = await GetAssetOrThrowAsync(admin, primaryAsset.Id, cancellationToken);
        Assert.Equal(100.000m, primaryAsset.AccumulatedDepreciationBase);
        Assert.Equal(1100.000m, primaryAsset.NetBookValueBase);

        // 8. Impair primaryAsset by 200.000 JOD -> AccumDepr 300.000, NBV 900.000
        using (var impairResp = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{primaryAsset.Id}/impair",
                   new ImpairFixedAssetRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 2, 15),
                       200.000m,
                       "Spindle wear impairment",
                       primaryAsset.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, impairResp.StatusCode);
            var impairment = await impairResp.Content.ReadFromJsonAsync<AssetImpairmentResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(impairment);
            Assert.Equal(200.000m, impairment.ImpairmentAmountBase);
            Assert.Equal(1100.000m, impairment.NetBookValueBeforeBase);
            Assert.Equal(900.000m, impairment.NetBookValueAfterBase);
            Assert.Equal("Posted", impairment.Status);
        }

        primaryAsset = await GetAssetOrThrowAsync(admin, primaryAsset.Id, cancellationToken);
        Assert.Equal(300.000m, primaryAsset.AccumulatedDepreciationBase);
        Assert.Equal(200.000m, primaryAsset.ImpairmentTotalBase);
        Assert.Equal(900.000m, primaryAsset.NetBookValueBase);

        // 9. Dispose primaryAsset (Sale for 1000.000 -> Gain 100.000)
        AssetDisposalResponse disposal;
        using (var disposeResp = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{primaryAsset.Id}/dispose",
                   new DisposeFixedAssetRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 3, 1),
                       "Sale",
                       1000.000m,
                       1110,
                       "Sold CNC Lathe",
                       primaryAsset.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, disposeResp.StatusCode);
            disposal = await disposeResp.Content.ReadFromJsonAsync<AssetDisposalResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Disposal response was empty.");
        }

        Assert.Equal("Sale", disposal.DisposalKind);
        Assert.Equal(1000.000m, disposal.ProceedsBase);
        Assert.Equal(900.000m, disposal.NetBookValueAtDisposalBase);
        Assert.Equal(100.000m, disposal.GainOrLossBase);
        Assert.Equal("Posted", disposal.Status);

        // 10. Reverse disposal -> asset restored to Active
        using (var revDispResp = await admin.PostAsJsonAsync(
                   $"/api/v1/fixed-assets/assets/{primaryAsset.Id}/disposals/{disposal.Id}/reverse",
                   new ReverseFixedAssetEventRequest(
                       Guid.NewGuid(),
                       new DateOnly(2026, 3, 2),
                       "Buyer defaulted",
                       disposal.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revDispResp.StatusCode);
            var reversedDisposal = await revDispResp.Content.ReadFromJsonAsync<AssetDisposalResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversedDisposal);
            Assert.Equal("Reversed", reversedDisposal.Status);
        }

        primaryAsset = await GetAssetOrThrowAsync(admin, primaryAsset.Id, cancellationToken);
        Assert.Equal("Active", primaryAsset.Status);

        // 11. Register report with GL reconciliation
        using (var reportResp = await admin.GetAsync("/api/v1/fixed-assets/register-report?asOfDate=2026-12-31", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reportResp.StatusCode);
            var report = await reportResp.Content.ReadFromJsonAsync<FixedAssetRegisterReportResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(report);
            Assert.Equal("JOD", report.BaseCurrencyCode);
            Assert.Equal(2, report.TotalAssetCount);
            Assert.Equal(1, report.ActiveAssetCount);
            Assert.Equal(1200.000m, report.SubledgerTotalCostBase);
            Assert.Equal(300.000m, report.SubledgerTotalAccumulatedDepreciationBase);
            Assert.Equal(900.000m, report.SubledgerTotalNetBookValueBase);
            Assert.Equal(1200.000m, report.GlAssetCostBalanceBase);
            Assert.Equal(300.000m, report.GlAccumulatedDepreciationBalanceBase);
            Assert.True(report.IsReconciled);
            Assert.Equal(2, report.Assets.Count);
        }
    }

    private static async Task<FixedAssetResponse> GetAssetOrThrowAsync(
        HttpClient client,
        long assetId,
        CancellationToken cancellationToken)
    {
        using var resp = await client.GetAsync($"/api/v1/fixed-assets/assets/{assetId}", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return await resp.Content.ReadFromJsonAsync<FixedAssetResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Asset response was empty.");
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        FixedAssetsTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "integration-test"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return client;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
    }

    private sealed class FixedAssetsTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;

        public FixedAssetsTestWebApplicationFactory(bool maintenanceModeEnabled = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new FixedAssetsTestSecurityIdentityStore(Store, passwordHasher);
        }

        public FixedAssetsTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryFixedAssetsStore FixedAssetsStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<IFixedAssetsStore>();
                services.AddSingleton<IFixedAssetsStore>(FixedAssetsStore);
                services.RemoveAll<IWorkflowStore>();
                services.AddSingleton<IWorkflowStore>(new NoWorkflowPolicyStore());

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class FixedAssetsTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public FixedAssetsTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [501] = new(
                    501,
                    1,
                    "fixed-assets-admin",
                    "Fixed Assets Administrator",
                    passwordHasher.HashPassword("FixedAssets-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.FixedAssetsView,
                        PermissionKeys.FixedAssetsManage,
                        PermissionKeys.FixedAssetsDepreciate,
                        PermissionKeys.FixedAssetsDispose
                    ])
            };
        }

        public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        {
            var local = _users.Values.SingleOrDefault(
                user => string.Equals(user.Username, username, StringComparison.Ordinal));
            return local is not null
                ? Task.FromResult<SecurityUser?>(local)
                : _inner.FindByUsernameAsync(username, cancellationToken);
        }

        public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
            _users.TryGetValue(userId, out var user)
                ? Task.FromResult<SecurityUser?>(user)
                : _inner.FindByIdAsync(userId, cancellationToken);

        public Task<AuthenticationFailureState> RecordFailedLoginAsync(
            long userId,
            int maxFailedAccessAttempts,
            TimeSpan lockoutDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.FromResult(new AuthenticationFailureState(1, null, false))
                : _inner.RecordFailedLoginAsync(userId, maxFailedAccessAttempts, lockoutDuration, nowUtc, cancellationToken);

        public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.RecordSuccessfulLoginAsync(userId, nowUtc, cancellationToken);

        public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.UpdatePasswordHashAsync(userId, passwordHash, cancellationToken);

        public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(auditEntry, cancellationToken);
    }

    private sealed class InMemoryFixedAssetsStore : IFixedAssetsStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, FixedAssetGlAccountInfo> _glAccounts = new()
        {
            [1110] = new(1110, "1110", "Cash / Bank", true, true, false, false),
            [1510] = new(1510, "1510", "Fixed Assets Cost", true, true, false, false),
            [1590] = new(1590, "1590", "Accumulated Depreciation", true, true, false, false),
            [2110] = new(2110, "2110", "Accounts Payable Clearing", true, true, false, false),
            [4910] = new(4910, "4910", "Gain on Disposal", true, true, false, false),
            [6110] = new(6110, "6110", "Depreciation Expense", true, true, false, false),
            [6910] = new(6910, "6910", "Loss on Disposal", true, true, false, false),
            [6920] = new(6920, "6920", "Impairment Loss", true, true, false, false)
        };
        private readonly Dictionary<long, FixedAssetCategoryRecord> _categories = [];
        private readonly Dictionary<long, FixedAssetRecord> _assets = [];
        private readonly Dictionary<long, FixedAssetDepreciationRunRecord> _runs = [];
        private readonly Dictionary<long, List<FixedAssetDepreciationLineRecord>> _runLines = [];
        private readonly List<FixedAssetTransferRecord> _transfers = [];
        private readonly Dictionary<long, FixedAssetDisposalRecord> _disposals = [];
        private readonly List<FixedAssetImpairmentRecord> _impairments = [];

        private long _nextCategoryId = 10;
        private long _nextAssetId = 100;
        private long _nextRunId = 200;
        private long _nextRunLineId = 300;
        private long _nextTransferId = 400;
        private long _nextDisposalId = 500;
        private long _nextImpairmentId = 600;
        private long _nextJournalId = 9000;
        private long _rowVersionCounter = 1;

        public bool ThrowKeyNotFoundOnNextTransfer { get; set; }

        public Task<FixedAssetCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<FixedAssetCompanyContext?>(
                companyId == 1 ? new FixedAssetCompanyContext(1, "JOD", 3) : null);

        public Task<FixedAssetCurrencyInfo?> GetCurrencyAsync(
            long companyId,
            string currencyCode,
            CancellationToken cancellationToken)
        {
            if (companyId != 1)
            {
                return Task.FromResult<FixedAssetCurrencyInfo?>(null);
            }

            return currencyCode.ToUpperInvariant() switch
            {
                "JOD" => Task.FromResult<FixedAssetCurrencyInfo?>(new FixedAssetCurrencyInfo("JOD", 3, true)),
                "USD" => Task.FromResult<FixedAssetCurrencyInfo?>(new FixedAssetCurrencyInfo("USD", 2, true)),
                _ => Task.FromResult<FixedAssetCurrencyInfo?>(null)
            };
        }

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<decimal?>(null);

        public Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(
            long companyId,
            long glAccountId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(companyId == 1 ? _glAccounts.GetValueOrDefault(glAccountId) : null);
            }
        }

        public Task<FixedAssetCategoryRecord?> GetCategoryByIdAsync(
            long companyId,
            long categoryId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _categories.TryGetValue(categoryId, out var cat) && cat.CompanyId == companyId ? cat : null);
            }
        }

        public Task<IReadOnlyList<FixedAssetCategoryRecord>> ListCategoriesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<FixedAssetCategoryRecord> result = _categories.Values
                    .Where(c => c.CompanyId == companyId)
                    .OrderBy(c => c.Id)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<FixedAssetCategoryRecord> CreateCategoryAsync(
            FixedAssetCategoryRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_categories.Values.Any(c =>
                        c.CompanyId == record.CompanyId &&
                        string.Equals(c.Code, record.Code, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new FixedAssetDomainException(
                        "FA_DUPLICATE_CATEGORY_CODE",
                        $"Asset category code '{record.Code}' already exists.");
                }

                record.Id = ++_nextCategoryId;
                record.RowVersion = NextRowVersion();
                _categories[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<FixedAssetDetailsRow?> GetAssetByIdAsync(
            long companyId,
            long assetId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset) || asset.CompanyId != companyId)
                {
                    return Task.FromResult<FixedAssetDetailsRow?>(null);
                }

                return Task.FromResult<FixedAssetDetailsRow?>(BuildDetailsRow(asset));
            }
        }

        public Task<IReadOnlyList<FixedAssetDetailsRow>> ListAssetsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<FixedAssetDetailsRow> result = _assets.Values
                    .Where(a => a.CompanyId == companyId)
                    .OrderBy(a => a.Id)
                    .Select(BuildDetailsRow)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<FixedAssetDetailsRow> CapitalizeAssetAsync(
            long companyId,
            Guid commandId,
            FixedAssetCategoryRecord category,
            string assetCode,
            string name,
            long? parentAssetId,
            string? serialNumber,
            string? location,
            string? custodianName,
            long? branchId,
            long? departmentId,
            long? costCenterId,
            long? projectId,
            long? supplierDocumentLineId,
            DateOnly acquisitionDate,
            DateOnly inServiceDate,
            string currencyCode,
            decimal acquisitionCostTransaction,
            decimal exchangeRate,
            decimal acquisitionCostBase,
            decimal salvageValueBase,
            int usefulLifeMonths,
            DepreciationMethod depreciationMethod,
            decimal? decliningBalanceRatePercent,
            long offsetAccountId,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_assets.Values.Any(a =>
                        a.CompanyId == companyId &&
                        string.Equals(a.AssetCode, assetCode, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new FixedAssetDomainException(
                        "FA_DUPLICATE_ASSET_CODE",
                        $"Fixed asset code '{assetCode}' already exists.");
                }

                var asset = new FixedAssetRecord
                {
                    Id = ++_nextAssetId,
                    CompanyId = companyId,
                    AssetCode = assetCode,
                    Name = name,
                    Description = description,
                    SerialNumber = serialNumber,
                    CategoryId = category.Id,
                    ParentAssetId = parentAssetId,
                    BranchId = branchId,
                    DepartmentId = departmentId,
                    CostCenterId = costCenterId,
                    ProjectId = projectId,
                    Location = location,
                    Custodian = custodianName,
                    AcquisitionDate = acquisitionDate,
                    InServiceDate = inServiceDate,
                    CurrencyCode = currencyCode,
                    ExchangeRate = exchangeRate,
                    AcquisitionCostTransaction = acquisitionCostTransaction,
                    AcquisitionCostBase = acquisitionCostBase,
                    SalvageValueBase = salvageValueBase,
                    AccumulatedDepreciationBase = 0m,
                    NetBookValueBase = acquisitionCostBase,
                    UsefulLifeMonths = usefulLifeMonths,
                    DepreciationMethod = (byte)depreciationMethod,
                    DecliningBalanceRatePercent = decliningBalanceRatePercent,
                    Status = (byte)FixedAssetStatus.Active,
                    SupplierDocumentLineId = supplierDocumentLineId,
                    AcquisitionJournalEntryId = ++_nextJournalId,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                _assets[asset.Id] = asset;
                return Task.FromResult(BuildDetailsRow(asset));
            }
        }

        public Task<FixedAssetDetailsRow> ReverseCapitalizationAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset) || asset.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                VerifyRowVersion(asset.RowVersion, expectedRowVersion);
                asset.Status = (byte)FixedAssetStatus.Reversed;
                asset.ReversalJournalEntryId = ++_nextJournalId;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();
                return Task.FromResult(BuildDetailsRow(asset));
            }
        }

        public Task<FixedAssetDepreciationRunResult> RunPeriodDepreciationAsync(
            long companyId,
            Guid commandId,
            long accountingPeriodId,
            DateOnly runDate,
            string? notes,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_runs.Values.Any(r =>
                        r.CompanyId == companyId &&
                        r.AccountingPeriodId == accountingPeriodId &&
                        r.Status == (byte)DepreciationRunStatus.Posted))
                {
                    throw new FixedAssetDomainException(
                        "FA_DEPRECIATION_RUN_ALREADY_POSTED",
                        $"A posted depreciation run already exists for period {accountingPeriodId}.");
                }

                var eligible = _assets.Values
                    .Where(a => a.CompanyId == companyId && a.Status == (byte)FixedAssetStatus.Active)
                    .OrderBy(a => a.Id)
                    .ToArray();

                if (eligible.Length == 0)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.NoEligibleAssetsForPeriodErrorCode,
                        "No active depreciable assets are eligible for this period.");
                }

                var runId = ++_nextRunId;
                var lines = new List<FixedAssetDepreciationLineRecord>(eligible.Length);
                var details = new List<FixedAssetDepreciationLineDetail>(eligible.Length);
                var totalDepr = 0m;

                foreach (var asset in eligible)
                {
                    var monthly = CurrencyRules.RoundMonetary(
                        (asset.AcquisitionCostBase - asset.SalvageValueBase) / asset.UsefulLifeMonths,
                        baseCurrencyScale);
                    var remaining = asset.NetBookValueBase - asset.SalvageValueBase;
                    var amount = Math.Min(monthly, remaining);
                    if (amount <= 0m)
                    {
                        continue;
                    }

                    var beforeAccum = asset.AccumulatedDepreciationBase;
                    var beforeNbv = asset.NetBookValueBase;
                    asset.AccumulatedDepreciationBase = CurrencyRules.RoundMonetary(beforeAccum + amount, baseCurrencyScale);
                    asset.NetBookValueBase = CurrencyRules.RoundMonetary(beforeNbv - amount, baseCurrencyScale);
                    asset.LastDepreciationPeriodId = accountingPeriodId;
                    asset.UpdatedAtUtc = occurredAtUtc;
                    asset.RowVersion = NextRowVersion();
                    totalDepr += amount;

                    var line = new FixedAssetDepreciationLineRecord
                    {
                        Id = ++_nextRunLineId,
                        CompanyId = companyId,
                        DepreciationRunId = runId,
                        FixedAssetId = asset.Id,
                        DepreciationAmountBase = amount,
                        AccumulatedDepreciationBeforeBase = beforeAccum,
                        AccumulatedDepreciationAfterBase = asset.AccumulatedDepreciationBase,
                        NetBookValueBeforeBase = beforeNbv,
                        NetBookValueAfterBase = asset.NetBookValueBase,
                        WasProRata = false,
                        WasCappedAtSalvage = amount < monthly,
                        BecameFullyDepreciated = asset.NetBookValueBase == asset.SalvageValueBase,
                        CreatedAtUtc = occurredAtUtc
                    };
                    lines.Add(line);
                    details.Add(new FixedAssetDepreciationLineDetail(line, asset.AssetCode, asset.Name));
                }

                var run = new FixedAssetDepreciationRunRecord
                {
                    Id = runId,
                    CompanyId = companyId,
                    RunNumber = string.Format(CultureInfo.InvariantCulture, "DEP-{0:D5}", runId),
                    AccountingPeriodId = accountingPeriodId,
                    RunDate = runDate,
                    Status = (byte)DepreciationRunStatus.Posted,
                    AssetCount = lines.Count,
                    TotalDepreciationBase = CurrencyRules.RoundMonetary(totalDepr, baseCurrencyScale),
                    JournalEntryId = ++_nextJournalId,
                    Notes = notes,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                _runs[run.Id] = run;
                _runLines[run.Id] = lines;
                return Task.FromResult(new FixedAssetDepreciationRunResult(run, details));
            }
        }

        public Task<FixedAssetDepreciationRunResult> ReverseDepreciationRunAsync(
            long companyId,
            long depreciationRunId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_runs.TryGetValue(depreciationRunId, out var run) || run.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        "FA_DEPRECIATION_RUN_NOT_FOUND",
                        $"Depreciation run {depreciationRunId} was not found.");
                }

                VerifyRowVersion(run.RowVersion, expectedRowVersion);

                var laterPostedExists = _runs.Values.Any(r =>
                    r.CompanyId == companyId &&
                    r.Status == (byte)DepreciationRunStatus.Posted &&
                    r.AccountingPeriodId > run.AccountingPeriodId);
                if (laterPostedExists)
                {
                    throw new FixedAssetDomainException(
                        "FA_DEPRECIATION_REVERSAL_LIFO_VIOLATION",
                        "Depreciation runs must be reversed in reverse chronological (LIFO) order.");
                }

                var lines = _runLines[run.Id];
                var details = new List<FixedAssetDepreciationLineDetail>(lines.Count);
                foreach (var line in lines)
                {
                    var asset = _assets[line.FixedAssetId];
                    asset.AccumulatedDepreciationBase -= line.DepreciationAmountBase;
                    asset.NetBookValueBase += line.DepreciationAmountBase;
                    asset.UpdatedAtUtc = occurredAtUtc;
                    asset.RowVersion = NextRowVersion();
                    details.Add(new FixedAssetDepreciationLineDetail(line, asset.AssetCode, asset.Name));
                }

                run.Status = (byte)DepreciationRunStatus.Reversed;
                run.ReversalJournalEntryId = ++_nextJournalId;
                run.ReversalReason = reason;
                run.ReversedByUserId = userId;
                run.ReversedAtUtc = occurredAtUtc;
                run.RowVersion = NextRowVersion();

                return Task.FromResult(new FixedAssetDepreciationRunResult(run, details));
            }
        }

        public Task<FixedAssetTransferRecord> TransferAssetAsync(
            long companyId,
            long assetId,
            DateOnly transferDate,
            string? toLocation,
            string? toCustodianName,
            long? toBranchId,
            long? toDepartmentId,
            long? toCostCenterId,
            long? toProjectId,
            string notes,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            if (ThrowKeyNotFoundOnNextTransfer)
            {
                ThrowKeyNotFoundOnNextTransfer = false;
                throw new KeyNotFoundException($"Fixed asset {assetId} was not found.");
            }

            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset) || asset.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                VerifyRowVersion(asset.RowVersion, expectedRowVersion);

                var transfer = new FixedAssetTransferRecord
                {
                    Id = ++_nextTransferId,
                    CompanyId = companyId,
                    FixedAssetId = asset.Id,
                    TransferDate = transferDate,
                    FromBranchId = asset.BranchId,
                    ToBranchId = toBranchId,
                    FromDepartmentId = asset.DepartmentId,
                    ToDepartmentId = toDepartmentId,
                    FromCostCenterId = asset.CostCenterId,
                    ToCostCenterId = toCostCenterId,
                    FromProjectId = asset.ProjectId,
                    ToProjectId = toProjectId,
                    FromLocation = asset.Location,
                    ToLocation = toLocation,
                    FromCustodian = asset.Custodian,
                    ToCustodian = toCustodianName,
                    Reason = notes,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc
                };

                asset.BranchId = toBranchId;
                asset.DepartmentId = toDepartmentId;
                asset.CostCenterId = toCostCenterId;
                asset.ProjectId = toProjectId;
                asset.Location = toLocation;
                asset.Custodian = toCustodianName;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _transfers.Add(transfer);
                return Task.FromResult(transfer);
            }
        }

        public Task<FixedAssetDisposalRecord> DisposeAssetAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly disposalDate,
            AssetDisposalKind disposalKind,
            decimal proceedsBase,
            long? proceedsAccountId,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset) || asset.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                VerifyRowVersion(asset.RowVersion, expectedRowVersion);

                var calc = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
                    new AssetDisposalCalculationInput(
                        (FixedAssetStatus)asset.Status,
                        disposalKind,
                        asset.InServiceDate,
                        disposalDate,
                        asset.AcquisitionCostBase,
                        asset.AccumulatedDepreciationBase,
                        proceedsBase,
                        baseCurrencyScale));

                var disposalId = ++_nextDisposalId;
                var disposal = new FixedAssetDisposalRecord
                {
                    Id = disposalId,
                    CompanyId = companyId,
                    DisposalNumber = string.Format(CultureInfo.InvariantCulture, "DSP-{0:D5}", disposalId),
                    FixedAssetId = asset.Id,
                    DisposalKind = (byte)disposalKind,
                    DisposalDate = disposalDate,
                    AcquisitionCostBase = asset.AcquisitionCostBase,
                    AccumulatedDepreciationBase = asset.AccumulatedDepreciationBase,
                    NetBookValueBase = calc.NetBookValueBase,
                    ProceedsBase = proceedsBase,
                    GainOrLossBase = calc.GainOrLossBase,
                    ProceedsAccountId = proceedsAccountId,
                    JournalEntryId = ++_nextJournalId,
                    Status = (byte)FixedAssetDisposalStatus.Posted,
                    Notes = reason,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                asset.Status = (byte)FixedAssetStatus.Disposed;
                asset.DisposedDate = disposalDate;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _disposals[disposal.Id] = disposal;
                return Task.FromResult(disposal);
            }
        }

        public Task<FixedAssetDisposalRecord> ReverseDisposalAsync(
            long companyId,
            long disposalId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_disposals.TryGetValue(disposalId, out var disposal) || disposal.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        "FA_DISPOSAL_NOT_FOUND",
                        $"Disposal {disposalId} was not found.");
                }

                VerifyRowVersion(disposal.RowVersion, expectedRowVersion);

                var asset = _assets[disposal.FixedAssetId];
                asset.Status = (byte)FixedAssetStatus.Active;
                asset.DisposedDate = null;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                disposal.Status = (byte)FixedAssetDisposalStatus.Reversed;
                disposal.ReversalJournalEntryId = ++_nextJournalId;
                disposal.ReversalReason = reason;
                disposal.ReversedByUserId = userId;
                disposal.ReversedAtUtc = occurredAtUtc;
                disposal.RowVersion = NextRowVersion();

                return Task.FromResult(disposal);
            }
        }

        public Task<FixedAssetImpairmentRecord> ImpairAssetAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly impairmentDate,
            decimal impairmentAmountBase,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset) || asset.CompanyId != companyId)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                VerifyRowVersion(asset.RowVersion, expectedRowVersion);

                var calc = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
                    new AssetImpairmentCalculationInput(
                        (FixedAssetStatus)asset.Status,
                        asset.AcquisitionCostBase,
                        asset.AccumulatedDepreciationBase,
                        asset.SalvageValueBase,
                        impairmentAmountBase,
                        baseCurrencyScale));

                var beforeAccum = asset.AccumulatedDepreciationBase;
                var beforeNbv = asset.NetBookValueBase;
                asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciationBase;
                asset.NetBookValueBase = calc.NewNetBookValueBase;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                var impairmentId = ++_nextImpairmentId;
                var impairment = new FixedAssetImpairmentRecord
                {
                    Id = impairmentId,
                    CompanyId = companyId,
                    ImpairmentNumber = string.Format(CultureInfo.InvariantCulture, "IMP-{0:D5}", impairmentId),
                    FixedAssetId = asset.Id,
                    ImpairmentDate = impairmentDate,
                    ImpairmentAmountBase = calc.ImpairmentAmountBase,
                    AccumulatedDepreciationBeforeBase = beforeAccum,
                    AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciationBase,
                    NetBookValueBeforeBase = beforeNbv,
                    NetBookValueAfterBase = calc.NewNetBookValueBase,
                    JournalEntryId = ++_nextJournalId,
                    Status = (byte)FixedAssetImpairmentStatus.Posted,
                    Reason = reason,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                _impairments.Add(impairment);
                return Task.FromResult(impairment);
            }
        }

        public Task<FixedAssetRegisterReportData?> LoadRegisterReportDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            if (companyId != 1)
            {
                return Task.FromResult<FixedAssetRegisterReportData?>(null);
            }

            lock (_gate)
            {
                var rows = _assets.Values
                    .Where(a => a.CompanyId == companyId)
                    .OrderBy(a => a.Id)
                    .Select(a =>
                    {
                        var categoryCode = _categories.TryGetValue(a.CategoryId, out var cat)
                            ? cat.Code
                            : string.Empty;
                        var impairmentTotal = _impairments
                            .Where(i => i.FixedAssetId == a.Id && i.Status == (byte)FixedAssetImpairmentStatus.Posted)
                            .Sum(i => i.ImpairmentAmountBase);
                        return new FixedAssetRegisterRow(a, categoryCode, impairmentTotal);
                    })
                    .ToArray();

                var activeAssets = rows
                    .Where(r => (FixedAssetStatus)r.Asset.Status is FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated)
                    .ToArray();

                var glCost = activeAssets.Sum(r => r.Asset.AcquisitionCostBase);
                var glAccumDepr = activeAssets.Sum(r => r.Asset.AccumulatedDepreciationBase);

                return Task.FromResult<FixedAssetRegisterReportData?>(
                    new FixedAssetRegisterReportData(
                        new FixedAssetCompanyContext(1, "JOD", 3),
                        rows,
                        glCost,
                        glAccumDepr));
            }
        }

        private FixedAssetDetailsRow BuildDetailsRow(FixedAssetRecord asset)
        {
            var impairmentTotal = _impairments
                .Where(i => i.FixedAssetId == asset.Id && i.Status == (byte)FixedAssetImpairmentStatus.Posted)
                .Sum(i => i.ImpairmentAmountBase);

            var postedPeriods = _runs.Values
                .Where(r => r.Status == (byte)DepreciationRunStatus.Posted)
                .SelectMany(r => _runLines.TryGetValue(r.Id, out var lines) ? lines : [])
                .Count(l => l.FixedAssetId == asset.Id);

            return new FixedAssetDetailsRow(asset, impairmentTotal, postedPeriods);
        }

        private static void VerifyRowVersion(byte[] current, byte[] expected)
        {
            if (!current.AsSpan().SequenceEqual(expected))
            {
                throw new FixedAssetDomainException(
                    "FA_CONCURRENCY_CONFLICT",
                    "The record was modified by another operation. Reload and retry.");
            }
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(++_rowVersionCounter);
    }
}
