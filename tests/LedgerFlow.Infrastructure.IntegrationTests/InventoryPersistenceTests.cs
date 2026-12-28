using System.Globalization;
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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class InventoryPersistenceTests
{
    private const string PreviousMigrationId = "20261226124156_AddCashAndTreasuryPersistence";
    private const string InventoryMigrationId = "20261227062959_AddInventoryAndWarehousingPersistence";

    private static readonly string[] ExpectedInventoryTables =
    [
        "InventoryItem",
        "InventoryUomConversion",
        "Warehouse",
        "InventoryValuationPolicy",
        "StockBalance",
        "StockCostLayer",
        "StockLedgerEntry",
        "PhysicalInventoryCount"
    ];

    [Fact]
    public void InventoryMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(InventoryMigrationId, applied);
            }

            foreach (var tableName in ExpectedInventoryTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_StockLedgerEntry_ImmutablePosted"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_PhysicalInventoryCount_ImmutablePosted"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(InventoryMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedInventoryTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(0, TriggerExists(connectionString, "TR_StockLedgerEntry_ImmutablePosted"));
            Assert.Equal(0, TriggerExists(connectionString, "TR_PhysicalInventoryCount_ImmutablePosted"));

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(InventoryMigrationId, appliedAfterReapply);
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_StockLedgerEntry_ImmutablePosted"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_PhysicalInventoryCount_ImmutablePosted"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void InventoryConstraintsAndPostedImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInv_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long periodId;
            long inventoryAssetAccountId;
            long cogsAccountId;
            long varianceAccountId;
            long grniAccountId;
            long itemId;
            long warehouseId;
            long postedLedgerEntryId;
            long postedCountId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "INV-CO",
                    NameEn = "Inventory Persistence Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                fiscalYearId = fiscalYear.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 12,
                    Name = "2026-12",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);

                var invAsset = NewAccount(companyId, "1140-INV", "Inventory Asset", 1, "D");
                var cogs = NewAccount(companyId, "5110-COGS", "Cost of Goods Sold", 5, "D");
                var variance = NewAccount(companyId, "5190-VAR", "Inventory Variance", 5, "D");
                var grni = NewAccount(companyId, "2150-GRNI", "Goods Received Not Invoiced", 2, "C");
                context.Accounts.AddRange(invAsset, cogs, variance, grni);
                context.SaveChanges();

                periodId = period.Id;
                inventoryAssetAccountId = invAsset.Id;
                cogsAccountId = cogs.Id;
                varianceAccountId = variance.Id;
                grniAccountId = grni.Id;

                // Verify expanded DocumentSequence and JournalEntry type check constraints (11..14).
                context.DocumentSequences.AddRange(
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.InventoryReceipt,
                        Prefix = "GRN-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.InventoryIssue,
                        Prefix = "ISS-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.InventoryTransfer,
                        Prefix = "WHT-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.InventoryAdjustment,
                        Prefix = "ADJ-2026-",
                        NextValue = 1,
                        Padding = 6
                    });

                context.JournalEntries.Add(new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    JournalType = (byte)JournalType.InventoryReceipt,
                    Status = (byte)JournalStatus.Draft,
                    DocumentDate = new DateOnly(2026, 12, 27),
                    PostingDate = new DateOnly(2026, 12, 27),
                    Description = "Inventory receipt type constraint check",
                    TotalDebit = 100.0000m,
                    TotalCredit = 100.0000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                });

                var now = DateTimeOffset.UtcNow;
                var item = new InventoryItemRecord
                {
                    CompanyId = companyId,
                    Sku = "SKU-001",
                    Name = "Industrial Bearing",
                    BaseUomCode = "EA",
                    IsStockable = true,
                    TrackingMode = (int)InventoryItemTrackingMode.None,
                    InventoryAssetAccountId = inventoryAssetAccountId,
                    CogsAccountId = cogsAccountId,
                    AdjustmentVarianceAccountId = varianceAccountId,
                    GrniAccountId = grniAccountId,
                    ReorderPoint = 10.0000m,
                    ReorderQuantity = 50.0000m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                var warehouse = new WarehouseRecord
                {
                    CompanyId = companyId,
                    Code = "WH-MAIN",
                    Name = "Main Warehouse",
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.InventoryItems.Add(item);
                context.Warehouses.Add(warehouse);
                context.SaveChanges();

                itemId = item.Id;
                warehouseId = warehouse.Id;

                context.InventoryValuationPolicies.Add(new InventoryValuationPolicyRecord
                {
                    CompanyId = companyId,
                    EffectiveFromDate = new DateOnly(2026, 1, 1),
                    ValuationMethod = (int)InventoryValuationMethod.WeightedAverage,
                    AllowNegativeStock = false,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

                context.StockBalances.Add(new StockBalanceRecord
                {
                    CompanyId = companyId,
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    QuantityOnHand = 0m,
                    TotalCostValue = 0m,
                    AverageUnitCost = 0m,
                    UpdatedAtUtc = now
                });
                context.SaveChanges();
            }

            // 1. CK_InventoryUomConversion_PositiveFactor rejects ConversionFactor <= 0.
            AssertDatabaseUpdateRejected(
                connectionString,
                new InventoryUomConversionRecord
                {
                    CompanyId = companyId,
                    ItemId = itemId,
                    UomCode = "BOX",
                    ConversionFactor = 0m,
                    IsActive = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                new InventoryUomConversionRecord
                {
                    CompanyId = companyId,
                    ItemId = itemId,
                    UomCode = "CASE",
                    ConversionFactor = -5m,
                    IsActive = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 2. CK_StockBalance_ZeroQtyZeroValue rejects QuantityOnHand = 0 with TotalCostValue <> 0.
            AssertSqlConstraintRejected(
                connectionString,
                "UPDATE [acct].[StockBalance] SET [QuantityOnHand] = 0, [TotalCostValue] = 0.0010 WHERE [CompanyId] = @CompanyId AND [WarehouseId] = @WarehouseId AND [ItemId] = @ItemId;",
                companyId,
                warehouseId,
                itemId);

            // 3. CK_StockCostLayer_RemainingNonNegative rejects negative RemainingQuantity or RemainingValueBase.
            AssertDatabaseUpdateRejected(
                connectionString,
                new StockCostLayerRecord
                {
                    CompanyId = companyId,
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    ReceivedAtUtc = DateTimeOffset.UtcNow,
                    OriginalQuantity = 10.0000m,
                    RemainingQuantity = -1.0000m,
                    UnitCostBase = 5.000000m,
                    RemainingValueBase = 0m
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                new StockCostLayerRecord
                {
                    CompanyId = companyId,
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    ReceivedAtUtc = DateTimeOffset.UtcNow,
                    OriginalQuantity = 10.0000m,
                    RemainingQuantity = 1.0000m,
                    UnitCostBase = 5.000000m,
                    RemainingValueBase = -0.0100m
                });

            // 4. Create Draft StockLedgerEntry, transition to Posted (2), and verify TR_StockLedgerEntry_ImmutablePosted (51015).
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var entry = new StockLedgerEntryRecord
                {
                    CompanyId = companyId,
                    DocumentNumber = "GRN-2026-000001",
                    MovementType = (int)StockMovementType.Receipt,
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    MovementDate = new DateOnly(2026, 12, 27),
                    QuantityBaseUom = 10.0000m,
                    EnteredQuantity = 10.0000m,
                    EnteredUomCode = "EA",
                    UnitCostBase = 12.500000m,
                    TotalCostBase = 125.0000m,
                    CurrencyCode = "JOD",
                    ExchangeRate = 1.000000000000m,
                    LandedCostBase = 0m,
                    Status = (int)InventoryDocumentStatus.Draft,
                    Description = "Initial stock receipt",
                    CreatedAtUtc = now,
                    CreatedByUserId = 1
                };
                context.StockLedgerEntries.Add(entry);
                context.SaveChanges();
                postedLedgerEntryId = entry.Id;

                entry.Status = (int)InventoryDocumentStatus.Posted;
                context.SaveChanges();
            }

            // Arbitrary UPDATE on Posted StockLedgerEntry fails with 51015.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[StockLedgerEntry] SET [Description] = N'Tampered' WHERE [Id] = @Id;",
                postedLedgerEntryId,
                51015);

            // DELETE on Posted StockLedgerEntry fails with 51015.
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[StockLedgerEntry] WHERE [Id] = @Id;",
                postedLedgerEntryId,
                51015);

            // Governed Posted (2) -> Reversed (3) transition with business columns unchanged succeeds.
            using (var context = CreateContext(connectionString))
            {
                var entry = context.StockLedgerEntries.Single(x => x.Id == postedLedgerEntryId);
                entry.Status = (int)InventoryDocumentStatus.Reversed;
                context.SaveChanges();
            }

            // Further UPDATE or DELETE on Reversed (3) StockLedgerEntry fails with 51015.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[StockLedgerEntry] SET [Status] = 2 WHERE [Id] = @Id;",
                postedLedgerEntryId,
                51015);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[StockLedgerEntry] WHERE [Id] = @Id;",
                postedLedgerEntryId,
                51015);

            // 5. Create Open PhysicalInventoryCount, transition to Posted (2), and verify TR_PhysicalInventoryCount_ImmutablePosted (51016).
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var count = new PhysicalInventoryCountRecord
                {
                    CompanyId = companyId,
                    CountNumber = "CNT-2026-000001",
                    WarehouseId = warehouseId,
                    ItemId = itemId,
                    CountDate = new DateOnly(2026, 12, 27),
                    SystemQuantity = 10.0000m,
                    CountedQuantity = 9.0000m,
                    VarianceQuantity = -1.0000m,
                    VarianceValueBase = -12.5000m,
                    Status = (int)PhysicalCountStatus.Open,
                    Notes = "Year-end cycle count",
                    CreatedAtUtc = now
                };
                context.PhysicalInventoryCounts.Add(count);
                context.SaveChanges();
                postedCountId = count.Id;

                count.Status = (int)PhysicalCountStatus.Posted;
                count.PostedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PhysicalInventoryCount] SET [Notes] = N'Tampered' WHERE [Id] = @Id;",
                postedCountId,
                51016);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[PhysicalInventoryCount] WHERE [Id] = @Id;",
                postedCountId,
                51016);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        byte accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static int TableExistsInAcctSchema(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'acct' AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int TriggerExists(string connectionString, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.triggers WHERE name = @TriggerName;",
            connection);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    [Fact]
    public async Task BackdatedInventoryIssueBeforeReceiptDateIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowInvChrono_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long grniAccountId;
            long warehouseId;
            long itemId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "INVCHR",
                    NameEn = "Inventory Chronological Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "inv-chrono-user",
                    DisplayName = "Inventory Chrono User",
                    PasswordHash = "hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                context.CurrencyMasters.Add(new CurrencyMaster
                {
                    CompanyId = companyId,
                    Code = "JOD",
                    Scale = 3,
                    IsActive = true
                });
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var fy = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fy);
                await context.SaveChangesAsync(cancellationToken);

                context.AccountingPeriods.Add(new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fy.Id,
                    PeriodNo = 3,
                    Name = "March 2026",
                    StartDate = new DateOnly(2026, 3, 1),
                    EndDate = new DateOnly(2026, 3, 31),
                    Status = 0
                });

                var assetGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1301",
                    NameEn = "Inventory Asset",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var cogsGl = new Account
                {
                    CompanyId = companyId,
                    Code = "5101",
                    NameEn = "COGS",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var varianceGl = new Account
                {
                    CompanyId = companyId,
                    Code = "5102",
                    NameEn = "Inventory Variance",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var grniGl = new Account
                {
                    CompanyId = companyId,
                    Code = "2105",
                    NameEn = "GRNI Clearing",
                    AccountClass = (byte)AccountClass.Liability,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(assetGl, cogsGl, varianceGl, grniGl);
                await context.SaveChangesAsync(cancellationToken);
                grniAccountId = grniGl.Id;

                var now = DateTimeOffset.UtcNow;
                var warehouse = new WarehouseRecord
                {
                    CompanyId = companyId,
                    Code = "WH-CHR",
                    Name = "Chronological Warehouse",
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                var item = new InventoryItemRecord
                {
                    CompanyId = companyId,
                    Sku = "SKU-CHR-01",
                    Name = "Chronological Widget",
                    BaseUomCode = "EA",
                    IsStockable = true,
                    TrackingMode = (int)InventoryItemTrackingMode.None,
                    InventoryAssetAccountId = assetGl.Id,
                    CogsAccountId = cogsGl.Id,
                    AdjustmentVarianceAccountId = varianceGl.Id,
                    GrniAccountId = grniGl.Id,
                    ReorderPoint = 5m,
                    ReorderQuantity = 10m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.Warehouses.Add(warehouse);
                context.InventoryItems.Add(item);
                await context.SaveChangesAsync(cancellationToken);
                warehouseId = warehouse.Id;
                itemId = item.Id;
            }

            var store = new EfInventoryStore(connectionString);
            var service = new InventoryService(store);
            var actor = new InventoryActor(
                userId,
                companyId,
                new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.InventoryTransact },
                "LOCALDB-TEST");

            await service.PostReceiptAsync(
                actor,
                new PostStockReceiptCommand(
                    Guid.NewGuid(),
                    warehouseId,
                    itemId,
                    new DateOnly(2026, 3, 10),
                    Quantity: 10m,
                    UomCode: "EA",
                    UnitCost: 5.000m,
                    CurrencyCode: "JOD",
                    ExchangeRate: 1m,
                    LandedCostBase: 0m,
                    OffsetAccountId: grniAccountId,
                    BatchOrSerialNumber: null,
                    ExpiryDate: null,
                    GoodsReceiptLineId: null,
                    SupplierDocumentLineId: null,
                    Description: "Receipt on March 10"),
                cancellationToken);

            var backdatedEx = await Assert.ThrowsAsync<InventoryDomainException>(() =>
                service.PostIssueAsync(
                    actor,
                    new PostStockIssueCommand(
                        Guid.NewGuid(),
                        warehouseId,
                        itemId,
                        new DateOnly(2026, 3, 5),
                        Quantity: 2m,
                        UomCode: "EA",
                        CustomerDocumentLineId: null,
                        BatchOrSerialNumber: null,
                        Description: "Backdated issue on March 5"),
                    cancellationToken));
            Assert.Equal(EfInventoryStore.BackdatedMovementNotAllowedErrorCode, backdatedEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static void AssertSqlConstraintRejected(
        string connectionString,
        string sql,
        long companyId,
        long warehouseId,
        long itemId)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        command.Parameters.AddWithValue("@WarehouseId", warehouseId);
        command.Parameters.AddWithValue("@ItemId", itemId);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(547, exception.Number);
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for inventory persistence tests.")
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
