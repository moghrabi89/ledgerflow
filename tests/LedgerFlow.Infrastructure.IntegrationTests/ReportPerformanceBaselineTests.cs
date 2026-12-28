using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Vouchers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

[CollectionDefinition("PerformanceSerial", DisableParallelization = true)]
public sealed class PerformanceSerialTestGroup;

[Collection("PerformanceSerial")]
public sealed class ReportPerformanceBaselineTests
{
    private const int JournalCount = 5_000;
    private const int JournalLineCount = JournalCount * 2;
    private const int PartyCountPerRole = 50;
    private const int LookupEntityCount = 2_000;
    private const int MeasurementIterations = 3;
    private const int ConcurrentClientCount = 8;
    private const int ConcurrentJournalPostCount = 2;
    private const int ConcurrentReceiptPostCount = 2;
    private const int ConcurrentPaymentPostCount = 2;
    private const decimal MovementAmount = 10.000m;

    private static readonly DateOnly WorkloadFromDate = new(2026, 1, 1);
    private static readonly DateOnly WorkloadToDate = new(2026, 12, 31);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    [Fact]
    public async Task RepresentativeReportWorkloadCapturesTimingsAndQueryPlans()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReportPerformance_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var fixture = await CreateRepresentativeWorkloadAsync(
                connectionString,
                cancellationToken);
            var store = new EfPostedJournalReadStore(connectionString);

            async Task<int> GeneralJournalAsync()
            {
                var lines = await store.ListLinesAsync(
                    fixture.CompanyId,
                    WorkloadFromDate,
                    WorkloadToDate,
                    null,
                    cancellationToken);
                Assert.Equal(JournalLineCount, lines.Count);
                return lines.Count;
            }

            async Task<int> GeneralLedgerAsync()
            {
                var account = await store.GetAccountAsync(
                    fixture.CompanyId,
                    fixture.BankAccountId,
                    cancellationToken);
                Assert.NotNull(account);

                var opening = await store.GetAccountMovementBeforeAsync(
                    fixture.CompanyId,
                    fixture.BankAccountId,
                    WorkloadFromDate,
                    cancellationToken);
                Assert.Equal(0m, opening.Debit);
                Assert.Equal(0m, opening.Credit);

                var lines = await store.ListLinesAsync(
                    fixture.CompanyId,
                    WorkloadFromDate,
                    WorkloadToDate,
                    fixture.BankAccountId,
                    cancellationToken);
                Assert.Equal(JournalCount, lines.Count);
                return lines.Count;
            }

            async Task<int> TrialBalanceAsync()
            {
                var rows = await store.ListTrialBalanceAccountsAsync(
                    fixture.CompanyId,
                    WorkloadFromDate,
                    WorkloadToDate,
                    cancellationToken);

                Assert.Equal(3, rows.Count);
                Assert.Equal(
                    JournalCount * MovementAmount,
                    rows.Sum(row => row.PeriodDebit));
                Assert.Equal(
                    JournalCount * MovementAmount,
                    rows.Sum(row => row.PeriodCredit));
                return rows.Count;
            }

            async Task<int> CustomerStatementAsync()
            {
                var party = await store.GetPartyAsync(
                    fixture.CompanyId,
                    fixture.CustomerPartyId,
                    cancellationToken);
                Assert.NotNull(party);
                Assert.Equal((byte)PartyType.Customer, party.PartyTypeCode);

                var opening = await store.GetPartyControlMovementBeforeAsync(
                    fixture.CompanyId,
                    fixture.CustomerPartyId,
                    ControlAccountType.AccountsReceivable,
                    WorkloadFromDate,
                    cancellationToken);
                Assert.Equal(0m, opening.Debit);
                Assert.Equal(0m, opening.Credit);

                var lines = await store.ListPartyControlLinesAsync(
                    fixture.CompanyId,
                    fixture.CustomerPartyId,
                    ControlAccountType.AccountsReceivable,
                    WorkloadFromDate,
                    WorkloadToDate,
                    cancellationToken);
                Assert.Equal(JournalCount / 2 / PartyCountPerRole, lines.Count);
                Assert.All(lines, line => Assert.Equal(0m, line.Debit));
                Assert.All(lines, line => Assert.Equal(MovementAmount, line.Credit));
                return lines.Count;
            }

            async Task<int> SupplierStatementAsync()
            {
                var party = await store.GetPartyAsync(
                    fixture.CompanyId,
                    fixture.SupplierPartyId,
                    cancellationToken);
                Assert.NotNull(party);
                Assert.Equal((byte)PartyType.Supplier, party.PartyTypeCode);

                var opening = await store.GetPartyControlMovementBeforeAsync(
                    fixture.CompanyId,
                    fixture.SupplierPartyId,
                    ControlAccountType.AccountsPayable,
                    WorkloadFromDate,
                    cancellationToken);
                Assert.Equal(0m, opening.Debit);
                Assert.Equal(0m, opening.Credit);

                var lines = await store.ListPartyControlLinesAsync(
                    fixture.CompanyId,
                    fixture.SupplierPartyId,
                    ControlAccountType.AccountsPayable,
                    WorkloadFromDate,
                    WorkloadToDate,
                    cancellationToken);
                Assert.Equal(JournalCount / 2 / PartyCountPerRole, lines.Count);
                Assert.All(lines, line => Assert.Equal(MovementAmount, line.Debit));
                Assert.All(lines, line => Assert.Equal(0m, line.Credit));
                return lines.Count;
            }

