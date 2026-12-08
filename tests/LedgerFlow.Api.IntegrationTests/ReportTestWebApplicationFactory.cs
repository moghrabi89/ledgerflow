using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Parties;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ReportTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestPostedJournalReadStore ReportStore { get; } = new();
    public TestReportCompanySettingsStore CompanyStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPostedJournalReadStore>();
            services.AddSingleton<IPostedJournalReadStore>(ReportStore);
            services.RemoveAll<ICompanySettingsStore>();
            services.AddSingleton<ICompanySettingsStore>(CompanyStore);
        });
    }
}

public sealed class TestReportCompanySettingsStore : ICompanySettingsStore
{
    private static readonly CompanyProfileSnapshot Company =
        new(
            1,
            "LFT",
            "LedgerFlow Test Company",
            "شركة ليدجرفلو التجريبية",
            "TAX-TEST",
            "REG-TEST",
            "JOD",
            3,
            true,
            new byte[8]);

    public Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CompanyProfileSnapshot?>(
            companyId == Company.Id ? Company : null);
    }

    public Task<CompanySettingsSnapshot?> GetSettingsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CompanySettingsSnapshot?>(null);
    }

    public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CompanySettingsMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            new CompanySettingsStoreUpdateResult(
                CompanySettingsStoreUpdateStatus.NotFound,
                null));
    }
}

public sealed class TestPostedJournalReadStore : IPostedJournalReadStore
{
    private readonly Dictionary<long, ReportAccountSnapshot> _accounts;
    private readonly Dictionary<long, ReportPartySnapshot> _parties;
    private readonly Dictionary<long, ControlAccountType> _controlAccountTypes;
    private readonly IReadOnlyList<PostedJournalLineSnapshot> _lines;
    private readonly bool _corruptTrialBalance;
    private readonly bool _corruptReconciliation;
    private readonly bool _corruptDimensionSummary;

