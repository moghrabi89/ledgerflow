using System.Globalization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FixedAssetsPersistenceTests
{
    private const string PreviousMigrationId = "20261227062959_AddInventoryAndWarehousingPersistence";
    private const string FixedAssetsMigrationId = "20261227073532_AddFixedAssetsPersistence";

    private static readonly string[] ExpectedFixedAssetTables =
    [
        "FixedAssetCategory",
        "FixedAsset",
        "FixedAssetDepreciationRun",
        "FixedAssetDepreciationLine",
        "FixedAssetTransfer",
        "FixedAssetDisposal",
        "FixedAssetImpairment"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_FixedAssetDepreciationRun_ImmutablePosted",
        "TR_FixedAssetDepreciationLine_ImmutablePosted",
        "TR_FixedAssetDisposal_ImmutablePosted"
    ];

    [Fact]
    public void FixedAssetsMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFaMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(FixedAssetsMigrationId, applied);
            }

            foreach (var tableName in ExpectedFixedAssetTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(FixedAssetsMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedFixedAssetTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(0, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(FixedAssetsMigrationId, appliedAfterReapply);
            }

            foreach (var tableName in ExpectedFixedAssetTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void FixedAssetsConstraintsFilteredIndexAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFa_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long periodId;
            long categoryId;
            long assetId;
            long firstRunId;
            long depreciationLineId;
            long disposalId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "FA-CO",
                    NameEn = "Fixed Assets Persistence Test Co",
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

                var assetCost = NewAccount(companyId, "1210-FA", "Equipment Cost", 1, "D");
                var accumDep = NewAccount(companyId, "1219-AD", "Accumulated Depreciation", 1, "C");
                var depExp = NewAccount(companyId, "5210-DE", "Depreciation Expense", 5, "D");
                var dispGain = NewAccount(companyId, "4210-DG", "Asset Disposal Gain", 4, "C");
                var dispLoss = NewAccount(companyId, "5220-DL", "Asset Disposal Loss", 5, "D");
                var impLoss = NewAccount(companyId, "5230-IL", "Asset Impairment Loss", 5, "D");
                context.Accounts.AddRange(assetCost, accumDep, depExp, dispGain, dispLoss, impLoss);
                context.SaveChanges();

                periodId = period.Id;

                // Verify expanded DocumentSequence and JournalEntry type check constraints (15..18).
                context.DocumentSequences.AddRange(
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.FixedAssetCapitalization,
                        Prefix = "FAC-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.FixedAssetDepreciation,
                        Prefix = "FAD-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.FixedAssetDisposal,
                        Prefix = "FDS-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.FixedAssetAdjustment,
                        Prefix = "FAA-2026-",
                        NextValue = 1,
                        Padding = 6
                    });

                context.JournalEntries.Add(new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    JournalType = (byte)JournalType.FixedAssetCapitalization,
                    Status = (byte)JournalStatus.Draft,
                    DocumentDate = new DateOnly(2026, 12, 27),
                    PostingDate = new DateOnly(2026, 12, 27),
                    Description = "Fixed asset capitalization type constraint check",
                    TotalDebit = 1200.0000m,
                    TotalCredit = 1200.0000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                });

                var now = DateTimeOffset.UtcNow;
                var category = new FixedAssetCategoryRecord
                {
                    CompanyId = companyId,
                    Code = "CAT-EQP",
                    Name = "Machinery & Equipment",
                    DefaultUsefulLifeMonths = 60,
                    DefaultDepreciationMethod = (byte)DepreciationMethod.StraightLine,
                    AssetCostAccountId = assetCost.Id,
                    AccumulatedDepreciationAccountId = accumDep.Id,
                    DepreciationExpenseAccountId = depExp.Id,
                    DisposalGainAccountId = dispGain.Id,
                    DisposalLossAccountId = dispLoss.Id,
                    ImpairmentLossAccountId = impLoss.Id,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.FixedAssetCategories.Add(category);
                context.SaveChanges();
                categoryId = category.Id;

                var asset = new FixedAssetRecord
                {
                    CompanyId = companyId,
                    AssetCode = "FA-0001",
                    Name = "CNC Lathe",
                    CategoryId = categoryId,
                    AcquisitionDate = new DateOnly(2026, 1, 1),
                    InServiceDate = new DateOnly(2026, 1, 15),
                    CurrencyCode = "JOD",
                    ExchangeRate = 1.000000000000m,
                    AcquisitionCostTransaction = 12000.0000m,
                    AcquisitionCostBase = 12000.0000m,
                    SalvageValueBase = 2000.0000m,
                    AccumulatedDepreciationBase = 0m,
                    NetBookValueBase = 12000.0000m,
                    UsefulLifeMonths = 60,
                    DepreciationMethod = (byte)DepreciationMethod.StraightLine,
                    Status = (byte)FixedAssetStatus.Active,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.FixedAssets.Add(asset);
                context.SaveChanges();
                assetId = asset.Id;
            }

            // 1. CK_FixedAsset_Dates rejects InServiceDate < AcquisitionDate.
            AssertDatabaseUpdateRejected(
                connectionString,
                NewAsset(
                    companyId,
                    categoryId,
                    "FA-BAD-DATE",
                    acquisitionDate: new DateOnly(2026, 6, 15),
                    inServiceDate: new DateOnly(2026, 6, 1),
                    costBase: 1000m,
                    salvageBase: 100m,
                    nbvBase: 1000m,
                    status: FixedAssetStatus.Active));

            // 2. CK_FixedAsset_SalvageBounds rejects SalvageValueBase < 0 or > AcquisitionCostBase.
            AssertDatabaseUpdateRejected(
                connectionString,
                NewAsset(
                    companyId,
                    categoryId,
                    "FA-BAD-SALV-NEG",
                    acquisitionDate: new DateOnly(2026, 1, 1),
                    inServiceDate: new DateOnly(2026, 1, 1),
                    costBase: 1000m,
                    salvageBase: -1m,
                    nbvBase: 1000m,
                    status: FixedAssetStatus.Active));

            AssertDatabaseUpdateRejected(
                connectionString,
                NewAsset(
                    companyId,
                    categoryId,
                    "FA-BAD-SALV-HIGH",
                    acquisitionDate: new DateOnly(2026, 1, 1),
                    inServiceDate: new DateOnly(2026, 1, 1),
                    costBase: 1000m,
                    salvageBase: 1001m,
                    nbvBase: 1000m,
                    status: FixedAssetStatus.Active));

            // 3. CK_FixedAsset_NbvFloor rejects Active asset with NBV < SalvageValueBase,
            //    but allows Disposed (3) or Reversed (4) assets with NBV = 0 < SalvageValueBase.
            AssertDatabaseUpdateRejected(
                connectionString,
                NewAsset(
                    companyId,
                    categoryId,
                    "FA-BAD-NBV",
                    acquisitionDate: new DateOnly(2026, 1, 1),
                    inServiceDate: new DateOnly(2026, 1, 1),
                    costBase: 1000m,
                    salvageBase: 200m,
                    nbvBase: 199.9990m,
                    status: FixedAssetStatus.Active));

            using (var context = CreateContext(connectionString))
            {
                context.FixedAssets.Add(NewAsset(
                    companyId,
                    categoryId,
                    "FA-DISPOSED-ZERO-NBV",
                    acquisitionDate: new DateOnly(2026, 1, 1),
                    inServiceDate: new DateOnly(2026, 1, 1),
                    costBase: 1000m,
                    salvageBase: 200m,
                    nbvBase: 0m,
                    status: FixedAssetStatus.Disposed));
                context.SaveChanges();
            }

            // 4. Filtered unique index on (CompanyId, AccountingPeriodId) WHERE [Status] = 1
            //    and TR_FixedAssetDepreciationRun_ImmutablePosted (51017) + TR_FixedAssetDepreciationLine_ImmutablePosted (51018).
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var run1 = new FixedAssetDepreciationRunRecord
                {
                    CompanyId = companyId,
                    RunNumber = "DEP-2026-000001",
                    AccountingPeriodId = periodId,
                    RunDate = new DateOnly(2026, 12, 31),
                    Status = (byte)DepreciationRunStatus.Draft,
                    AssetCount = 1,
                    TotalDepreciationBase = 166.6670m,
                    Notes = "December depreciation run",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    PostedAtUtc = null
                };
                context.FixedAssetDepreciationRuns.Add(run1);
                context.SaveChanges();
                firstRunId = run1.Id;

                var line = new FixedAssetDepreciationLineRecord
                {
                    CompanyId = companyId,
                    DepreciationRunId = firstRunId,
                    FixedAssetId = assetId,
                    DepreciationAmountBase = 166.6670m,
                    AccumulatedDepreciationBeforeBase = 0m,
                    AccumulatedDepreciationAfterBase = 166.6670m,
                    NetBookValueBeforeBase = 12000.0000m,
                    NetBookValueAfterBase = 11833.3330m,
                    WasProRata = false,
                    WasCappedAtSalvage = false,
                    BecameFullyDepreciated = false,
                    CreatedAtUtc = now
                };
                context.FixedAssetDepreciationLines.Add(line);
                context.SaveChanges();
                depreciationLineId = line.Id;

                run1.Status = (byte)DepreciationRunStatus.Posted;
                run1.PostedAtUtc = now;
                context.SaveChanges();
            }

            // Duplicate Status = 1 run in the same period is rejected by the filtered unique index.
            AssertDatabaseUpdateRejected(
                connectionString,
                new FixedAssetDepreciationRunRecord
                {
                    CompanyId = companyId,
                    RunNumber = "DEP-2026-000002",
                    AccountingPeriodId = periodId,
                    RunDate = new DateOnly(2026, 12, 31),
                    Status = (byte)DepreciationRunStatus.Posted,
                    AssetCount = 1,
                    TotalDepreciationBase = 166.6670m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    PostedAtUtc = DateTimeOffset.UtcNow
                });

            // Trigger 51017 blocks arbitrary UPDATE on Posted depreciation run.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FixedAssetDepreciationRun] SET [TotalDepreciationBase] = 999.0000 WHERE [Id] = @Id;",
                firstRunId,
                51017);

            // Trigger 51018 blocks UPDATE and DELETE on posted depreciation lines.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FixedAssetDepreciationLine] SET [DepreciationAmountBase] = 1.0000 WHERE [Id] = @Id;",
                depreciationLineId,
                51018);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FixedAssetDepreciationLine] WHERE [Id] = @Id;",
                depreciationLineId,
                51018);

            // Governed Status = 1 -> 2 reversal on depreciation run succeeds.
            using (var context = CreateContext(connectionString))
            {
                var run = context.FixedAssetDepreciationRuns.Single(x => x.Id == firstRunId);
                run.Status = (byte)DepreciationRunStatus.Reversed;
                run.ReversalReason = "Recalculate period depreciation";
                run.ReversedByUserId = 1;
                run.ReversedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // After Status = 2 reversal, further UPDATE fails with 51017.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FixedAssetDepreciationRun] SET [Status] = 1 WHERE [Id] = @Id;",
                firstRunId,
                51017);

            // Filtered unique index allows a new Status = 1 run for the same period after Status = 2 reversal!
            long secondRunId;
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var run2 = new FixedAssetDepreciationRunRecord
                {
                    CompanyId = companyId,
                    RunNumber = "DEP-2026-000003",
                    AccountingPeriodId = periodId,
                    RunDate = new DateOnly(2026, 12, 31),
                    Status = (byte)DepreciationRunStatus.Posted,
                    AssetCount = 0,
                    TotalDepreciationBase = 0m,
                    Notes = "Re-run after reversal",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    PostedAtUtc = now
                };
                context.FixedAssetDepreciationRuns.Add(run2);
                context.SaveChanges();
                secondRunId = run2.Id;
            }

            // Trigger 51017 blocks DELETE on Posted depreciation run (without child lines).
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FixedAssetDepreciationRun] WHERE [Id] = @Id;",
                secondRunId,
                51017);

            // 5. Trigger 51019 (TR_FixedAssetDisposal_ImmutablePosted).
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var disposal = new FixedAssetDisposalRecord
                {
                    CompanyId = companyId,
                    DisposalNumber = "DSP-2026-000001",
                    FixedAssetId = assetId,
                    DisposalKind = (byte)AssetDisposalKind.Sale,
                    DisposalDate = new DateOnly(2026, 12, 31),
                    AcquisitionCostBase = 12000.0000m,
                    AccumulatedDepreciationBase = 166.6670m,
                    NetBookValueBase = 11833.3330m,
                    ProceedsBase = 12000.0000m,
                    GainOrLossBase = 166.6670m,
                    Status = (byte)FixedAssetDisposalStatus.Posted,
                    Notes = "Asset sale disposal",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    PostedAtUtc = now
                };
                context.FixedAssetDisposals.Add(disposal);
                context.SaveChanges();
                disposalId = disposal.Id;
            }

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FixedAssetDisposal] SET [ProceedsBase] = 1.0000 WHERE [Id] = @Id;",
                disposalId,
                51019);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FixedAssetDisposal] WHERE [Id] = @Id;",
                disposalId,
                51019);

            // Governed Status = 1 -> 2 reversal on disposal succeeds.
            using (var context = CreateContext(connectionString))
            {
                var disposal = context.FixedAssetDisposals.Single(x => x.Id == disposalId);
                disposal.Status = (byte)FixedAssetDisposalStatus.Reversed;
                disposal.ReversalReason = "Sale cancelled";
                disposal.ReversedByUserId = 1;
                disposal.ReversedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // Further UPDATE or DELETE on Reversed disposal fails with 51019.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FixedAssetDisposal] SET [Status] = 1 WHERE [Id] = @Id;",
                disposalId,
                51019);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FixedAssetDisposal] WHERE [Id] = @Id;",
                disposalId,
                51019);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static FixedAssetRecord NewAsset(
        long companyId,
        long categoryId,
        string assetCode,
        DateOnly acquisitionDate,
        DateOnly inServiceDate,
        decimal costBase,
        decimal salvageBase,
        decimal nbvBase,
        FixedAssetStatus status)
    {
        var now = DateTimeOffset.UtcNow;
        return new FixedAssetRecord
        {
            CompanyId = companyId,
            AssetCode = assetCode,
            Name = $"Asset {assetCode}",
            CategoryId = categoryId,
            AcquisitionDate = acquisitionDate,
            InServiceDate = inServiceDate,
            CurrencyCode = "JOD",
            ExchangeRate = 1.000000000000m,
            AcquisitionCostTransaction = costBase,
            AcquisitionCostBase = costBase,
            SalvageValueBase = salvageBase,
            AccumulatedDepreciationBase = costBase - nbvBase,
            NetBookValueBase = nbvBase,
            UsefulLifeMonths = 36,
            DepreciationMethod = (byte)DepreciationMethod.StraightLine,
            Status = (byte)status,
            CreatedByUserId = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for fixed assets persistence tests.")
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
