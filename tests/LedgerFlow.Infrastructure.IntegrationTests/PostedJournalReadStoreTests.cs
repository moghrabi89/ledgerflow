using LedgerFlow.Application.Reporting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PostedJournalReadStoreTests
{
    private static readonly string[] ExpectedPeriodLineOrder =
    [
        "RV-2026-000001:1",
        "RV-2026-000001:2",
        "JV-2026-000002:1",
        "JV-2026-000002:2",
        "RX-2026-000001:1",
        "RX-2026-000001:2"
    ];

    private static readonly string[] ExpectedTrialBalanceAccountCodes =
    [
        "11102",
        "11201",
        "3000"
    ];

    [Fact]
    public async Task PostedProjectionExcludesDraftsPreservesReversalHistoryAndCalculatesOpening()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReports_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long bankAccountId;
            long receivableAccountId;
            long payableAccountId;
            long capitalAccountId;
            long customerPartyId;
            long supplierPartyId;
            long costCenterId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "REPORTS",
                    NameEn = "Reporting Test Company",
                    NameAr = "شركة اختبار التقارير",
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
                    Username = "report-user",
                    DisplayName = "Report User",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);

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
                await context.SaveChangesAsync(cancellationToken);

                var november = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNo = 11,
                    Name = "November 2026",
                    StartDate = new DateOnly(2026, 11, 1),
                    EndDate = new DateOnly(2026, 11, 30),
                    Status = 0
                };
                var december = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNo = 12,
                    Name = "December 2026",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.AddRange(november, december);
                await context.SaveChangesAsync(cancellationToken);

                var bank = Account(
                    companyId,
                    user.Id,
                    "11102",
                    "Main Bank",
                    "البنك الرئيسي",
                    "D",
                    1);
                var receivable = Account(
                    companyId,
                    user.Id,
                    "11201",
                    "Accounts Receivable",
                    "الذمم المدينة",
                    "D",
                    1);
                receivable.RequiresParty = true;
                receivable.PartyRoleRequirement = 1;
                receivable.IsControlAccount = true;
                receivable.ControlAccountType = 1;

                var payable = Account(
                    companyId,
                    user.Id,
                    "21101",
                    "Accounts Payable",
                    "الذمم الدائنة",
                    "C",
                    2);
                payable.RequiresParty = true;
                payable.PartyRoleRequirement = 2;
                payable.IsControlAccount = true;
                payable.ControlAccountType = 2;

                var capital = Account(
                    companyId,
                    user.Id,
                    "3000",
                    "Capital",
                    "رأس المال",
                    "C",
                    3);

                context.Accounts.AddRange(bank, receivable, payable, capital);
                await context.SaveChangesAsync(cancellationToken);
                bankAccountId = bank.Id;
                receivableAccountId = receivable.Id;
                payableAccountId = payable.Id;
                capitalAccountId = capital.Id;

                var costCenter = new CostCenter
                {
                    CompanyId = companyId,
                    Code = "OPS",
                    NameEn = "Operations",
                    NameAr = "العمليات",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    EffectiveTo = null,
                    IsActive = false,
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.CostCenters.Add(costCenter);
                await context.SaveChangesAsync(cancellationToken);
                costCenterId = costCenter.Id;

                var customer = new Party
                {
                    CompanyId = companyId,
                    PartyCode = "C-500",
                    PartyType = 1,
                    NameEn = "Al Noor",
                    NameAr = "شركة النور",
                    DefaultReceivableAccountId = receivable.Id,
                    IsActive = true,
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var supplier = new Party
                {
                    CompanyId = companyId,
                    PartyCode = "S-600",
                    PartyType = 2,
                    NameEn = "Al Amal Supplies",
                    NameAr = "مؤسسة الأمل",
                    DefaultPayableAccountId = payable.Id,
                    IsActive = true,
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Parties.AddRange(customer, supplier);
                await context.SaveChangesAsync(cancellationToken);
                customerPartyId = customer.Id;
                supplierPartyId = supplier.Id;

                var openingJournal = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    november.Id,
                    "OB-2026-000001",
                    4,
                    0,
                    new DateOnly(2026, 11, 30),
                    0m);
                var draft = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    null,
                    1,
                    0,
                    new DateOnly(2026, 12, 1),
                    5.000m);
                var receipt = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    "RV-2026-000001",
                    2,
                    0,
                    new DateOnly(2026, 12, 1),
                    0m);
                var original = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    "JV-2026-000002",
                    1,
                    0,
                    new DateOnly(2026, 12, 2),
                    0m);

                context.JournalEntries.AddRange(openingJournal, draft, receipt, original);
                await context.SaveChangesAsync(cancellationToken);

                var reversal = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    "RX-2026-000001",
                    5,
                    0,
                    new DateOnly(2026, 12, 3),
                    0m);
                reversal.ReversalOfJournalEntryId = original.Id;
                reversal.ReferenceNo = original.JournalNo;
                var supplierOpening = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    "OB-2026-000002",
                    4,
                    0,
                    new DateOnly(2026, 12, 4),
                    0m);
                var supplierPayment = Journal(
                    companyId,
                    user.Id,
                    fiscalYear.Id,
                    december.Id,
                    "PV-2026-000001",
                    3,
                    0,
                    new DateOnly(2026, 12, 5),
                    0m);

                context.JournalEntries.AddRange(reversal, supplierOpening, supplierPayment);
                await context.SaveChangesAsync(cancellationToken);

                context.JournalEntryLines.AddRange(
                    Line(companyId, openingJournal.Id, 1, bank.Id, null, 25.000m, 0m, "Opening bank"),
                    Line(companyId, openingJournal.Id, 2, capital.Id, null, 0m, 25.000m, "Opening capital"),
                    Line(companyId, draft.Id, 1, bank.Id, null, 5.000m, 0m, "Draft bank"),
                    Line(companyId, draft.Id, 2, capital.Id, null, 0m, 5.000m, "Draft capital"),
                    Line(companyId, receipt.Id, 1, bank.Id, null, 100.000m, 0m, "Receipt bank", costCenterId),
                    Line(companyId, receipt.Id, 2, receivable.Id, customer.Id, 0m, 100.000m, "Customer settlement", costCenterId),
                    Line(companyId, original.Id, 1, bank.Id, null, 40.000m, 0m, "Original bank"),
                    Line(companyId, original.Id, 2, receivable.Id, customer.Id, 0m, 40.000m, "Original receivable"),
                    Line(companyId, reversal.Id, 1, bank.Id, null, 0m, 40.000m, "Reversal bank"),
                    Line(companyId, reversal.Id, 2, receivable.Id, customer.Id, 40.000m, 0m, "Reversal receivable"),
                    Line(companyId, supplierOpening.Id, 1, bank.Id, null, 200.000m, 0m, "Supplier opening counterpart"),
                    Line(companyId, supplierOpening.Id, 2, payable.Id, supplier.Id, 0m, 200.000m, "Supplier opening payable"),
                    Line(companyId, supplierPayment.Id, 1, payable.Id, supplier.Id, 75.000m, 0m, "Supplier payment"),
                    Line(companyId, supplierPayment.Id, 2, bank.Id, null, 0m, 75.000m, "Payment bank"));
                await context.SaveChangesAsync(cancellationToken);

                var postedAtUtc = DateTime.UtcNow;
                PostJournal(openingJournal, 25.000m, user.Id, postedAtUtc);
                PostJournal(receipt, 100.000m, user.Id, postedAtUtc);
                PostJournal(original, 40.000m, user.Id, postedAtUtc, status: 2);
                PostJournal(reversal, 40.000m, user.Id, postedAtUtc);
                PostJournal(supplierOpening, 200.000m, user.Id, postedAtUtc);
                PostJournal(supplierPayment, 75.000m, user.Id, postedAtUtc);
                await context.SaveChangesAsync(cancellationToken);
            }

            var store = new EfPostedJournalReadStore(connectionString);

            var account = await store.GetAccountAsync(
                companyId,
                bankAccountId,
                cancellationToken);
            Assert.NotNull(account);
            Assert.Equal("D", account.NormalBalanceCode);
            Assert.Equal("البنك الرئيسي", account.NameAr);

            var periodLines = await store.ListLinesAsync(
                companyId,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                null,
                cancellationToken);

            Assert.Equal(6, periodLines.Count);
            Assert.DoesNotContain(periodLines, line => line.JournalNo is null);
            Assert.Equal(
                ExpectedPeriodLineOrder,
                periodLines
                    .Select(line => $"{line.JournalNo}:{line.LineNo}")
                    .ToArray());
            Assert.Contains(
                periodLines,
                line =>
                    line.AccountId == receivableAccountId &&
                    line.AccountNameAr == "الذمم المدينة" &&
                    line.PartyNameAr == "شركة النور");
            Assert.All(
                periodLines.Where(line => line.JournalEntryId == periodLines[2].JournalEntryId),
                line => Assert.Equal((byte)2, line.JournalStatus));
            Assert.All(
                periodLines.Where(line => line.JournalType == 5),
                line => Assert.NotNull(line.ReversalOfJournalEntryId));

            var bankLines = await store.ListLinesAsync(
                companyId,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                bankAccountId,
                cancellationToken);
            Assert.Equal(3, bankLines.Count);

            var openingMovement = await store.GetAccountMovementBeforeAsync(
                companyId,
                bankAccountId,
                new DateOnly(2026, 12, 1),
                cancellationToken);
            Assert.Equal(25.000m, openingMovement.Debit);
            Assert.Equal(0m, openingMovement.Credit);


            var trialBalance = await store.ListTrialBalanceAccountsAsync(
                companyId,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken);
            Assert.Equal(
                ExpectedTrialBalanceAccountCodes,
                trialBalance.Select(row => row.AccountCode).ToArray());

            var bankTrialBalance = Assert.Single(
                trialBalance,
                row => row.AccountId == bankAccountId);
            Assert.Equal(25.000m, bankTrialBalance.OpeningDebit);
            Assert.Equal(0m, bankTrialBalance.OpeningCredit);
            Assert.Equal(140.000m, bankTrialBalance.PeriodDebit);
            Assert.Equal(40.000m, bankTrialBalance.PeriodCredit);

            var receivableTrialBalance = Assert.Single(
                trialBalance,
                row => row.AccountId == receivableAccountId);
            Assert.Equal(0m, receivableTrialBalance.OpeningDebit);
            Assert.Equal(0m, receivableTrialBalance.OpeningCredit);
            Assert.Equal(40.000m, receivableTrialBalance.PeriodDebit);
            Assert.Equal(140.000m, receivableTrialBalance.PeriodCredit);

            var capitalTrialBalance = Assert.Single(
                trialBalance,
                row => row.AccountId == capitalAccountId);
            Assert.Equal("C", capitalTrialBalance.NormalBalanceCode);
            Assert.Equal(0m, capitalTrialBalance.OpeningDebit);
            Assert.Equal(25.000m, capitalTrialBalance.OpeningCredit);
            Assert.Equal(0m, capitalTrialBalance.PeriodDebit);
            Assert.Equal(0m, capitalTrialBalance.PeriodCredit);


            var dimensionSummary = await store.ListOrganizationalDimensionMovementsAsync(
                companyId,
                OrganizationalDimensionType.CostCenter,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken);
            Assert.Equal(2, dimensionSummary.Count);

            var assignedDimension = Assert.Single(
                dimensionSummary,
                row => row.DimensionId == costCenterId);
            Assert.Equal("OPS", assignedDimension.Code);
            Assert.Equal("Operations", assignedDimension.NameEn);
            Assert.Equal("العمليات", assignedDimension.NameAr);
            Assert.Equal(100.000m, assignedDimension.Debit);
            Assert.Equal(100.000m, assignedDimension.Credit);
            Assert.Equal(2, assignedDimension.LineCount);

            var historicalUnassigned = Assert.Single(
                dimensionSummary,
                row => row.DimensionId is null);
            Assert.Null(historicalUnassigned.Code);
            Assert.Equal(80.000m, historicalUnassigned.Debit);
            Assert.Equal(80.000m, historicalUnassigned.Credit);
            Assert.Equal(4, historicalUnassigned.LineCount);

            var departmentSummary = await store.ListOrganizationalDimensionMovementsAsync(
                companyId,
                OrganizationalDimensionType.Department,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken);
            var allDepartmentUnassigned = Assert.Single(departmentSummary);
            Assert.Null(allDepartmentUnassigned.DimensionId);
            Assert.Equal(180.000m, allDepartmentUnassigned.Debit);
            Assert.Equal(180.000m, allDepartmentUnassigned.Credit);

            var customerSnapshot = await store.GetPartyAsync(
                companyId,
                customerPartyId,
                cancellationToken);
            Assert.NotNull(customerSnapshot);
            Assert.Equal("C-500", customerSnapshot.PartyCode);
            Assert.Equal((byte)1, customerSnapshot.PartyTypeCode);

            var customerLines = await store.ListPartyControlLinesAsync(
                companyId,
                customerPartyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsReceivable,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken);
            Assert.Equal(3, customerLines.Count);
            Assert.All(customerLines, line => Assert.Equal(receivableAccountId, line.AccountId));

            var supplierOpeningMovement = await store.GetPartyControlMovementBeforeAsync(
                companyId,
                supplierPartyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsPayable,
                new DateOnly(2026, 12, 5),
                cancellationToken);
            Assert.Equal(0m, supplierOpeningMovement.Debit);
            Assert.Equal(200.000m, supplierOpeningMovement.Credit);

            var supplierLines = await store.ListPartyControlLinesAsync(
                companyId,
                supplierPartyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsPayable,
                new DateOnly(2026, 12, 5),
                new DateOnly(2026, 12, 5),
                cancellationToken);
            var supplierPaymentLine = Assert.Single(supplierLines);
            Assert.Equal(payableAccountId, supplierPaymentLine.AccountId);
            Assert.Equal(75.000m, supplierPaymentLine.Debit);

            var arReconciliation = await store.ListControlAccountReconciliationAsync(
                companyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsReceivable,
                cancellationToken);
            var arControl = Assert.Single(arReconciliation);
            Assert.Equal(receivableAccountId, arControl.AccountId);
            Assert.Equal(40.000m, arControl.GeneralLedgerDebit);
            Assert.Equal(140.000m, arControl.GeneralLedgerCredit);
            Assert.Equal(arControl.GeneralLedgerDebit, arControl.SubledgerDebit);
            Assert.Equal(arControl.GeneralLedgerCredit, arControl.SubledgerCredit);
            Assert.Equal(0, arControl.InvalidPartyLineCount);

            var apReconciliation = await store.ListControlAccountReconciliationAsync(
                companyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsPayable,
                cancellationToken);
            var apControl = Assert.Single(apReconciliation);
            Assert.Equal(payableAccountId, apControl.AccountId);
            Assert.Equal(75.000m, apControl.GeneralLedgerDebit);
            Assert.Equal(200.000m, apControl.GeneralLedgerCredit);
            Assert.Equal(apControl.GeneralLedgerDebit, apControl.SubledgerDebit);
            Assert.Equal(apControl.GeneralLedgerCredit, apControl.SubledgerCredit);
            Assert.Equal(0, apControl.InvalidPartyLineCount);

            Assert.Empty(await store.ListLinesAsync(
                companyId + 999,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                null,
                cancellationToken));

            Assert.Empty(await store.ListTrialBalanceAccountsAsync(
                companyId + 999,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken));

            Assert.Null(await store.GetPartyAsync(
                companyId + 999,
                customerPartyId,
                cancellationToken));
            Assert.Empty(await store.ListPartyControlLinesAsync(
                companyId + 999,
                customerPartyId,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsReceivable,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3),
                cancellationToken));
            Assert.Empty(await store.ListControlAccountReconciliationAsync(
                companyId + 999,
                LedgerFlow.Domain.Accounting.ControlAccountType.AccountsReceivable,
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Account Account(
        long companyId,
        long userId,
        string code,
        string nameEn,
        string nameAr,
        string normalBalance,
        byte accountClass) =>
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
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static JournalEntry Journal(
        long companyId,
        long userId,
        long fiscalYearId,
        long accountingPeriodId,
        string? journalNo,
        byte journalType,
        byte status,
        DateOnly postingDate,
        decimal total) =>
        new()
        {
            CompanyId = companyId,
            JournalNo = journalNo,
            JournalType = journalType,
            DocumentDate = postingDate,
            PostingDate = postingDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = accountingPeriodId,
            Description = "Reporting integration fixture",
            Status = status,
            TotalDebit = total,
            TotalCredit = total,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow,
            PostedByUserId = status == 0 ? null : userId,
            PostedAtUtc = status == 0 ? null : DateTime.UtcNow
        };

    private static void PostJournal(
        JournalEntry journal,
        decimal total,
        long userId,
        DateTime postedAtUtc,
        byte status = 1)
    {
        journal.Status = status;
        journal.TotalDebit = total;
        journal.TotalCredit = total;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = postedAtUtc;
    }

    private static JournalEntryLine Line(
        long companyId,
        long journalEntryId,
        int lineNo,
        long accountId,
        long? partyId,
        decimal debit,
        decimal credit,
        string description,
        long? costCenterId = null) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryId = journalEntryId,
            LineNo = lineNo,
            AccountId = accountId,
            PartyId = partyId,
            CostCenterId = costCenterId,
            Debit = debit,
            Credit = credit,
            Description = description,
            CreatedAtUtc = DateTime.UtcNow
        };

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
}