    public TestPostedJournalReadStore(
        bool corruptTrialBalance = false,
        bool corruptReconciliation = false,
        bool corruptDimensionSummary = false)
    {
        _corruptTrialBalance = corruptTrialBalance;
        _corruptReconciliation = corruptReconciliation;
        _corruptDimensionSummary = corruptDimensionSummary;
        _accounts = new Dictionary<long, ReportAccountSnapshot>
        {
            [110] = new(110, 1, "11102", "Main Bank", "البنك الرئيسي", "D"),
            [120] = new(120, 1, "11201", "Accounts Receivable", "الذمم المدينة", "D"),
            [130] = new(130, 1, "3000", "Capital", "رأس المال", "C"),
            [210] = new(210, 1, "21101", "Accounts Payable", "الذمم الدائنة", "C")
        };
        _parties = new Dictionary<long, ReportPartySnapshot>
        {
            [500] = new(500, 1, "C-500", (byte)PartyType.Customer, "Al Noor", "شركة النور"),
            [600] = new(600, 1, "S-600", (byte)PartyType.Supplier, "Al Amal Supplies", "مؤسسة الأمل")
        };
        _controlAccountTypes = new Dictionary<long, ControlAccountType>
        {
            [120] = ControlAccountType.AccountsReceivable,
            [210] = ControlAccountType.AccountsPayable
        };

        _lines =
        [
            Line(900, "OB-2026-000001", 4, 1, new DateOnly(2026, 11, 30), null, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 25.000m, 0m, "Opening bank", null),
            Line(900, "OB-2026-000001", 4, 1, new DateOnly(2026, 11, 30), null, 2, 130, "3000", "Capital", "رأس المال", null, null, null, null, 0m, 25.000m, "Opening capital", null),
            Line(999, null, 1, 0, new DateOnly(2026, 12, 1), null, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 5.000m, 0m, "Draft debit", null),
            Line(999, null, 1, 0, new DateOnly(2026, 12, 1), null, 2, 120, "11201", "Accounts Receivable", "الذمم المدينة", 500, "C-500", "Al Noor", "شركة النور", 0m, 5.000m, "Draft credit", null),
            Line(1001, "RV-2026-000001", 2, 1, new DateOnly(2026, 12, 1), null, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 100.000m, 0m, "Receipt bank", "BANK-1"),
            Line(1001, "RV-2026-000001", 2, 1, new DateOnly(2026, 12, 1), null, 2, 120, "11201", "Accounts Receivable", "الذمم المدينة", 500, "C-500", "Al Noor", "شركة النور", 0m, 100.000m, "Customer settlement", null),
            Line(1002, "JV-2026-000002", 1, 2, new DateOnly(2026, 12, 2), null, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 40.000m, 0m, "Original debit", null),
            Line(1002, "JV-2026-000002", 1, 2, new DateOnly(2026, 12, 2), null, 2, 120, "11201", "Accounts Receivable", "الذمم المدينة", 500, "C-500", "Al Noor", "شركة النور", 0m, 40.000m, "Original credit", null),
            Line(1003, "RX-2026-000001", 5, 1, new DateOnly(2026, 12, 3), 1002, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 0m, 40.000m, "Reversal credit", null),
            Line(1003, "RX-2026-000001", 5, 1, new DateOnly(2026, 12, 3), 1002, 2, 120, "11201", "Accounts Receivable", "الذمم المدينة", 500, "C-500", "Al Noor", "شركة النور", 40.000m, 0m, "Reversal debit", null),
            Line(1004, "OB-2026-000002", 4, 1, new DateOnly(2026, 12, 4), null, 1, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 200.000m, 0m, "Supplier opening counterpart", null),
            Line(1004, "OB-2026-000002", 4, 1, new DateOnly(2026, 12, 4), null, 2, 210, "21101", "Accounts Payable", "الذمم الدائنة", 600, "S-600", "Al Amal Supplies", "مؤسسة الأمل", 0m, 200.000m, "Supplier opening payable", null),
            Line(1005, "PV-2026-000001", 3, 1, new DateOnly(2026, 12, 5), null, 1, 210, "21101", "Accounts Payable", "الذمم الدائنة", 600, "S-600", "Al Amal Supplies", "مؤسسة الأمل", 75.000m, 0m, "Supplier payment", null),
            Line(1005, "PV-2026-000001", 3, 1, new DateOnly(2026, 12, 5), null, 2, 110, "11102", "Main Bank", "البنك الرئيسي", null, null, null, null, 0m, 75.000m, "Payment bank", null)
        ];
    }