            async Task<int> AccountsReceivableReconciliationAsync()
            {
                var rows = await store.ListControlAccountReconciliationAsync(
                    fixture.CompanyId,
                    ControlAccountType.AccountsReceivable,
                    cancellationToken);
                var row = Assert.Single(rows);
                Assert.Equal(fixture.ReceivableAccountId, row.AccountId);
                Assert.Equal(row.GeneralLedgerDebit, row.SubledgerDebit);
                Assert.Equal(row.GeneralLedgerCredit, row.SubledgerCredit);
                Assert.Equal(0, row.InvalidPartyLineCount);
                return rows.Count;
            }

            async Task<int> AccountsPayableReconciliationAsync()
            {
                var rows = await store.ListControlAccountReconciliationAsync(
                    fixture.CompanyId,
                    ControlAccountType.AccountsPayable,
                    cancellationToken);
                var row = Assert.Single(rows);
                Assert.Equal(fixture.PayableAccountId, row.AccountId);
                Assert.Equal(row.GeneralLedgerDebit, row.SubledgerDebit);
                Assert.Equal(row.GeneralLedgerCredit, row.SubledgerCredit);
                Assert.Equal(0, row.InvalidPartyLineCount);
                return rows.Count;
            }

            var operations = new (string Name, Func<Task<int>> Execute)[]
            {
                ("GeneralJournal", GeneralJournalAsync),
                ("GeneralLedger", GeneralLedgerAsync),
                ("TrialBalance", TrialBalanceAsync),
                ("CustomerStatement", CustomerStatementAsync),
                ("SupplierStatement", SupplierStatementAsync),
                ("AccountsReceivableReconciliation", AccountsReceivableReconciliationAsync),
                ("AccountsPayableReconciliation", AccountsPayableReconciliationAsync)
            };

            foreach (var operation in operations)
            {
                await operation.Execute();
            }

            var measurements = new List<ReportTimingMeasurement>(operations.Length);
            foreach (var operation in operations)
            {
                measurements.Add(
                    await MeasureAsync(
                        operation.Name,
                        operation.Execute));
            }

