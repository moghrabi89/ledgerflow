using LedgerFlow.Application.Reporting;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Reporting;

public static class ReportIssueCodes
{
    public const string InvalidDateRange = "REPORT_DATE_RANGE_INVALID";
    public const string InvalidAccountId = "REPORT_ACCOUNT_ID_INVALID";
    public const string InvalidDimensionType = "REPORT_DIMENSION_TYPE_INVALID";
    public const string AccountNotFound = "REPORT_ACCOUNT_NOT_FOUND";
    public const string ProjectionIntegrityFault = "REPORT_PROJECTION_INTEGRITY_FAULT";
    public const string TrialBalanceOutOfBalance = "TRIAL_BALANCE_OUT_OF_BALANCE";
    public const string InvalidPartyId = "REPORT_PARTY_ID_INVALID";
    public const string PartyNotFound = "REPORT_PARTY_NOT_FOUND";
    public const string PartyRoleInvalid = "REPORT_PARTY_ROLE_INVALID";
    public const string ArReconciliationMismatch = "AR_RECONCILIATION_MISMATCH";
    public const string ApReconciliationMismatch = "AP_RECONCILIATION_MISMATCH";
    public const string InvalidPagination = "REPORT_PAGINATION_INVALID";
    public const string MaxRowsExceeded = "REPORT_MAX_ROWS_EXCEEDED";
}

public sealed record ReportIssue(
    string Code,
    string Message);

public enum ReportOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    IntegrityFault = 4
}

public sealed record ReportResult<T>(
    ReportOperationStatus Status,
    T? Value,
    IReadOnlyList<ReportIssue> Issues);

public sealed record ReportActor(
    long CompanyId,
    IReadOnlySet<string> Permissions);

public sealed record GeneralJournalQuery(
    DateOnly FromDate,
    DateOnly ToDate,
    int? Skip = null,
    int? Take = null,
    int? MaxRows = null);

public sealed record GeneralLedgerQuery(
    long AccountId,
    DateOnly FromDate,
    DateOnly ToDate,
    int? Skip = null,
    int? Take = null,
    int? MaxRows = null);

public sealed record TrialBalanceQuery(
    DateOnly FromDate,
    DateOnly ToDate);

public sealed record OrganizationalDimensionSummaryQuery(
    OrganizationalDimensionType DimensionType,
    DateOnly FromDate,
    DateOnly ToDate);

public sealed record AccountStatementQuery(
    long AccountId,
    DateOnly FromDate,
    DateOnly ToDate,
    int? Skip = null,
    int? Take = null,
    int? MaxRows = null);

public sealed record PartyStatementQuery(
    long PartyId,
    DateOnly FromDate,
    DateOnly ToDate,
    int? Skip = null,
    int? Take = null,
    int? MaxRows = null);

public enum PartyStatementType
{
    Customer = 1,
    Supplier = 2
}

public enum ReportBalanceSide
{
    Zero = 0,
    Debit = 1,
    Credit = 2
}

public sealed record ReportBalance(
    decimal Amount,
    ReportBalanceSide Side);

