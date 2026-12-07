using System.Diagnostics;
using System.Text.Json;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class ReportPerformanceBaselineTests
{
    private const int JournalCount = 5_000;
    private const int JournalLineCount = JournalCount * 2;
    private const int PartyCountPerRole = 50;
    private const int MeasurementIterations = 3;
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
                1,
                @MovementAmount,
                @MovementAmount,
                @UserId,
                SYSUTCDATETIME(),
                @UserId,
                SYSUTCDATETIME()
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