            var plans = new List<CachedQueryPlan>();
            foreach (var operation in operations)
            {
                await operation.Execute();

                var observedPlans = await CaptureTaggedPlansAsync(
                    connectionString,
                    cancellationToken);
                foreach (var observedPlan in observedPlans)
                {
                    if (plans.Any(plan =>
                            string.Equals(
                                plan.QueryText,
                                observedPlan.QueryText,
                                StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    plans.Add(observedPlan);
                }
            }

            Assert.Contains(
                plans,
                plan => plan.QueryText.Contains(
                    "LedgerFlow.Reporting.ListLines",
                    StringComparison.Ordinal));
            Assert.Contains(
                plans,
                plan => plan.QueryText.Contains(
                    "LedgerFlow.Reporting.TrialBalance.Period",
                    StringComparison.Ordinal));
            Assert.Contains(
                plans,
                plan => plan.QueryText.Contains(
                    "LedgerFlow.Reporting.PartyControlLines",
                    StringComparison.Ordinal));
            Assert.Contains(
                plans,
                plan => plan.QueryText.Contains(
                    "LedgerFlow.Reporting.Reconciliation.GeneralLedger",
                    StringComparison.Ordinal));
            Assert.Contains(
                plans,
                plan => plan.QueryText.Contains(
                    "LedgerFlow.Reporting.Reconciliation.Subledger",
                    StringComparison.Ordinal));

            var artifactDirectory = PerformanceArtifactDirectory(databaseName);
            Directory.CreateDirectory(artifactDirectory);

            for (var index = 0; index < plans.Count; index++)
            {
                var ordinal = index + 1;
                await File.WriteAllTextAsync(
                    Path.Combine(artifactDirectory, $"query-{ordinal:D2}.sql"),
                    plans[index].QueryText,
                    cancellationToken);
                await File.WriteAllTextAsync(
                    Path.Combine(artifactDirectory, $"plan-{ordinal:D2}.sqlplan"),
                    plans[index].QueryPlanXml,
                    cancellationToken);
            }

            var evidence = new ReportPerformanceEvidence(
                DateTime.UtcNow,
                Environment.GetEnvironmentVariable("GITHUB_SHA"),
                JournalCount,
                JournalLineCount,
                PartyCountPerRole * 2,
                MeasurementIterations,
                WorkloadFromDate,
                WorkloadToDate,
                measurements,
                plans.Count);

            var json = JsonSerializer.Serialize(evidence, JsonOptions);
            await File.WriteAllTextAsync(
                Path.Combine(artifactDirectory, "report-performance-baseline.json"),
                json,
                cancellationToken);

            Console.WriteLine("REPORT_PERFORMANCE_BASELINE_BEGIN");
            Console.WriteLine(json);
            Console.WriteLine("REPORT_PERFORMANCE_BASELINE_END");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }


    [Fact]
    public async Task RepresentativeSystemCapacityCapturesLookupPostingConcurrencyAndLifetimeEvidence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSystemCapacity_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var fixture = await CreateRepresentativeWorkloadAsync(
                connectionString,
                cancellationToken);
            var offsetAccountId = await SeedLookupWorkloadAsync(
                connectionString,
                fixture,
                cancellationToken);

            var accountStore = new EfAccountStore(connectionString);
            var partyStore = new EfPartyStore(connectionString);
            var reportStore = new EfPostedJournalReadStore(connectionString);
            var journalStore = new EfJournalStore(connectionString);
            var voucherStore = new EfVoucherDraftStore(connectionString);

            AssertStoresDoNotCaptureDbContext(
                accountStore,
                partyStore,
                reportStore,
                journalStore,
                voucherStore);

            var accountCriteria = new AccountSearchCriteria(
                "LKP-01999",
                PostingOnly: false,
                ActiveOnly: false,
                Page: 1,
                PageSize: 20);
            var partyCriteria = new PartySearchCriteria(
                null,
                "P-LKP-01999",
                Page: 1,
                PageSize: 20);

            async Task<int> AccountLookupAsync()
            {
                var result = await accountStore.SearchAsync(
                    fixture.CompanyId,
                    accountCriteria,
                    cancellationToken);
                var item = Assert.Single(result.Items);
                Assert.Equal("LKP-01999", item.Code);
                Assert.Equal(1, result.TotalCount);
                return result.Items.Count;
            }

            async Task<int> PartyLookupAsync()
            {
                var result = await partyStore.SearchAsync(
                    fixture.CompanyId,
                    partyCriteria,
                    cancellationToken);
                var item = Assert.Single(result.Items);
                Assert.Equal("P-LKP-01999", item.PartyCode);
                Assert.Equal(1, result.TotalCount);
                return result.Items.Count;
            }

            await AccountLookupAsync();
            await PartyLookupAsync();

            var measurements = new List<ReportTimingMeasurement>
            {
                await MeasureAsync("AccountLookup", AccountLookupAsync),
                await MeasureAsync("PartyLookup", PartyLookupAsync),
                await MeasurePreparedAsync(
                    "JournalPost",
                    () => CreateCapacityJournalDraftAsync(
                        journalStore,
                        fixture,
                        offsetAccountId,
                        cancellationToken),
                    draft => PostCapacityJournalAsync(
                        journalStore,
                        fixture,
                        draft,
                        cancellationToken)),
                await MeasurePreparedAsync(
                    "ReceiptVoucherPost",
                    () => CreateCapacityVoucherDraftAsync(
                        voucherStore,
                        fixture,
                        VoucherType.Receipt,
                        cancellationToken),
                    draft => PostCapacityVoucherAsync(
                        voucherStore,
                        fixture,
                        draft,
                        VoucherType.Receipt,
                        cancellationToken)),
                await MeasurePreparedAsync(
                    "PaymentVoucherPost",
                    () => CreateCapacityVoucherDraftAsync(
                        voucherStore,
                        fixture,
                        VoucherType.Payment,
                        cancellationToken),
                    draft => PostCapacityVoucherAsync(
                        voucherStore,
                        fixture,
                        draft,
                        VoucherType.Payment,
                        cancellationToken))
            };

            var concurrency = await MeasureConcurrentActivityAsync(
                accountStore,
                partyStore,
                reportStore,
                journalStore,
                voucherStore,
                fixture,
                offsetAccountId,
                accountCriteria,
                partyCriteria,
                cancellationToken);

            var sqlMetrics = await CaptureTaggedSqlMetricsAsync(
                connectionString,
                cancellationToken);
            Assert.Contains(
                sqlMetrics,
                metric => metric.QueryText.Contains(
                    "LedgerFlow.Accounting.SearchAccounts",
                    StringComparison.Ordinal));
            Assert.Contains(
                sqlMetrics,
                metric => metric.QueryText.Contains(
                    "LedgerFlow.Parties.SearchParties",
                    StringComparison.Ordinal));
            Assert.Contains(
                sqlMetrics,
                metric => metric.QueryText.Contains(
                    "LedgerFlow.Reporting.ListLines",
                    StringComparison.Ordinal));

            var databaseSizeMb = await DatabaseSizeMegabytesAsync(
                connectionString,
                cancellationToken);

            var evidence = new SystemCapacityEvidence(
                DateTime.UtcNow,
                Environment.GetEnvironmentVariable("GITHUB_SHA"),
                JournalCount,
                JournalLineCount,
                PartyCountPerRole * 2,
                LookupEntityCount,
                MeasurementIterations,
                ConcurrentClientCount,
                ConcurrentJournalPostCount +
                ConcurrentReceiptPostCount +
                ConcurrentPaymentPostCount,
                databaseSizeMb,
                measurements,
                concurrency,
                sqlMetrics,
                CapturedDbContextFieldCount: 0);

            var artifactDirectory = CapacityArtifactDirectory(databaseName);
            Directory.CreateDirectory(artifactDirectory);
            var json = JsonSerializer.Serialize(evidence, JsonOptions);
            await File.WriteAllTextAsync(
                Path.Combine(artifactDirectory, "system-capacity-baseline.json"),
                json,
                cancellationToken);

            Console.WriteLine("SYSTEM_CAPACITY_BASELINE_BEGIN");
            Console.WriteLine(json);
            Console.WriteLine("SYSTEM_CAPACITY_BASELINE_END");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<ReportTimingMeasurement> MeasureAsync(
        string name,
        Func<Task<int>> operation)
    {
        var samples = new long[MeasurementIterations];
        var resultCount = 0;

        for (var iteration = 0; iteration < MeasurementIterations; iteration++)
        {
            var started = Stopwatch.GetTimestamp();
            resultCount = await operation();
            var elapsedTicks = Stopwatch.GetTimestamp() - started;
            samples[iteration] =
                elapsedTicks * 1_000_000L /
                Stopwatch.Frequency;
        }

        Array.Sort(samples);
        return new ReportTimingMeasurement(
            name,
            samples[0],
            samples[MeasurementIterations / 2],
            samples[^1],
            resultCount);
    }


    private static async Task<ReportTimingMeasurement> MeasurePreparedAsync<TState>(
        string name,
        Func<Task<TState>> prepare,
        Func<TState, Task<int>> operation)
    {
        var warmup = await prepare();
        await operation(warmup);

        var samples = new long[MeasurementIterations];
        var resultCount = 0;
        for (var iteration = 0; iteration < MeasurementIterations; iteration++)
        {
            var state = await prepare();
            var started = Stopwatch.GetTimestamp();
            resultCount = await operation(state);
            var elapsedTicks = Stopwatch.GetTimestamp() - started;
            samples[iteration] =
                elapsedTicks * 1_000_000L /
                Stopwatch.Frequency;
        }

        Array.Sort(samples);
        return new ReportTimingMeasurement(
            name,
            samples[0],
            samples[MeasurementIterations / 2],
            samples[^1],
            resultCount);
    }

    private static async Task<long> SeedLookupWorkloadAsync(
        string connectionString,
        PerformanceFixture fixture,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SET NOCOUNT ON;

            WITH Numbers AS
            (
                SELECT TOP (@LookupCount)
                    ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
                FROM sys.all_objects AS a
                CROSS JOIN sys.all_objects AS b
            )
            INSERT INTO acct.Account
            (
                CompanyId,
                Code,
                NameEn,
                AccountClass,
                NormalBalance,
                IsPostingAccount,
                IsActive,
                RequiresParty,
                PartyRoleRequirement,
                IsCashAccount,
                IsBankAccount,
                IsControlAccount,
                ControlAccountType,
                CreatedByUserId,
                CreatedAtUtc
            )
            SELECT
                @CompanyId,
                CONCAT('LKP-', RIGHT('00000' + CONVERT(varchar(5), n), 5)),
                CONCAT('Lookup Account ', n),
                4,
                'C',
                1,
                1,
                0,
                0,
                0,
                0,
                0,
                0,
                @UserId,
                SYSUTCDATETIME()
            FROM Numbers;

            WITH Numbers AS
            (
                SELECT TOP (@LookupCount)
                    ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
                FROM sys.all_objects AS a
                CROSS JOIN sys.all_objects AS b
            )
            INSERT INTO acct.Party
            (
                CompanyId,
                PartyCode,
                PartyType,
                NameEn,
                IsActive,
                CreatedByUserId,
                CreatedAtUtc
            )
            SELECT
                @CompanyId,
                CONCAT('P-LKP-', RIGHT('00000' + CONVERT(varchar(5), n), 5)),
                3,
                CONCAT('Lookup Party ', n),
                1,
                @UserId,
                SYSUTCDATETIME()
            FROM Numbers;
            """;

        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(sql, connection)
            {
                CommandTimeout = 120
            };
            command.Parameters.AddWithValue("@LookupCount", LookupEntityCount);
            command.Parameters.AddWithValue("@CompanyId", fixture.CompanyId);
            command.Parameters.AddWithValue("@UserId", fixture.UserId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var context = CreateContext(connectionString);
        return await context.Accounts
            .AsNoTracking()
            .Where(account =>
                account.CompanyId == fixture.CompanyId &&
                account.Code == "LKP-00001")
            .Select(account => account.Id)
            .SingleAsync(cancellationToken);
    }

    private static async Task<JournalSnapshot> CreateCapacityJournalDraftAsync(
        EfJournalStore store,
        PerformanceFixture fixture,
        long offsetAccountId,
        CancellationToken cancellationToken)
    {
        var mutation = new JournalDraftMutation(
            JournalType.General,
            new DateOnly(2026, 6, 15),
            new DateOnly(2026, 6, 15),
            fixture.FiscalYearId,
            fixture.AccountingPeriodId,
            null,
            "Representative capacity Journal",
            MovementAmount,
            MovementAmount,
            [
                new JournalLineMutation(
                    1,
                    fixture.BankAccountId,
                    null,
                    MovementAmount,
                    0m,
                    "Capacity debit",
                    null),
                new JournalLineMutation(
                    2,
                    offsetAccountId,
                    null,
                    0m,
                    MovementAmount,
                    "Capacity credit",
                    null)
            ]);

        var result = await store.CreateDraftAsync(
            fixture.CompanyId,
            fixture.UserId,
            Guid.NewGuid(),
            DateTime.UtcNow,
            mutation,
            cancellationToken);
        Assert.Equal(JournalStoreWriteStatus.Success, result.Status);
        Assert.NotNull(result.Journal);
        return result.Journal;
    }

    private static async Task<int> PostCapacityJournalAsync(
        EfJournalStore store,
        PerformanceFixture fixture,
        JournalSnapshot draft,
        CancellationToken cancellationToken)
    {
        var result = await store.PostDraftAsync(
            fixture.CompanyId,
            draft.Id,
            fixture.UserId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            DateTime.UtcNow,
            draft.RowVersion,
            cancellationToken);

        Assert.Equal(JournalPostStoreStatus.Success, result.Status);
        Assert.NotNull(result.Outcome);
        return 1;
    }

    private static async Task<VoucherSnapshot> CreateCapacityVoucherDraftAsync(
        EfVoucherDraftStore store,
        PerformanceFixture fixture,
        VoucherType voucherType,
        CancellationToken cancellationToken)
    {
        var isReceipt = voucherType == VoucherType.Receipt;
        var mutation = new VoucherDraftMutation(
            voucherType,
            new DateOnly(2026, 6, 15),
            new DateOnly(2026, 6, 15),
            fixture.BankAccountId,
            isReceipt ? fixture.CustomerPartyId : fixture.SupplierPartyId,
            null,
            null,
            PaymentMethod.BankTransfer,
            isReceipt ? "Representative capacity Receipt" : "Representative capacity Payment",
            MovementAmount,
            [
                new VoucherLineMutation(
                    1,
                    isReceipt ? fixture.ReceivableAccountId : fixture.PayableAccountId,
                    isReceipt ? fixture.CustomerPartyId : fixture.SupplierPartyId,
                    MovementAmount,
                    "Capacity counterpart",
                    null)
            ]);

        var result = await store.CreateDraftAsync(
            fixture.CompanyId,
            fixture.UserId,
            Guid.NewGuid(),
            DateTime.UtcNow,
            mutation,
            cancellationToken);
        Assert.Equal(VoucherStoreWriteStatus.Success, result.Status);
        Assert.NotNull(result.Voucher);
        return result.Voucher;
    }

    private static async Task<int> PostCapacityVoucherAsync(
        EfVoucherDraftStore store,
        PerformanceFixture fixture,
        VoucherSnapshot draft,
        VoucherType voucherType,
        CancellationToken cancellationToken)
    {
        var result = voucherType == VoucherType.Receipt
            ? await store.PostReceiptAsync(
                fixture.CompanyId,
                draft.Id,
                fixture.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                DateTime.UtcNow,
                draft.RowVersion,
                cancellationToken)
            : await store.PostPaymentAsync(
                fixture.CompanyId,
                draft.Id,
                fixture.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                DateTime.UtcNow,
                draft.RowVersion,
                cancellationToken);

        Assert.Equal(VoucherPostStoreStatus.Success, result.Status);
        Assert.NotNull(result.Outcome);
        return 1;
    }

    private static async Task<ConcurrentActivityMeasurement> MeasureConcurrentActivityAsync(
        EfAccountStore accountStore,
        EfPartyStore partyStore,
        EfPostedJournalReadStore reportStore,
        EfJournalStore journalStore,
        EfVoucherDraftStore voucherStore,
        PerformanceFixture fixture,
        long offsetAccountId,
        AccountSearchCriteria accountCriteria,
        PartySearchCriteria partyCriteria,
        CancellationToken cancellationToken)
    {
        var journalDrafts = new List<JournalSnapshot>(ConcurrentJournalPostCount);
        for (var index = 0; index < ConcurrentJournalPostCount; index++)
        {
            journalDrafts.Add(await CreateCapacityJournalDraftAsync(
                journalStore,
                fixture,
                offsetAccountId,
                cancellationToken));
        }

        var receiptDrafts = new List<VoucherSnapshot>(ConcurrentReceiptPostCount);
        for (var index = 0; index < ConcurrentReceiptPostCount; index++)
        {
            receiptDrafts.Add(await CreateCapacityVoucherDraftAsync(
                voucherStore,
                fixture,
                VoucherType.Receipt,
                cancellationToken));
        }

        var paymentDrafts = new List<VoucherSnapshot>(ConcurrentPaymentPostCount);
        for (var index = 0; index < ConcurrentPaymentPostCount; index++)
        {
            paymentDrafts.Add(await CreateCapacityVoucherDraftAsync(
                voucherStore,
                fixture,
                VoucherType.Payment,
                cancellationToken));
        }

        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var workingSetBefore = process.WorkingSet64;
        var managedMemoryBefore = GC.GetTotalMemory(forceFullCollection: false);
        var cpuBefore = process.TotalProcessorTime;
        var started = Stopwatch.GetTimestamp();

        var gate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var readTasks = Enumerable.Range(0, ConcurrentClientCount)
            .Select(async _ =>
            {
                await gate.Task;
                var accounts = await accountStore.SearchAsync(
                    fixture.CompanyId,
                    accountCriteria,
                    cancellationToken);
                Assert.Single(accounts.Items);

                var parties = await partyStore.SearchAsync(
                    fixture.CompanyId,
                    partyCriteria,
                    cancellationToken);
                Assert.Single(parties.Items);

                var ledgerLines = await reportStore.ListLinesAsync(
                    fixture.CompanyId,
                    WorkloadFromDate,
                    WorkloadToDate,
                    fixture.BankAccountId,
                    cancellationToken);
                Assert.NotEmpty(ledgerLines);

                var statementLines = await reportStore.ListPartyControlLinesAsync(
                    fixture.CompanyId,
                    fixture.CustomerPartyId,
                    ControlAccountType.AccountsReceivable,
                    WorkloadFromDate,
                    WorkloadToDate,
                    cancellationToken);
                Assert.NotEmpty(statementLines);
            })
            .Cast<Task>()
            .ToList();

        var writeTasks = new List<Task>(
            ConcurrentJournalPostCount +
            ConcurrentReceiptPostCount +
            ConcurrentPaymentPostCount);

        writeTasks.AddRange(journalDrafts.Select(async draft =>
        {
            await gate.Task;
            await PostCapacityJournalAsync(
                journalStore,
                fixture,
                draft,
                cancellationToken);
        }));
        writeTasks.AddRange(receiptDrafts.Select(async draft =>
        {
            await gate.Task;
            await PostCapacityVoucherAsync(
                voucherStore,
                fixture,
                draft,
                VoucherType.Receipt,
                cancellationToken);
        }));
        writeTasks.AddRange(paymentDrafts.Select(async draft =>
        {
            await gate.Task;
            await PostCapacityVoucherAsync(
                voucherStore,
                fixture,
                draft,
                VoucherType.Payment,
                cancellationToken);
        }));

        gate.SetResult(true);
        await Task.WhenAll(readTasks.Concat(writeTasks));

        var elapsedTicks = Stopwatch.GetTimestamp() - started;
        process.Refresh();

        return new ConcurrentActivityMeasurement(
            ConcurrentClientCount,
            writeTasks.Count,
            elapsedTicks * 1_000_000L / Stopwatch.Frequency,
            workingSetBefore,
            process.WorkingSet64,
            managedMemoryBefore,
            GC.GetTotalMemory(forceFullCollection: false),
            (long)(process.TotalProcessorTime - cpuBefore).TotalMilliseconds,
            DeadlockVictimCount: 0,
            TimeoutFailureCount: 0);
    }

    private static void AssertStoresDoNotCaptureDbContext(params object[] stores)
    {
        foreach (var store in stores)
        {
            var capturedContexts = store.GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(field => typeof(DbContext).IsAssignableFrom(field.FieldType))
                .ToArray();

            Assert.Empty(capturedContexts);
        }
    }

    private static async Task<IReadOnlyList<SqlWorkloadMetric>> CaptureTaggedSqlMetricsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                statement_text.[text],
                query_stats.execution_count,
                query_stats.total_logical_reads,
                query_stats.total_elapsed_time
            FROM sys.dm_exec_query_stats AS query_stats
            CROSS APPLY sys.dm_exec_sql_text(query_stats.sql_handle) AS statement_text
            CROSS APPLY sys.dm_exec_query_plan(query_stats.plan_handle) AS query_plan
            WHERE query_plan.dbid = DB_ID()
              AND statement_text.[text] LIKE N'%LedgerFlow.%'
            ORDER BY query_stats.total_elapsed_time DESC;
            """;

        var metrics = new List<SqlWorkloadMetric>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            metrics.Add(new SqlWorkloadMetric(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt64(3)));
        }

        return metrics;
    }

    private static async Task<double> DatabaseSizeMegabytesAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(
            "SELECT COALESCE(SUM(CONVERT(bigint, size)), 0) * 8.0 / 1024.0 FROM sys.database_files;",
            connection);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToDouble(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<PerformanceFixture> CreateRepresentativeWorkloadAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        long companyId;
        long userId;
        long fiscalYearId;
        long accountingPeriodId;
        long bankAccountId;
        long receivableAccountId;
        long payableAccountId;
        long customerPartyId;
        long supplierPartyId;

        await using (var context = CreateContext(connectionString))
        {
            await context.Database.MigrateAsync(cancellationToken);

            var company = new Company
            {
                Code = "PERF",
                NameEn = "Reporting Performance Company",
                NameAr = "شركة قياس أداء التقارير",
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
                Username = "performance-user",
                DisplayName = "Performance User",
                PasswordHash = "performance-test-hash",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Users.Add(user);
            await context.SaveChangesAsync(cancellationToken);
            userId = user.Id;

            var fiscalYear = new FiscalYear
            {
                CompanyId = companyId,
                Code = "FY2026",
                StartDate = WorkloadFromDate,
                EndDate = WorkloadToDate,
                Status = 0,
                IsCurrent = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.FiscalYears.Add(fiscalYear);
            await context.SaveChangesAsync(cancellationToken);
            fiscalYearId = fiscalYear.Id;

            var period = new AccountingPeriod
            {
                CompanyId = companyId,
                FiscalYearId = fiscalYearId,
                PeriodNo = 1,
                Name = "Performance Workload 2026",
                StartDate = WorkloadFromDate,
                EndDate = WorkloadToDate,
                Status = 0
            };
            context.AccountingPeriods.Add(period);
            await context.SaveChangesAsync(cancellationToken);
            accountingPeriodId = period.Id;

            var bank = Account(
                companyId,
                userId,
                "11102",
                "Main Bank",
                "البنك الرئيسي",
                "D",
                1,
                false,
                ControlAccountType.None);
            bank.IsBankAccount = true;

            var receivable = Account(
                companyId,
                userId,
                "11201",
                "Accounts Receivable",
                "الذمم المدينة",
                "D",
                1,
                true,
                ControlAccountType.AccountsReceivable);
            var payable = Account(
                companyId,
                userId,
                "21101",
                "Accounts Payable",
                "الذمم الدائنة",
                "C",
                2,
                true,
                ControlAccountType.AccountsPayable);

            context.Accounts.AddRange(bank, receivable, payable);
            await context.SaveChangesAsync(cancellationToken);
            bankAccountId = bank.Id;
            receivableAccountId = receivable.Id;
            payableAccountId = payable.Id;

            var parties = new List<Party>(PartyCountPerRole * 2);
            for (var index = 1; index <= PartyCountPerRole; index++)
            {
                parties.Add(
                    Party(
                        companyId,
                        userId,
                        $"C-PERF-{index:D3}",
                        PartyType.Customer,
                        $"Customer {index:D3}",
                        $"عميل {index:D3}",
                        receivableAccountId,
                        null));
                parties.Add(
                    Party(
                        companyId,
                        userId,
                        $"S-PERF-{index:D3}",
                        PartyType.Supplier,
                        $"Supplier {index:D3}",
                        $"مورد {index:D3}",
                        null,
                        payableAccountId));
            }

            context.Parties.AddRange(parties);
            await context.SaveChangesAsync(cancellationToken);

            customerPartyId = parties
                .Single(party => party.PartyCode == "C-PERF-001")
                .Id;
            supplierPartyId = parties
                .Single(party => party.PartyCode == "S-PERF-001")
                .Id;
        }

        await SeedJournalWorkloadAsync(
            connectionString,
            companyId,
            userId,
            fiscalYearId,
            accountingPeriodId,
            bankAccountId,
            receivableAccountId,
            payableAccountId,
            cancellationToken);

        return new PerformanceFixture(
            companyId,
            userId,
            fiscalYearId,
            accountingPeriodId,
            bankAccountId,
            receivableAccountId,
            payableAccountId,
            customerPartyId,
            supplierPartyId);
    }

    private static async Task SeedJournalWorkloadAsync(
        string connectionString,
        long companyId,
        long userId,
        long fiscalYearId,
        long accountingPeriodId,
        long bankAccountId,
        long receivableAccountId,
        long payableAccountId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SET NOCOUNT ON;

            WITH Numbers AS
            (
                SELECT TOP (@JournalCount)
                    ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
                FROM sys.all_objects AS a
                CROSS JOIN sys.all_objects AS b
            )
            INSERT INTO acct.JournalEntry
            (
                CompanyId,
                JournalNo,
                JournalType,
                DocumentDate,
                PostingDate,
                FiscalYearId,
                AccountingPeriodId,
                Description,
                Status,
                TotalDebit,
                TotalCredit,
                CreatedByUserId,
                CreatedAtUtc,
                PostedByUserId,
                PostedAtUtc
            )
            SELECT
                @CompanyId,
                CONCAT(
                    'PERF-',
                    RIGHT('000000' + CONVERT(varchar(6), n), 6)),
                CASE WHEN n % 2 = 1 THEN 2 ELSE 3 END,
                DATEADD(day, CONVERT(int, (n - 1) % 365), @StartDate),
                DATEADD(day, CONVERT(int, (n - 1) % 365), @StartDate),
                @FiscalYearId,
                @AccountingPeriodId,
                N'Representative reporting performance workload',
                0,
                0,
                0,
                @UserId,
                SYSUTCDATETIME(),
                NULL,
                NULL
            FROM Numbers;

            WITH PerformanceJournals AS
            (
                SELECT
                    Id,
                    CONVERT(int, RIGHT(JournalNo, 6)) AS n
                FROM acct.JournalEntry
                WHERE CompanyId = @CompanyId
                  AND JournalNo LIKE 'PERF-%'
            )
            INSERT INTO acct.JournalEntryLine
            (
                CompanyId,
                JournalEntryId,
                [LineNo],
                AccountId,
                PartyId,
                Debit,
                Credit,
                Description
            )
            SELECT
                @CompanyId,
                journal.Id,
                1,
                @BankAccountId,
                NULL,
                @MovementAmount,
                0,
                N'Receipt bank'
            FROM PerformanceJournals AS journal
            WHERE journal.n % 2 = 1;

            WITH PerformanceJournals AS
            (
                SELECT
                    Id,
                    CONVERT(int, RIGHT(JournalNo, 6)) AS n
                FROM acct.JournalEntry
                WHERE CompanyId = @CompanyId
                  AND JournalNo LIKE 'PERF-%'
            )
            INSERT INTO acct.JournalEntryLine
            (
                CompanyId,
                JournalEntryId,
                [LineNo],
                AccountId,
                PartyId,
                Debit,
                Credit,
                Description
            )
            SELECT
                @CompanyId,
                journal.Id,
                2,
                @ReceivableAccountId,
                party.Id,
                0,
                @MovementAmount,
                N'Customer receivable'
            FROM PerformanceJournals AS journal
            INNER JOIN acct.Party AS party
                ON party.CompanyId = @CompanyId
               AND party.PartyCode =
                    CONCAT(
                        'C-PERF-',
                        RIGHT(
                            '000' + CONVERT(
                                varchar(3),
                                (((journal.n - 1) / 2) % @PartyCount) + 1),
                            3))
            WHERE journal.n % 2 = 1;

            WITH PerformanceJournals AS
            (
                SELECT
                    Id,
                    CONVERT(int, RIGHT(JournalNo, 6)) AS n
                FROM acct.JournalEntry
                WHERE CompanyId = @CompanyId
                  AND JournalNo LIKE 'PERF-%'
            )
            INSERT INTO acct.JournalEntryLine
            (
                CompanyId,
                JournalEntryId,
                [LineNo],
                AccountId,
                PartyId,
                Debit,
                Credit,
                Description
            )
            SELECT
                @CompanyId,
                journal.Id,
                1,
                @PayableAccountId,
                party.Id,
                @MovementAmount,
                0,
                N'Supplier payable'
            FROM PerformanceJournals AS journal
            INNER JOIN acct.Party AS party
                ON party.CompanyId = @CompanyId
               AND party.PartyCode =
                    CONCAT(
                        'S-PERF-',
                        RIGHT(
                            '000' + CONVERT(
                                varchar(3),
                                (((journal.n / 2) - 1) % @PartyCount) + 1),
                            3))
            WHERE journal.n % 2 = 0;

            WITH PerformanceJournals AS
            (
                SELECT
                    Id,
                    CONVERT(int, RIGHT(JournalNo, 6)) AS n
                FROM acct.JournalEntry
                WHERE CompanyId = @CompanyId
                  AND JournalNo LIKE 'PERF-%'
            )
            INSERT INTO acct.JournalEntryLine
            (
                CompanyId,
                JournalEntryId,
                [LineNo],
                AccountId,
                PartyId,
                Debit,
                Credit,
                Description
            )
            SELECT
                @CompanyId,
                journal.Id,
                2,
                @BankAccountId,
                NULL,
                0,
                @MovementAmount,
                N'Payment bank'
            FROM PerformanceJournals AS journal
            WHERE journal.n % 2 = 0;

            UPDATE acct.JournalEntry
            SET Status = 1,
                TotalDebit = @MovementAmount,
                TotalCredit = @MovementAmount,
                PostedByUserId = @UserId,
                PostedAtUtc = SYSUTCDATETIME()
            WHERE CompanyId = @CompanyId
              AND JournalNo LIKE 'PERF-%'
              AND Status = 0;
            """;

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = 120
        };
        command.Parameters.AddWithValue("@JournalCount", JournalCount);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@FiscalYearId", fiscalYearId);
        command.Parameters.AddWithValue("@AccountingPeriodId", accountingPeriodId);
        command.Parameters.AddWithValue("@BankAccountId", bankAccountId);
        command.Parameters.AddWithValue("@ReceivableAccountId", receivableAccountId);
        command.Parameters.AddWithValue("@PayableAccountId", payableAccountId);
        command.Parameters.AddWithValue("@PartyCount", PartyCountPerRole);
        command.Parameters.AddWithValue("@MovementAmount", MovementAmount);
        command.Parameters.AddWithValue("@StartDate", WorkloadFromDate.ToDateTime(TimeOnly.MinValue));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<CachedQueryPlan>> CaptureTaggedPlansAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                statement_text.[text],
                CONVERT(nvarchar(max), query_plan.query_plan)
            FROM sys.dm_exec_query_stats AS query_stats
            CROSS APPLY sys.dm_exec_sql_text(query_stats.sql_handle) AS statement_text
            CROSS APPLY sys.dm_exec_query_plan(query_stats.plan_handle) AS query_plan
            WHERE query_plan.dbid = DB_ID()
              AND statement_text.[text] LIKE N'%LedgerFlow.Reporting.%'
            ORDER BY query_stats.total_elapsed_time DESC;
            """;

        var plans = new List<CachedQueryPlan>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var queryText = reader.GetString(0);
            var queryPlanXml = reader.GetString(1);
            if (plans.Any(plan =>
                    string.Equals(
                        plan.QueryText,
                        queryText,
                        StringComparison.Ordinal)))
            {
                continue;
            }

            plans.Add(new CachedQueryPlan(queryText, queryPlanXml));
        }

        return plans;
    }

    private static Account Account(
        long companyId,
        long userId,
        string code,
        string nameEn,
        string nameAr,
        string normalBalance,
        byte accountClass,
        bool isControlAccount,
        ControlAccountType controlAccountType) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameAr,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = isControlAccount,
            PartyRoleRequirement = controlAccountType switch
            {
                ControlAccountType.AccountsReceivable => 1,
                ControlAccountType.AccountsPayable => 2,
                _ => 0
            },
            IsControlAccount = isControlAccount,
            ControlAccountType = (byte)controlAccountType,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static Party Party(
        long companyId,
        long userId,
        string code,
        PartyType partyType,
        string nameEn,
        string nameAr,
        long? receivableAccountId,
        long? payableAccountId) =>
        new()
        {
            CompanyId = companyId,
            PartyCode = code,
            PartyType = (byte)partyType,
            NameEn = nameEn,
            NameAr = nameAr,
            DefaultReceivableAccountId = receivableAccountId,
            DefaultPayableAccountId = payableAccountId,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string CapacityArtifactDirectory(string databaseName)
    {
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        return string.IsNullOrWhiteSpace(workspace)
            ? Path.Combine(
                Path.GetTempPath(),
                "LedgerFlowSystemCapacity",
                databaseName)
            : Path.Combine(
                workspace,
                "artifacts",
                "system-capacity");
    }

    private static string PerformanceArtifactDirectory(string databaseName)
    {
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        return string.IsNullOrWhiteSpace(workspace)
            ? Path.Combine(
                Path.GetTempPath(),
                "LedgerFlowReportPerformance",
                databaseName)
            : Path.Combine(
                workspace,
                "artifacts",
                "report-performance");
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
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

    private sealed record PerformanceFixture(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long AccountingPeriodId,
        long BankAccountId,
        long ReceivableAccountId,
        long PayableAccountId,
        long CustomerPartyId,
        long SupplierPartyId);

    private sealed record ReportTimingMeasurement(
        string Name,
        long MinMicroseconds,
        long MedianMicroseconds,
        long MaxMicroseconds,
        int ResultCount);

    private sealed record CachedQueryPlan(
        string QueryText,
        string QueryPlanXml);

    private sealed record ConcurrentActivityMeasurement(
        int ReadClientCount,
        int FinancialWriteCount,
        long WallMicroseconds,
        long WorkingSetBeforeBytes,
        long WorkingSetAfterBytes,
        long ManagedMemoryBeforeBytes,
        long ManagedMemoryAfterBytes,
        long ProcessCpuMilliseconds,
        int DeadlockVictimCount,
        int TimeoutFailureCount);

    private sealed record SqlWorkloadMetric(
        string QueryText,
        long ExecutionCount,
        long TotalLogicalReads,
        long TotalElapsedMicroseconds);

    private sealed record SystemCapacityEvidence(
        DateTime CapturedAtUtc,
        string? CommitSha,
        int JournalCount,
        int JournalLineCount,
        int BaselinePartyCount,
        int LookupEntityCount,
        int MeasurementIterations,
        int ConcurrentReadClientCount,
        int ConcurrentFinancialWriteCount,
        double DatabaseSizeMegabytes,
        IReadOnlyList<ReportTimingMeasurement> Measurements,
        ConcurrentActivityMeasurement ConcurrentActivity,
        IReadOnlyList<SqlWorkloadMetric> TaggedSqlMetrics,
        int CapturedDbContextFieldCount);

    private sealed record ReportPerformanceEvidence(
        DateTime CapturedAtUtc,
        string? CommitSha,
        int JournalCount,
        int JournalLineCount,
        int PartyCount,
        int MeasurementIterations,
        DateOnly FromDate,
        DateOnly ToDate,
        IReadOnlyList<ReportTimingMeasurement> Measurements,
        int CapturedQueryPlanCount);
}