public sealed record GeneralJournalLine(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    long? PartyId,
    string? PartyCode,
    string? PartyNameEn,
    string? PartyNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record GeneralJournalReport(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDebit,
    decimal TotalCredit,
    IReadOnlyList<GeneralJournalLine> Lines);

public sealed record GeneralLedgerLine(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long? PartyId,
    string? PartyCode,
    string? PartyNameEn,
    string? PartyNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    ReportBalance RunningBalance,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record GeneralLedgerReport(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    NormalBalance NormalBalance,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalance OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalance ClosingBalance,
    IReadOnlyList<GeneralLedgerLine> Lines);

public sealed record TrialBalanceRow(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    NormalBalance NormalBalance,
    decimal OpeningDebit,
    decimal OpeningCredit,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingDebit,
    decimal ClosingCredit);

public sealed record TrialBalanceReport(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    decimal TotalPeriodDebit,
    decimal TotalPeriodCredit,
    decimal TotalClosingDebit,
    decimal TotalClosingCredit,
    decimal Difference,
    IReadOnlyList<TrialBalanceRow> Rows);

public sealed record OrganizationalDimensionSummaryRow(
    long? DimensionId,
    string? Code,
    string? NameEn,
    string? NameAr,
    bool IsUnassigned,
    decimal Debit,
    decimal Credit,
    decimal NetDebit,
    int LineCount);

public sealed record OrganizationalDimensionSummaryReport(
    OrganizationalDimensionType DimensionType,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal Difference,
    IReadOnlyList<OrganizationalDimensionSummaryRow> Rows);

public sealed record AccountStatementReport(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    NormalBalance NormalBalance,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalance OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalance ClosingBalance,
    IReadOnlyList<GeneralLedgerLine> Lines);

public sealed record PartyStatementLine(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    ReportBalance RunningBalance,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record PartyStatementReport(
    PartyStatementType StatementType,
    long PartyId,
    string PartyCode,
    PartyType PartyType,
    string PartyNameEn,
    string? PartyNameAr,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalance OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalance ClosingBalance,
    IReadOnlyList<PartyStatementLine> Lines);

public sealed record ControlAccountReconciliationRow(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    NormalBalance NormalBalance,
    ReportBalance GeneralLedgerBalance,
    ReportBalance SubledgerBalance,
    decimal Difference);

public sealed record ControlAccountReconciliationReport(
    ControlAccountType ControlAccountType,
    ReportBalance GeneralLedgerBalance,
    ReportBalance SubledgerBalance,
    decimal Difference,
    IReadOnlyList<ControlAccountReconciliationRow> Rows);

public sealed class LedgerReportingService(IPostedJournalReadStore store)
{
    public async Task<ReportResult<GeneralJournalReport>> GeneralJournalAsync(
        ReportActor actor,
        GeneralJournalQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasReportAccess(actor))
        {
            return Forbidden<GeneralJournalReport>();
        }

        var validation = ValidateDateRange(query.FromDate, query.ToDate)
            ?? ValidateRowWindow(query.Skip, query.Take, query.MaxRows);
        if (validation is not null)
        {
            return Invalid<GeneralJournalReport>(validation);
        }

        var lines = await store.ListLinesAsync(
            actor.CompanyId,
            query.FromDate,
            query.ToDate,
            null,
            cancellationToken);

        var integrityIssue = ValidateProjection(lines);
        if (integrityIssue is not null)
        {
            return IntegrityFault<GeneralJournalReport>(integrityIssue);
        }

        var ordered = lines
            .OrderBy(line => line.PostingDate)
            .ThenBy(line => line.JournalEntryId)
            .ThenBy(line => line.LineNo)
            .ToArray();

        var totalDebit = ordered.Sum(line => line.Debit);
        var totalCredit = ordered.Sum(line => line.Credit);
        if (totalDebit != totalCredit)
        {
            return IntegrityFault<GeneralJournalReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "Posted Journal projection is not balanced for the requested reporting range."));
        }

        var rowCapIssue = ValidateMaxRows(ordered.Length, query.MaxRows);
        if (rowCapIssue is not null)
        {
            return Invalid<GeneralJournalReport>(rowCapIssue);
        }

        var windowed = ApplyRowWindow(ordered, query.Skip, query.Take);

        return Success(
            new GeneralJournalReport(
                query.FromDate,
                query.ToDate,
                totalDebit,
                totalCredit,
                windowed.Select(ToGeneralJournalLine).ToArray()));
    }

    public async Task<ReportResult<GeneralLedgerReport>> GeneralLedgerAsync(
        ReportActor actor,
        GeneralLedgerQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasReportAccess(actor))
        {
            return Forbidden<GeneralLedgerReport>();
        }

        if (query.AccountId < 1)
        {
            return Invalid<GeneralLedgerReport>(
                new ReportIssue(
                    ReportIssueCodes.InvalidAccountId,
                    "AccountId must be greater than zero."));
        }

        var validation = ValidateDateRange(query.FromDate, query.ToDate)
            ?? ValidateRowWindow(query.Skip, query.Take, query.MaxRows);
        if (validation is not null)
        {
            return Invalid<GeneralLedgerReport>(validation);
        }

        var account = await store.GetAccountAsync(
            actor.CompanyId,
            query.AccountId,
            cancellationToken);
        if (account is null)
        {
            return new ReportResult<GeneralLedgerReport>(
                ReportOperationStatus.NotFound,
                null,
                [
                    new ReportIssue(
                        ReportIssueCodes.AccountNotFound,
                        "The requested Account was not found in the authenticated company.")
                ]);
        }

        if (!TryNormalBalance(account.NormalBalanceCode, out var normalBalance))
        {
            return IntegrityFault<GeneralLedgerReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The Account normal-balance code is invalid."));
        }

        var opening = await store.GetAccountMovementBeforeAsync(
            actor.CompanyId,
            query.AccountId,
            query.FromDate,
            cancellationToken);
        if (!ValidMovementTotals(opening))
        {
            return IntegrityFault<GeneralLedgerReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The opening-balance projection contains invalid monetary values."));
        }

        var lines = await store.ListLinesAsync(
            actor.CompanyId,
            query.FromDate,
            query.ToDate,
            query.AccountId,
            cancellationToken);

        var integrityIssue = ValidateProjection(lines);
        if (integrityIssue is not null)
        {
            return IntegrityFault<GeneralLedgerReport>(integrityIssue);
        }

        if (lines.Any(line => line.AccountId != query.AccountId))
        {
            return IntegrityFault<GeneralLedgerReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The General Ledger projection returned a line for a different Account."));
        }

        var ordered = lines
            .OrderBy(line => line.PostingDate)
            .ThenBy(line => line.JournalEntryId)
            .ThenBy(line => line.LineNo)
            .ToArray();

        var rowCapIssue = ValidateMaxRows(ordered.Length, query.MaxRows);
        if (rowCapIssue is not null)
        {
            return Invalid<GeneralLedgerReport>(rowCapIssue);
        }

        var runningNetDebit = opening.Debit - opening.Credit;
        var ledgerLines = new List<GeneralLedgerLine>(ordered.Length);
        foreach (var line in ordered)
        {
            runningNetDebit += line.Debit - line.Credit;
            ledgerLines.Add(ToGeneralLedgerLine(line, ToBalance(runningNetDebit)));
        }

        var periodDebit = ordered.Sum(line => line.Debit);
        var periodCredit = ordered.Sum(line => line.Credit);

        return Success(
            new GeneralLedgerReport(
                account.Id,
                account.Code,
                account.NameEn,
                account.NameAr,
                normalBalance,
                query.FromDate,
                query.ToDate,
                ToBalance(opening.Debit - opening.Credit),
                periodDebit,
                periodCredit,
                ToBalance(runningNetDebit),
                ApplyRowWindow(ledgerLines, query.Skip, query.Take)));
    }


    public async Task<ReportResult<OrganizationalDimensionSummaryReport>> OrganizationalDimensionSummaryAsync(
        ReportActor actor,
        OrganizationalDimensionSummaryQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasReportAccess(actor))
        {
            return Forbidden<OrganizationalDimensionSummaryReport>();
        }

        if (!Enum.IsDefined(query.DimensionType))
        {
            return Invalid<OrganizationalDimensionSummaryReport>(
                new ReportIssue(
                    ReportIssueCodes.InvalidDimensionType,
                    "DimensionType must be CostCenter, Department, Branch, Project or ProfitCenter."));
        }

        var validation = ValidateDateRange(query.FromDate, query.ToDate);
        if (validation is not null)
        {
            return Invalid<OrganizationalDimensionSummaryReport>(validation);
        }

        var snapshots = await store.ListOrganizationalDimensionMovementsAsync(
            actor.CompanyId,
            query.DimensionType,
            query.FromDate,
            query.ToDate,
            cancellationToken);

        var rows = new List<OrganizationalDimensionSummaryRow>(snapshots.Count);
        var seenDimensionIds = new HashSet<long?>();
        foreach (var snapshot in snapshots)
        {
            if (!seenDimensionIds.Add(snapshot.DimensionId) ||
                snapshot.LineCount < 1 ||
                !ValidMonetaryPair(snapshot.Debit, snapshot.Credit) ||
                (snapshot.DimensionId is { } dimensionId &&
                 (dimensionId < 1 ||
                  string.IsNullOrWhiteSpace(snapshot.Code) ||
                  string.IsNullOrWhiteSpace(snapshot.NameEn))) ||
                (snapshot.DimensionId is null &&
                 (snapshot.Code is not null ||
                  snapshot.NameEn is not null ||
                  snapshot.NameAr is not null)))
            {
                return IntegrityFault<OrganizationalDimensionSummaryReport>(
                    new ReportIssue(
                        ReportIssueCodes.ProjectionIntegrityFault,
                        "Organizational dimension reporting projection contains invalid or duplicate grouping data."));
            }

            rows.Add(
                new OrganizationalDimensionSummaryRow(
                    snapshot.DimensionId,
                    snapshot.Code,
                    snapshot.NameEn,
                    snapshot.NameAr,
                    snapshot.DimensionId is null,
                    snapshot.Debit,
                    snapshot.Credit,
                    snapshot.Debit - snapshot.Credit,
                    snapshot.LineCount));
        }

        var ordered = rows
            .OrderBy(row => row.IsUnassigned ? 1 : 0)
            .ThenBy(row => row.Code, StringComparer.Ordinal)
            .ThenBy(row => row.DimensionId)
            .ToArray();

        var totalDebit = ordered.Sum(row => row.Debit);
        var totalCredit = ordered.Sum(row => row.Credit);
        var difference = totalDebit - totalCredit;
        if (difference != 0m)
        {
            return IntegrityFault<OrganizationalDimensionSummaryReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "Organizational dimension report does not reconcile to the balanced Posted Journal projection."));
        }

        return Success(
            new OrganizationalDimensionSummaryReport(
                query.DimensionType,
                query.FromDate,
                query.ToDate,
                totalDebit,
                totalCredit,
                difference,
                ordered));
    }


    public async Task<ReportResult<TrialBalanceReport>> TrialBalanceAsync(
        ReportActor actor,
        TrialBalanceQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasReportAccess(actor))
        {
            return Forbidden<TrialBalanceReport>();
        }

        var validation = ValidateDateRange(query.FromDate, query.ToDate);
        if (validation is not null)
        {
            return Invalid<TrialBalanceReport>(validation);
        }

        var snapshots = await store.ListTrialBalanceAccountsAsync(
            actor.CompanyId,
            query.FromDate,
            query.ToDate,
            cancellationToken);

        var rows = new List<TrialBalanceRow>(snapshots.Count);
        var accountIds = new HashSet<long>();

        foreach (var snapshot in snapshots
                     .OrderBy(item => item.AccountCode, StringComparer.Ordinal)
                     .ThenBy(item => item.AccountId))
        {
            if (snapshot.CompanyId != actor.CompanyId ||
                snapshot.AccountId < 1 ||
                string.IsNullOrWhiteSpace(snapshot.AccountCode) ||
                !accountIds.Add(snapshot.AccountId) ||
                !TryNormalBalance(snapshot.NormalBalanceCode, out var normalBalance) ||
                !ValidMonetaryPair(snapshot.OpeningDebit, snapshot.OpeningCredit) ||
                !ValidMonetaryPair(snapshot.PeriodDebit, snapshot.PeriodCredit))
            {
                return IntegrityFault<TrialBalanceReport>(
                    new ReportIssue(
                        ReportIssueCodes.ProjectionIntegrityFault,
                        "Trial Balance projection contains invalid or duplicate Account movement data."));
            }

            var openingNetDebit = snapshot.OpeningDebit - snapshot.OpeningCredit;
            var closingNetDebit =
                openingNetDebit +
                snapshot.PeriodDebit -
                snapshot.PeriodCredit;
            var opening = SplitDebitCredit(openingNetDebit);
            var closing = SplitDebitCredit(closingNetDebit);

            rows.Add(
                new TrialBalanceRow(
                    snapshot.AccountId,
                    snapshot.AccountCode,
                    snapshot.AccountNameEn,
                    snapshot.AccountNameAr,
                    normalBalance,
                    opening.Debit,
                    opening.Credit,
                    snapshot.PeriodDebit,
                    snapshot.PeriodCredit,
                    closing.Debit,
                    closing.Credit));
        }

        var totalOpeningDebit = rows.Sum(row => row.OpeningDebit);
        var totalOpeningCredit = rows.Sum(row => row.OpeningCredit);
        var totalPeriodDebit = rows.Sum(row => row.PeriodDebit);
        var totalPeriodCredit = rows.Sum(row => row.PeriodCredit);
        var totalClosingDebit = rows.Sum(row => row.ClosingDebit);
        var totalClosingCredit = rows.Sum(row => row.ClosingCredit);
        var difference = totalClosingDebit - totalClosingCredit;

        if (totalOpeningDebit != totalOpeningCredit ||
            totalPeriodDebit != totalPeriodCredit ||
            difference != 0m)
        {
            return IntegrityFault<TrialBalanceReport>(
                new ReportIssue(
                    ReportIssueCodes.TrialBalanceOutOfBalance,
                    "Trial Balance is out of balance; official reporting cannot return a reconciled result."));
        }

        return Success(
            new TrialBalanceReport(
                query.FromDate,
                query.ToDate,
                totalOpeningDebit,
                totalOpeningCredit,
                totalPeriodDebit,
                totalPeriodCredit,
                totalClosingDebit,
                totalClosingCredit,
                difference,
                rows));
    }

    public async Task<ReportResult<AccountStatementReport>> AccountStatementAsync(
        ReportActor actor,
        AccountStatementQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        var ledger = await GeneralLedgerAsync(
            actor,
            new GeneralLedgerQuery(
                query.AccountId,
                query.FromDate,
                query.ToDate,
                query.Skip,
                query.Take,
                query.MaxRows),
            cancellationToken);

        if (ledger.Status != ReportOperationStatus.Success ||
            ledger.Value is null)
        {
            return new ReportResult<AccountStatementReport>(
                ledger.Status,
                null,
                ledger.Issues);
        }

        var value = ledger.Value;
        return Success(
            new AccountStatementReport(
                value.AccountId,
                value.AccountCode,
                value.AccountNameEn,
                value.AccountNameAr,
                value.NormalBalance,
                value.FromDate,
                value.ToDate,
                value.OpeningBalance,
                value.PeriodDebit,
                value.PeriodCredit,
                value.ClosingBalance,
                value.Lines));
    }


    public Task<ReportResult<PartyStatementReport>> CustomerStatementAsync(
        ReportActor actor,
        PartyStatementQuery query,
        CancellationToken cancellationToken) =>
        PartyStatementAsync(
            actor,
            query,
            PartyStatementType.Customer,
            ControlAccountType.AccountsReceivable,
            cancellationToken);

    public Task<ReportResult<PartyStatementReport>> SupplierStatementAsync(
        ReportActor actor,
        PartyStatementQuery query,
        CancellationToken cancellationToken) =>
        PartyStatementAsync(
            actor,
            query,
            PartyStatementType.Supplier,
            ControlAccountType.AccountsPayable,
            cancellationToken);

    public Task<ReportResult<ControlAccountReconciliationReport>> AccountsReceivableReconciliationAsync(
        ReportActor actor,
        CancellationToken cancellationToken) =>
        ControlAccountReconciliationAsync(
            actor,
            ControlAccountType.AccountsReceivable,
            ReportIssueCodes.ArReconciliationMismatch,
            cancellationToken);

    public Task<ReportResult<ControlAccountReconciliationReport>> AccountsPayableReconciliationAsync(
        ReportActor actor,
        CancellationToken cancellationToken) =>
        ControlAccountReconciliationAsync(
            actor,
            ControlAccountType.AccountsPayable,
            ReportIssueCodes.ApReconciliationMismatch,
            cancellationToken);

    private async Task<ReportResult<PartyStatementReport>> PartyStatementAsync(
        ReportActor actor,
        PartyStatementQuery query,
        PartyStatementType statementType,
        ControlAccountType controlAccountType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasReportAccess(actor))
        {
            return Forbidden<PartyStatementReport>();
        }

        if (query.PartyId < 1)
        {
            return Invalid<PartyStatementReport>(
                new ReportIssue(
                    ReportIssueCodes.InvalidPartyId,
                    "PartyId must be greater than zero."));
        }

        var validation = ValidateDateRange(query.FromDate, query.ToDate)
            ?? ValidateRowWindow(query.Skip, query.Take, query.MaxRows);
        if (validation is not null)
        {
            return Invalid<PartyStatementReport>(validation);
        }

        var party = await store.GetPartyAsync(
            actor.CompanyId,
            query.PartyId,
            cancellationToken);
        if (party is null)
        {
            return new ReportResult<PartyStatementReport>(
                ReportOperationStatus.NotFound,
                null,
                [
                    new ReportIssue(
                        ReportIssueCodes.PartyNotFound,
                        "The requested Party was not found in the authenticated company.")
                ]);
        }

        var partyType = (PartyType)party.PartyTypeCode;
        if (!Enum.IsDefined(partyType))
        {
            return IntegrityFault<PartyStatementReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The Party type in the reporting projection is invalid."));
        }

        if (!PartySupportsStatement(partyType, statementType))
        {
            return Invalid<PartyStatementReport>(
                new ReportIssue(
                    ReportIssueCodes.PartyRoleInvalid,
                    $"The requested Party is not eligible for a {statementType} statement."));
        }

        var opening = await store.GetPartyControlMovementBeforeAsync(
            actor.CompanyId,
            query.PartyId,
            controlAccountType,
            query.FromDate,
            cancellationToken);
        if (!ValidMovementTotals(opening))
        {
            return IntegrityFault<PartyStatementReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The Party opening-balance projection contains invalid monetary values."));
        }

        var lines = await store.ListPartyControlLinesAsync(
            actor.CompanyId,
            query.PartyId,
            controlAccountType,
            query.FromDate,
            query.ToDate,
            cancellationToken);

        var integrityIssue = ValidateProjection(lines);
        if (integrityIssue is not null)
        {
            return IntegrityFault<PartyStatementReport>(integrityIssue);
        }

        if (lines.Any(line => line.PartyId != query.PartyId))
        {
            return IntegrityFault<PartyStatementReport>(
                new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "The Party statement projection returned a line for a different Party."));
        }

        var ordered = lines
            .OrderBy(line => line.PostingDate)
            .ThenBy(line => line.JournalEntryId)
            .ThenBy(line => line.LineNo)
            .ToArray();

        var rowCapIssue = ValidateMaxRows(ordered.Length, query.MaxRows);
        if (rowCapIssue is not null)
        {
            return Invalid<PartyStatementReport>(rowCapIssue);
        }

        var runningNetDebit = opening.Debit - opening.Credit;
        var statementLines = new List<PartyStatementLine>(ordered.Length);
        foreach (var line in ordered)
        {
            runningNetDebit += line.Debit - line.Credit;
            statementLines.Add(ToPartyStatementLine(line, ToBalance(runningNetDebit)));
        }

        var periodDebit = ordered.Sum(line => line.Debit);
        var periodCredit = ordered.Sum(line => line.Credit);

        return Success(
            new PartyStatementReport(
                statementType,
                party.Id,
                party.PartyCode,
                partyType,
                party.NameEn,
                party.NameAr,
                query.FromDate,
                query.ToDate,
                ToBalance(opening.Debit - opening.Credit),
                periodDebit,
                periodCredit,
                ToBalance(runningNetDebit),
                ApplyRowWindow(statementLines, query.Skip, query.Take)));
    }

    private async Task<ReportResult<ControlAccountReconciliationReport>> ControlAccountReconciliationAsync(
        ReportActor actor,
        ControlAccountType controlAccountType,
        string mismatchIssueCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasReportAccess(actor))
        {
            return Forbidden<ControlAccountReconciliationReport>();
        }

        var snapshots = await store.ListControlAccountReconciliationAsync(
            actor.CompanyId,
            controlAccountType,
            cancellationToken);

        var rows = new List<ControlAccountReconciliationRow>(snapshots.Count);
        var accountIds = new HashSet<long>();
        decimal totalGeneralLedgerNetDebit = 0m;
        decimal totalSubledgerNetDebit = 0m;

        foreach (var snapshot in snapshots
                     .OrderBy(item => item.AccountCode, StringComparer.Ordinal)
                     .ThenBy(item => item.AccountId))
        {
            if (snapshot.CompanyId != actor.CompanyId ||
                snapshot.AccountId < 1 ||
                snapshot.ControlAccountType != controlAccountType ||
                string.IsNullOrWhiteSpace(snapshot.AccountCode) ||
                !accountIds.Add(snapshot.AccountId) ||
                !TryNormalBalance(snapshot.NormalBalanceCode, out var normalBalance) ||
                !ValidMonetaryPair(snapshot.GeneralLedgerDebit, snapshot.GeneralLedgerCredit) ||
                !ValidMonetaryPair(snapshot.SubledgerDebit, snapshot.SubledgerCredit) ||
                snapshot.InvalidPartyLineCount < 0)
            {
                return IntegrityFault<ControlAccountReconciliationReport>(
                    new ReportIssue(
                        ReportIssueCodes.ProjectionIntegrityFault,
                        "Control-account reconciliation contains invalid projection data."));
            }

            var generalLedgerNetDebit =
                snapshot.GeneralLedgerDebit -
                snapshot.GeneralLedgerCredit;
            var subledgerNetDebit =
                snapshot.SubledgerDebit -
                snapshot.SubledgerCredit;
            var difference = generalLedgerNetDebit - subledgerNetDebit;

            if (snapshot.InvalidPartyLineCount != 0 || difference != 0m)
            {
                return IntegrityFault<ControlAccountReconciliationReport>(
                    new ReportIssue(
                        mismatchIssueCode,
                        $"{controlAccountType} control-account reconciliation is out of balance."));
            }

            totalGeneralLedgerNetDebit += generalLedgerNetDebit;
            totalSubledgerNetDebit += subledgerNetDebit;

            rows.Add(
                new ControlAccountReconciliationRow(
                    snapshot.AccountId,
                    snapshot.AccountCode,
                    snapshot.AccountNameEn,
                    snapshot.AccountNameAr,
                    normalBalance,
                    ToBalance(generalLedgerNetDebit),
                    ToBalance(subledgerNetDebit),
                    difference));
        }

        var totalDifference =
            totalGeneralLedgerNetDebit -
            totalSubledgerNetDebit;
        if (totalDifference != 0m)
        {
            return IntegrityFault<ControlAccountReconciliationReport>(
                new ReportIssue(
                    mismatchIssueCode,
                    $"{controlAccountType} reconciliation total is out of balance."));
        }

        return Success(
            new ControlAccountReconciliationReport(
                controlAccountType,
                ToBalance(totalGeneralLedgerNetDebit),
                ToBalance(totalSubledgerNetDebit),
                totalDifference,
                rows));
    }

    private static ReportIssue? ValidateDateRange(DateOnly fromDate, DateOnly toDate) =>
        fromDate > toDate
            ? new ReportIssue(
                ReportIssueCodes.InvalidDateRange,
                "FromDate must be on or before ToDate.")
            : null;

    private static ReportIssue? ValidateRowWindow(int? skip, int? take, int? maxRows)
    {
        if (skip is < 0)
        {
            return new ReportIssue(
                ReportIssueCodes.InvalidPagination,
                "Skip must be zero or greater.");
        }

        if (take is <= 0)
        {
            return new ReportIssue(
                ReportIssueCodes.InvalidPagination,
                "Take must be greater than zero.");
        }

        if (maxRows is <= 0)
        {
            return new ReportIssue(
                ReportIssueCodes.InvalidPagination,
                "MaxRows must be greater than zero.");
        }

        return null;
    }

    private static ReportIssue? ValidateMaxRows(int rowCount, int? maxRows) =>
        maxRows is { } limit && rowCount > limit
            ? new ReportIssue(
                ReportIssueCodes.MaxRowsExceeded,
                $"The requested report returned {rowCount} rows, exceeding the configured safety cap of {limit} rows.")
            : null;

    private static IReadOnlyList<T> ApplyRowWindow<T>(
        IReadOnlyList<T> items,
        int? skip,
        int? take)
    {
        if (skip is null && take is null)
        {
            return items;
        }

        IEnumerable<T> slice = items;
        if (skip is > 0)
        {
            slice = slice.Skip(skip.Value);
        }

        if (take is > 0)
        {
            slice = slice.Take(take.Value);
        }

        return slice.ToArray();
    }

    private static ReportIssue? ValidateProjection(
        IReadOnlyList<PostedJournalLineSnapshot> lines)
    {
        foreach (var line in lines)
        {
            var journalType = (JournalType)line.JournalType;
            var journalStatus = (JournalStatus)line.JournalStatus;

            if (!Enum.IsDefined(journalType) ||
                !Enum.IsDefined(journalStatus) ||
                journalStatus == JournalStatus.Draft)
            {
                return new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "Official reporting received an invalid Journal type or lifecycle state.");
            }

            if (string.IsNullOrWhiteSpace(line.JournalNo))
            {
                return new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "A Posted/Reversed Journal line is missing its official Journal number.");
            }

            var debitPositive = line.Debit > 0;
            var creditPositive = line.Credit > 0;
            if (line.Debit < 0 ||
                line.Credit < 0 ||
                debitPositive == creditPositive ||
                !HasCurrencyScale(line.Debit) ||
                !HasCurrencyScale(line.Credit))
            {
                return new ReportIssue(
                    ReportIssueCodes.ProjectionIntegrityFault,
                    "Official reporting received an invalid Journal monetary line.");
            }
        }

        return null;
    }

    private static bool ValidMovementTotals(ReportMovementTotals totals) =>
        ValidMonetaryPair(totals.Debit, totals.Credit);

    private static bool ValidMonetaryPair(decimal debit, decimal credit) =>
        debit >= 0 &&
        credit >= 0 &&
        HasCurrencyScale(debit) &&
        HasCurrencyScale(credit);

    private static bool HasCurrencyScale(decimal value) =>
        value == decimal.Round(
            value,
            JournalRules.CurrencyScale,
            MidpointRounding.ToEven);

    private static bool TryNormalBalance(
        string code,
        out NormalBalance normalBalance)
    {
        if (string.Equals(code, "D", StringComparison.Ordinal))
        {
            normalBalance = NormalBalance.Debit;
            return true;
        }

        if (string.Equals(code, "C", StringComparison.Ordinal))
        {
            normalBalance = NormalBalance.Credit;
            return true;
        }

        normalBalance = default;
        return false;
    }

    private static GeneralJournalLine ToGeneralJournalLine(
        PostedJournalLineSnapshot line) =>
        new(
            line.PostingDate,
            line.JournalEntryId,
            line.JournalNo!,
            SourceType(line.JournalType),
            Status(line.JournalStatus),
            line.LineReferenceNo ?? line.JournalReferenceNo,
            line.LineNo,
            line.AccountId,
            line.AccountCode,
            line.AccountNameEn,
            line.AccountNameAr,
            line.PartyId,
            line.PartyCode,
            line.PartyNameEn,
            line.PartyNameAr,
            line.LineDescription ?? line.JournalDescription,
            line.Debit,
            line.Credit,
            line.JournalStatus == (byte)JournalStatus.Reversed,
            line.JournalType == (byte)JournalType.Reversal);

    private static GeneralLedgerLine ToGeneralLedgerLine(
        PostedJournalLineSnapshot line,
        ReportBalance runningBalance) =>
        new(
            line.PostingDate,
            line.JournalEntryId,
            line.JournalNo!,
            SourceType(line.JournalType),
            Status(line.JournalStatus),
            line.LineReferenceNo ?? line.JournalReferenceNo,
            line.LineNo,
            line.PartyId,
            line.PartyCode,
            line.PartyNameEn,
            line.PartyNameAr,
            line.LineDescription ?? line.JournalDescription,
            line.Debit,
            line.Credit,
            runningBalance,
            line.JournalStatus == (byte)JournalStatus.Reversed,
            line.JournalType == (byte)JournalType.Reversal);

    private static PartyStatementLine ToPartyStatementLine(
        PostedJournalLineSnapshot line,
        ReportBalance runningBalance) =>
        new(
            line.PostingDate,
            line.JournalEntryId,
            line.JournalNo!,
            SourceType(line.JournalType),
            Status(line.JournalStatus),
            line.LineReferenceNo ?? line.JournalReferenceNo,
            line.LineNo,
            line.AccountId,
            line.AccountCode,
            line.AccountNameEn,
            line.AccountNameAr,
            line.LineDescription ?? line.JournalDescription,
            line.Debit,
            line.Credit,
            runningBalance,
            line.JournalStatus == (byte)JournalStatus.Reversed,
            line.JournalType == (byte)JournalType.Reversal);

    private static bool PartySupportsStatement(
        PartyType partyType,
        PartyStatementType statementType) =>
        statementType switch
        {
            PartyStatementType.Customer =>
                partyType is PartyType.Customer or PartyType.Both,
            PartyStatementType.Supplier =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };

    private static ReportBalance ToBalance(decimal netDebit) =>
        netDebit switch
        {
            > 0 => new ReportBalance(netDebit, ReportBalanceSide.Debit),
            < 0 => new ReportBalance(decimal.Abs(netDebit), ReportBalanceSide.Credit),
            _ => new ReportBalance(0m, ReportBalanceSide.Zero)
        };

    private static (decimal Debit, decimal Credit) SplitDebitCredit(decimal netDebit) =>
        netDebit switch
        {
            > 0 => (netDebit, 0m),
            < 0 => (0m, decimal.Abs(netDebit)),
            _ => (0m, 0m)
        };

    private static string SourceType(byte journalType) =>
        (JournalType)journalType switch
        {
            JournalType.General => "ManualJournal",
            JournalType.Receipt => "ReceiptVoucher",
            JournalType.Payment => "PaymentVoucher",
            JournalType.OpeningBalance => "OpeningBalance",
            JournalType.Reversal => "SystemReversal",
            JournalType.FxRevaluation => "FxRevaluation",
            JournalType.TaxDocument => "TaxDocument",
            JournalType.TreasuryTransfer => "TreasuryTransfer",
            JournalType.TreasuryAdjustment => "TreasuryAdjustment",
            JournalType.ChequeClearing => "ChequeClearing",
            JournalType.InventoryReceipt => "InventoryReceipt",
            JournalType.InventoryIssue => "InventoryIssue",
            JournalType.InventoryTransfer => "InventoryTransfer",
            JournalType.InventoryAdjustment => "InventoryAdjustment",
            JournalType.FixedAssetCapitalization => "FixedAssetCapitalization",
            JournalType.FixedAssetDepreciation => "FixedAssetDepreciation",
            JournalType.FixedAssetDisposal => "FixedAssetDisposal",
            JournalType.FixedAssetAdjustment => "FixedAssetAdjustment",
            JournalType.YearEndClose => "YearEndClose",
            JournalType.PayrollRun => "PayrollRun",
            _ => throw new InvalidOperationException("Unknown Journal type in reporting projection.")
        };

    private static string Status(byte journalStatus) =>
        ((JournalStatus)journalStatus).ToString();

    private static ReportResult<T> Success<T>(T value) =>
        new(ReportOperationStatus.Success, value, []);

    private static ReportResult<T> Forbidden<T>() =>
        new(ReportOperationStatus.Forbidden, default, []);

    private static ReportResult<T> Invalid<T>(ReportIssue issue) =>
        new(ReportOperationStatus.ValidationFailed, default, [issue]);

    private static ReportResult<T> IntegrityFault<T>(ReportIssue issue) =>
        new(ReportOperationStatus.IntegrityFault, default, [issue]);
    private static bool HasReportAccess(ReportActor actor) =>
        actor.Permissions.Contains(PermissionKeys.ReportsView) ||
        actor.Permissions.Contains(PermissionKeys.ReportsPrint) ||
        actor.Permissions.Contains(PermissionKeys.ReportsExport);

}