    public Task<ReportAccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult<ReportAccountSnapshot?>(
            _accounts.TryGetValue(accountId, out var account) &&
            account.CompanyId == companyId
                ? account
                : null);
    }

    public Task<IReadOnlyList<PostedJournalLineSnapshot>> ListLinesAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var lines = _lines
            .Where(line =>
                companyId == 1 &&
                line.JournalStatus is 1 or 2 &&
                line.PostingDate >= fromDate &&
                line.PostingDate <= toDate &&
                (!accountId.HasValue || line.AccountId == accountId.Value))
            .OrderBy(line => line.PostingDate)
            .ThenBy(line => line.JournalEntryId)
            .ThenBy(line => line.LineNo)
            .ToArray();

        return Task.FromResult<IReadOnlyList<PostedJournalLineSnapshot>>(lines);
    }

    public Task<ReportMovementTotals> GetAccountMovementBeforeAsync(
        long companyId,
        long accountId,
        DateOnly beforeDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var lines = _lines.Where(line =>
            companyId == 1 &&
            line.JournalStatus is 1 or 2 &&
            line.AccountId == accountId &&
            line.PostingDate < beforeDate);

        return Task.FromResult(
            new ReportMovementTotals(
                lines.Sum(line => line.Debit),
                lines.Sum(line => line.Credit)));
    }


    public Task<IReadOnlyList<TrialBalanceAccountSnapshot>> ListTrialBalanceAccountsAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (companyId != 1)
        {
            return Task.FromResult<IReadOnlyList<TrialBalanceAccountSnapshot>>([]);
        }

        var postedLines = _lines
            .Where(line => line.JournalStatus is 1 or 2)
            .ToArray();
        var rows = new List<TrialBalanceAccountSnapshot>(_accounts.Count);

        foreach (var account in _accounts.Values
                     .OrderBy(item => item.Code, StringComparer.Ordinal)
                     .ThenBy(item => item.Id))
        {
            var accountLines = postedLines
                .Where(line => line.AccountId == account.Id)
                .ToArray();
            var openingDebit = accountLines
                .Where(line => line.PostingDate < fromDate)
                .Sum(line => line.Debit);
            var openingCredit = accountLines
                .Where(line => line.PostingDate < fromDate)
                .Sum(line => line.Credit);
            var periodDebit = accountLines
                .Where(line =>
                    line.PostingDate >= fromDate &&
                    line.PostingDate <= toDate)
                .Sum(line => line.Debit);
            var periodCredit = accountLines
                .Where(line =>
                    line.PostingDate >= fromDate &&
                    line.PostingDate <= toDate)
                .Sum(line => line.Credit);

            if (openingDebit == 0m &&
                openingCredit == 0m &&
                periodDebit == 0m &&
                periodCredit == 0m)
            {
                continue;
            }

            rows.Add(
                new TrialBalanceAccountSnapshot(
                    account.Id,
                    account.CompanyId,
                    account.Code,
                    account.NameEn,
                    account.NameAr,
                    account.NormalBalanceCode,
                    openingDebit,
                    openingCredit,
                    periodDebit,
                    periodCredit));
        }

        if (_corruptTrialBalance && rows.Count > 0)
        {
            rows[0] = rows[0] with
            {
                PeriodDebit = rows[0].PeriodDebit + 1.000m
            };
        }

        return Task.FromResult<IReadOnlyList<TrialBalanceAccountSnapshot>>(
            rows.ToArray());
    }


    public Task<IReadOnlyList<OrganizationalDimensionMovementSnapshot>> ListOrganizationalDimensionMovementsAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (companyId != 1 ||
            dimensionType != OrganizationalDimensionType.CostCenter ||
            fromDate > new DateOnly(2026, 12, 3) ||
            toDate < new DateOnly(2026, 12, 1))
        {
            return Task.FromResult<IReadOnlyList<OrganizationalDimensionMovementSnapshot>>([]);
        }

        var assignedCredit = _corruptDimensionSummary ? 39.000m : 40.000m;
        return Task.FromResult<IReadOnlyList<OrganizationalDimensionMovementSnapshot>>(
            [
                new(
                    700,
                    "OPS",
                    "Operations",
                    "العمليات",
                    100.000m,
                    assignedCredit,
                    3),
                new(
                    null,
                    null,
                    null,
                    null,
                    40.000m,
                    100.000m,
                    2)
            ]);
    }


    public Task<ReportPartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult<ReportPartySnapshot?>(
            _parties.TryGetValue(partyId, out var party) &&
            party.CompanyId == companyId
                ? party
                : null);
    }

    public Task<IReadOnlyList<PostedJournalLineSnapshot>> ListPartyControlLinesAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var lines = _lines
            .Where(line =>
                companyId == 1 &&
                line.JournalStatus is 1 or 2 &&
                line.PartyId == partyId &&
                _controlAccountTypes.TryGetValue(line.AccountId, out var lineControlType) &&
                lineControlType == controlAccountType &&
                line.PostingDate >= fromDate &&
                line.PostingDate <= toDate)
            .OrderBy(line => line.PostingDate)
            .ThenBy(line => line.JournalEntryId)
            .ThenBy(line => line.LineNo)
            .ToArray();

        return Task.FromResult<IReadOnlyList<PostedJournalLineSnapshot>>(lines);
    }

    public Task<ReportMovementTotals> GetPartyControlMovementBeforeAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly beforeDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var lines = _lines.Where(line =>
            companyId == 1 &&
            line.JournalStatus is 1 or 2 &&
            line.PartyId == partyId &&
            _controlAccountTypes.TryGetValue(line.AccountId, out var lineControlType) &&
            lineControlType == controlAccountType &&
            line.PostingDate < beforeDate);

        return Task.FromResult(
            new ReportMovementTotals(
                lines.Sum(line => line.Debit),
                lines.Sum(line => line.Credit)));
    }

    public Task<IReadOnlyList<ControlAccountReconciliationSnapshot>> ListControlAccountReconciliationAsync(
        long companyId,
        ControlAccountType controlAccountType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (companyId != 1)
        {
            return Task.FromResult<IReadOnlyList<ControlAccountReconciliationSnapshot>>([]);
        }

        var rows = new List<ControlAccountReconciliationSnapshot>();
        foreach (var pair in _controlAccountTypes
                     .Where(pair => pair.Value == controlAccountType)
                     .OrderBy(pair => _accounts[pair.Key].Code, StringComparer.Ordinal))
        {
            var account = _accounts[pair.Key];
            var generalLedgerLines = _lines
                .Where(line =>
                    line.JournalStatus is 1 or 2 &&
                    line.AccountId == account.Id)
                .ToArray();
            var eligibleSubledgerLines = generalLedgerLines
                .Where(line =>
                    line.PartyId is { } partyId &&
                    _parties.TryGetValue(partyId, out var party) &&
                    PartyEligible(party.PartyTypeCode, controlAccountType))
                .ToArray();
            var invalidPartyLineCount = generalLedgerLines.Count(line =>
                line.PartyId is not { } partyId ||
                !_parties.TryGetValue(partyId, out var party) ||
                !PartyEligible(party.PartyTypeCode, controlAccountType));

            rows.Add(
                new ControlAccountReconciliationSnapshot(
                    account.Id,
                    account.CompanyId,
                    account.Code,
                    account.NameEn,
                    account.NameAr,
                    account.NormalBalanceCode,
                    controlAccountType,
                    generalLedgerLines.Sum(line => line.Debit),
                    generalLedgerLines.Sum(line => line.Credit),
                    eligibleSubledgerLines.Sum(line => line.Debit),
                    eligibleSubledgerLines.Sum(line => line.Credit),
                    invalidPartyLineCount));
        }

        if (_corruptReconciliation && rows.Count > 0)
        {
            rows[0] = rows[0] with
            {
                GeneralLedgerDebit = rows[0].GeneralLedgerDebit + 1.000m
            };
        }

        return Task.FromResult<IReadOnlyList<ControlAccountReconciliationSnapshot>>(
            rows.ToArray());
    }

    private static bool PartyEligible(
        byte partyTypeCode,
        ControlAccountType controlAccountType)
    {
        var partyType = (PartyType)partyTypeCode;
        return controlAccountType switch
        {
            ControlAccountType.AccountsReceivable =>
                partyType is PartyType.Customer or PartyType.Both,
            ControlAccountType.AccountsPayable =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };
    }

    private static PostedJournalLineSnapshot Line(
        long journalEntryId,
        string? journalNo,
        byte journalType,
        byte journalStatus,
        DateOnly postingDate,
        long? reversalOfJournalEntryId,
        int lineNo,
        long accountId,
        string accountCode,
        string accountNameEn,
        string? accountNameAr,
        long? partyId,
        string? partyCode,
        string? partyNameEn,
        string? partyNameAr,
        decimal debit,
        decimal credit,
        string? description,
        string? referenceNo) =>
        new(
            journalEntryId,
            journalNo,
            journalType,
            journalStatus,
            postingDate,
            null,
            "Journal description",
            reversalOfJournalEntryId,
            lineNo,
            accountId,
            accountCode,
            accountNameEn,
            accountNameAr,
            accountId is 130 or 210 ? "C" : "D",
            partyId,
            partyCode,
            partyNameEn,
            partyNameAr,
            debit,
            credit,
            description,
            referenceNo);
}
