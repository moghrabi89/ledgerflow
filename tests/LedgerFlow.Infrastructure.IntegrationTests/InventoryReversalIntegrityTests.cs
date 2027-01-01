using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Inventory;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class InventoryReversalIntegrityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReverseTransferEitherLegAtomicallyReversesBothLegsAndPreservesTotalStockAndGl(
        bool reverseTransferOutLeg)
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvRevTrf_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var ct = CancellationToken.None;

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, includeVarianceAccount: true, ct);
            var store = new EfInventoryStore(connectionString);
            var service = new InventoryService(store);
            var actor = CreateActor(env.UserId, env.CompanyId);

            // Receive 10 units @ 10.000 = 100.000 into source warehouse.
            await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 10),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Initial receipt"),
                ct);

            // Transfer 10 units from source to destination warehouse.
            var transfer = await service.PostTransferAsync(
                actor,
                new PostStockTransferCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.DestinationWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 11),
                    Quantity: 10m,
                    UomCode: "EA",
                    Description: "Transfer to destination"),
                ct);

            var legToReverse = reverseTransferOutLeg ? transfer.TransferOut : transfer.TransferIn;
            var otherLeg = reverseTransferOutLeg ? transfer.TransferIn : transfer.TransferOut;

            var reversed = await service.ReverseMovementAsync(
                actor,
                new ReverseStockMovementCommand(
                    legToReverse.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 3, 12),
                    "Reverse transfer error",
                    legToReverse.RowVersion),
                ct);

            Assert.Equal(InventoryDocumentStatus.Reversed.ToString(), reversed.Status);

            // Verify both warehouse balances, both ledger entries, compensating entries, and GL reconciliation.
            await using (var context = CreateContext(connectionString))
            {
                var srcBalance = await context.StockBalances.AsNoTracking()
                    .SingleAsync(b => b.CompanyId == env.CompanyId && b.WarehouseId == env.SourceWarehouseId && b.ItemId == env.ItemId, ct);
                var dstBalance = await context.StockBalances.AsNoTracking()
                    .SingleAsync(b => b.CompanyId == env.CompanyId && b.WarehouseId == env.DestinationWarehouseId && b.ItemId == env.ItemId, ct);

                Assert.Equal(10m, srcBalance.QuantityOnHand);
                Assert.Equal(100.000m, srcBalance.TotalCostValue);
                Assert.Equal(0m, dstBalance.QuantityOnHand);
                Assert.Equal(0m, dstBalance.TotalCostValue);
                Assert.Equal(10m, srcBalance.QuantityOnHand + dstBalance.QuantityOnHand);

                var entries = await context.StockLedgerEntries.AsNoTracking()
                    .Where(e => e.CompanyId == env.CompanyId)
                    .ToArrayAsync(ct);

                var outEntry = entries.Single(e => e.Id == transfer.TransferOut.Id);
                var inEntry = entries.Single(e => e.Id == transfer.TransferIn.Id);
                Assert.Equal((int)InventoryDocumentStatus.Reversed, outEntry.Status);
                Assert.Equal((int)InventoryDocumentStatus.Reversed, inEntry.Status);

                var revOut = entries.Single(e => e.ReversalOfEntryId == transfer.TransferOut.Id);
                var revIn = entries.Single(e => e.ReversalOfEntryId == transfer.TransferIn.Id);
                Assert.Equal((int)StockMovementType.TransferIn, revOut.MovementType);
                Assert.Equal((int)StockMovementType.TransferOut, revIn.MovementType);
                Assert.NotNull(revOut.JournalEntryId);
                Assert.Equal(revOut.JournalEntryId, revIn.JournalEntryId);
            }

            // Reversing the counterpart leg must now fail closed (already reversed).
            var secondReverseEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
                service.ReverseMovementAsync(
                    actor,
                    new ReverseStockMovementCommand(
                        otherLeg.Id,
                        Guid.NewGuid(),
                        new DateOnly(2026, 3, 12),
                        "Attempt duplicate reverse",
                        otherLeg.RowVersion),
                    ct));
            Assert.Contains(
                secondReverseEx.ErrorCode,
                new[] { EfInventoryStore.EntryNotPostedErrorCode, EfInventoryStore.ConcurrencyConflictErrorCode, InventoryService.ReversalInsufficientOnHandErrorCode });

            var report = await service.GetValuationReportAsync(actor, new DateOnly(2026, 3, 31), ct);
            Assert.Equal(100.000m, report.TotalSubledgerValuation);
            Assert.Equal(100.000m, report.GlInventoryControlBalance);
            Assert.Equal(0m, report.ReconciliationDifference);
            Assert.True(report.IsReconciled);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReverseTransferWhenDestinationStockAlreadyConsumedFailsClosed()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvRevTrfFail_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var ct = CancellationToken.None;

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, includeVarianceAccount: true, ct);
            var store = new EfInventoryStore(connectionString);
            var service = new InventoryService(store);
            var actor = CreateActor(env.UserId, env.CompanyId);

            await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 10),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Initial receipt"),
                ct);

            var transfer = await service.PostTransferAsync(
                actor,
                new PostStockTransferCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.DestinationWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 11),
                    Quantity: 10m,
                    UomCode: "EA",
                    Description: "Transfer to destination"),
                ct);

            // Consume 4 units from destination warehouse.
            await service.PostIssueAsync(
                actor,
                new PostStockIssueCommand(
                    Guid.NewGuid(),
                    env.DestinationWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 12),
                    Quantity: 4m,
                    UomCode: "EA",
                    CustomerDocumentLineId: null,
                    BatchOrSerialNumber: null,
                    Description: "Partial issue at destination"),
                ct);

            // Reversing TransferOut must fail closed because destination only has 6 < 10 on hand.
            var ex = await Assert.ThrowsAsync<InventoryDomainException>(() =>
                service.ReverseMovementAsync(
                    actor,
                    new ReverseStockMovementCommand(
                        transfer.TransferOut.Id,
                        Guid.NewGuid(),
                        new DateOnly(2026, 3, 13),
                        "Should fail",
                        transfer.TransferOut.RowVersion),
                    ct));
            Assert.Equal(InventoryService.ReversalInsufficientOnHandErrorCode, ex.ErrorCode);

            await using var context = CreateContext(connectionString);
            var srcBalance = await context.StockBalances.AsNoTracking()
                .SingleAsync(b => b.CompanyId == env.CompanyId && b.WarehouseId == env.SourceWarehouseId && b.ItemId == env.ItemId, ct);
            var dstBalance = await context.StockBalances.AsNoTracking()
                .SingleAsync(b => b.CompanyId == env.CompanyId && b.WarehouseId == env.DestinationWarehouseId && b.ItemId == env.ItemId, ct);

            Assert.Equal(0m, srcBalance.QuantityOnHand);
            Assert.Equal(6m, dstBalance.QuantityOnHand);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReverseReceiptAfterPartialIssuePositiveVarianceBooksVarianceAndLeavesZeroGlDrift()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvRevPosVar_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var ct = CancellationToken.None;

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, includeVarianceAccount: true, ct);
            var store = new EfInventoryStore(connectionString);
            var service = new InventoryService(store);
            var actor = CreateActor(env.UserId, env.CompanyId);

            // R1: 10 @ 10.000 = 100.000
            await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 10),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Receipt R1"),
                ct);

            // R2: 10 @ 12.000 = 120.000 (total 20 @ 11.000 = 220.000)
            var r2 = await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 11),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 12.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Receipt R2"),
                ct);

            // Issue: 10 @ avg 11.000 = 110.000 (remaining 10 @ 11.000 = 110.000)
            await service.PostIssueAsync(
                actor,
                new PostStockIssueCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 12),
                    Quantity: 10m,
                    UomCode: "EA",
                    CustomerDocumentLineId: null,
                    BatchOrSerialNumber: null,
                    Description: "Partial issue at WAC 11"),
                ct);

            // Reverse R2 (10 @ 12.000 = 120.000): subledger removes 110, GL reversal removes 120, variance = +10.
            var reversed = await service.ReverseMovementAsync(
                actor,
                new ReverseStockMovementCommand(
                    r2.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 3, 13),
                    "Reverse R2 after partial issue",
                    r2.RowVersion),
                ct);

            Assert.Equal(InventoryDocumentStatus.Reversed.ToString(), reversed.Status);

            var report = await service.GetValuationReportAsync(actor, new DateOnly(2026, 3, 31), ct);
            Assert.Equal(0.000m, report.TotalSubledgerValuation);
            Assert.Equal(0.000m, report.GlInventoryControlBalance);
            Assert.Equal(0.000m, report.ReconciliationDifference);
            Assert.True(report.IsReconciled);

            await using var context = CreateContext(connectionString);
            var balance = await context.StockBalances.AsNoTracking()
                .SingleAsync(b => b.CompanyId == env.CompanyId && b.WarehouseId == env.SourceWarehouseId && b.ItemId == env.ItemId, ct);
            Assert.Equal(0m, balance.QuantityOnHand);
            Assert.Equal(0m, balance.TotalCostValue);

            var postedStatus = (byte)JournalStatus.Posted;
            var varianceAccountNet = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { journal.CompanyId, journal.Id }
                where line.CompanyId == env.CompanyId &&
                      line.AccountId == env.VarianceAccountId &&
                      journal.Status == postedStatus
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(ct) ?? 0m;

            // Dr Inventory Asset 10 / Cr Inventory Variance 10 => variance account net = -10.000
            Assert.Equal(-10.000m, varianceAccountNet);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReverseReceiptAfterPartialIssueNegativeVarianceFallsBackToCogsAndLeavesZeroGlDrift()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvRevNegVar_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var ct = CancellationToken.None;

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, includeVarianceAccount: false, ct);
            var store = new EfInventoryStore(connectionString);
            var service = new InventoryService(store);
            var actor = CreateActor(env.UserId, env.CompanyId);

            // R1: 10 @ 12.000 = 120.000
            await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 10),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 12.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Receipt R1"),
                ct);

            // R2: 10 @ 10.000 = 100.000 (total 20 @ 11.000 = 220.000)
            var r2 = await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 11),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 10.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: env.GrniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Receipt R2"),
                ct);

            // Issue: 10 @ avg 11.000 = 110.000 (remaining 10 @ 11.000 = 110.000)
            await service.PostIssueAsync(
                actor,
                new PostStockIssueCommand(
                    Guid.NewGuid(),
                    env.SourceWarehouseId,
                    env.ItemId,
                    new DateOnly(2026, 3, 12),
                    Quantity: 10m,
                    UomCode: "EA",
                    CustomerDocumentLineId: null,
                    BatchOrSerialNumber: null,
                    Description: "Partial issue at WAC 11"),
                ct);

            // Reverse R2 (10 @ 10.000 = 100.000): subledger removes 110, GL reversal removes 100, variance = -10.
            // Falls back to COGS: Dr COGS 10 / Cr Inventory Asset 10.
            await service.ReverseMovementAsync(
                actor,
                new ReverseStockMovementCommand(
                    r2.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 3, 13),
                    "Reverse R2 with COGS fallback",
                    r2.RowVersion),
                ct);

            var report = await service.GetValuationReportAsync(actor, new DateOnly(2026, 3, 31), ct);
            Assert.Equal(0.000m, report.TotalSubledgerValuation);
            Assert.Equal(0.000m, report.GlInventoryControlBalance);
            Assert.Equal(0.000m, report.ReconciliationDifference);
            Assert.True(report.IsReconciled);

            await using var context = CreateContext(connectionString);
            var postedStatus = (byte)JournalStatus.Posted;
            var cogsNet = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { journal.CompanyId, journal.Id }
                where line.CompanyId == env.CompanyId &&
                      line.AccountId == env.CogsAccountId &&
                      journal.Status == postedStatus
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(ct) ?? 0m;

            // 110.000 (issue) + 10.000 (reversal variance) = 120.000 (exact cost of R1)
            Assert.Equal(120.000m, cogsNet);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnv(
        long CompanyId,
        long UserId,
        long SourceWarehouseId,
        long DestinationWarehouseId,
        long ItemId,
        long InventoryAssetAccountId,
        long CogsAccountId,
        long? VarianceAccountId,
        long GrniAccountId);

    private static async Task<SeededEnv> SeedEnvironmentAsync(
        string connectionString,
        bool includeVarianceAccount,
        CancellationToken ct)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        var company = new Company
        {
            Code = "INV-REV",
            NameEn = "Inventory Reversal Integrity Co",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(ct);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "inv-rev-user",
            DisplayName = "Inventory Reversal User",
            PasswordHash = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        context.CurrencyMasters.Add(new CurrencyMaster
        {
            CompanyId = company.Id,
            Code = "JOD",
            Scale = 3,
            IsActive = true
        });
        await context.SaveChangesAsync(ct);

        var fy = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0,
            IsCurrent = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.FiscalYears.Add(fy);
        await context.SaveChangesAsync(ct);

        context.AccountingPeriods.Add(new AccountingPeriod
        {
            CompanyId = company.Id,
            FiscalYearId = fy.Id,
            PeriodNo = 3,
            Name = "March 2026",
            StartDate = new DateOnly(2026, 3, 1),
            EndDate = new DateOnly(2026, 3, 31),
            Status = 0
        });

        var assetGl = new Account
        {
            CompanyId = company.Id,
            Code = "1301",
            NameEn = "Inventory Asset",
            AccountClass = (byte)AccountClass.Asset,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var cogsGl = new Account
        {
            CompanyId = company.Id,
            Code = "5101",
            NameEn = "COGS",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var varianceGl = new Account
        {
            CompanyId = company.Id,
            Code = "5102",
            NameEn = "Inventory Variance",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var grniGl = new Account
        {
            CompanyId = company.Id,
            Code = "2105",
            NameEn = "GRNI Clearing",
            AccountClass = (byte)AccountClass.Liability,
            NormalBalance = "C",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Accounts.AddRange(assetGl, cogsGl, varianceGl, grniGl);
        await context.SaveChangesAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var srcWh = new WarehouseRecord
        {
            CompanyId = company.Id,
            Code = "WH-SRC",
            Name = "Source Warehouse",
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var dstWh = new WarehouseRecord
        {
            CompanyId = company.Id,
            Code = "WH-DST",
            Name = "Destination Warehouse",
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var item = new InventoryItemRecord
        {
            CompanyId = company.Id,
            Sku = "SKU-REV-01",
            Name = "Reversal Test Widget",
            BaseUomCode = "EA",
            IsStockable = true,
            TrackingMode = (int)InventoryItemTrackingMode.None,
            InventoryAssetAccountId = assetGl.Id,
            CogsAccountId = cogsGl.Id,
            AdjustmentVarianceAccountId = includeVarianceAccount ? varianceGl.Id : null,
            GrniAccountId = grniGl.Id,
            ReorderPoint = 5m,
            ReorderQuantity = 10m,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        context.Warehouses.AddRange(srcWh, dstWh);
        context.InventoryItems.Add(item);
        await context.SaveChangesAsync(ct);

        return new SeededEnv(
            company.Id,
            user.Id,
            srcWh.Id,
            dstWh.Id,
            item.Id,
            assetGl.Id,
            cogsGl.Id,
            includeVarianceAccount ? varianceGl.Id : null,
            grniGl.Id);
    }

    private static InventoryActor CreateActor(long userId, long companyId) =>
        new(
            userId,
            companyId,
            new HashSet<string>(StringComparer.Ordinal)
            {
                PermissionKeys.InventoryTransact,
                PermissionKeys.InventoryView,
                PermissionKeys.InventoryAdjust
            },
            "LOCALDB-TEST");

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for inventory reversal integrity tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
