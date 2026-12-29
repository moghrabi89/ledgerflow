using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Reporting;

public static class ReportPrintIssueCodes
{
    public const string CompanyProfileMissing = "REPORT_PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "REPORT_PRINT_COMPANY_POLICY_INVALID";
}

public enum ReportOutputPurpose
{
    Print = 0,
    Export = 1
}

public static class ReportPrintModelTypes
{
    public const string GeneralJournal = "GeneralJournal";
    public const string GeneralLedger = "GeneralLedger";
    public const string TrialBalance = "TrialBalance";
    public const string AccountStatement = "AccountStatement";
    public const string CustomerStatement = "CustomerStatement";
    public const string SupplierStatement = "SupplierStatement";
    public const string AccountsReceivableReconciliation = "AccountsReceivableReconciliation";
    public const string AccountsPayableReconciliation = "AccountsPayableReconciliation";
    public const string FinancialStatementPackage = "FinancialStatementPackage";
    public const string StatementOfFinancialPosition = "StatementOfFinancialPosition";
    public const string StatementOfProfitOrLoss = "StatementOfProfitOrLoss";
    public const string StatementOfChangesInEquity = "StatementOfChangesInEquity";
    public const string StatementOfCashFlows = "StatementOfCashFlows";
    public const string BudgetVarianceReport = "BudgetVarianceReport";
    public const string RollingForecastReport = "RollingForecastReport";
}

public sealed record ReportPrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions);

public sealed record ReportPrintContext(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string ReportType,
    DateTime GeneratedAtUtc,
    long GeneratedByUserId,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record ReportPrintSnapshot<TReport>(
    ReportPrintContext Context,
    TReport Report);

public sealed class ReportPrintModelService(
    CompanySettingsService companySettingsService,
    LedgerReportingService reportingService,
    TimeProvider timeProvider)
{
    public async Task<ReportResult<ReportPrintSnapshot<GeneralJournalReport>>> GeneralJournalAsync(
        ReportPrintActor actor,
        GeneralJournalQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<GeneralJournalReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.GeneralJournalAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.GeneralJournal, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<GeneralLedgerReport>>> GeneralLedgerAsync(
        ReportPrintActor actor,
        GeneralLedgerQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<GeneralLedgerReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.GeneralLedgerAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.GeneralLedger, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<TrialBalanceReport>>> TrialBalanceAsync(
        ReportPrintActor actor,
        TrialBalanceQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<TrialBalanceReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.TrialBalanceAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.TrialBalance, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<AccountStatementReport>>> AccountStatementAsync(
        ReportPrintActor actor,
        AccountStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<AccountStatementReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.AccountStatementAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.AccountStatement, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<PartyStatementReport>>> CustomerStatementAsync(
        ReportPrintActor actor,
        PartyStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<PartyStatementReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.CustomerStatementAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.CustomerStatement, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<PartyStatementReport>>> SupplierStatementAsync(
        ReportPrintActor actor,
        PartyStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<PartyStatementReport>();
        }
        ArgumentNullException.ThrowIfNull(query);
        var report = await reportingService.SupplierStatementAsync(ToReportActor(actor), query, cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.SupplierStatement, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<ControlAccountReconciliationReport>>> AccountsReceivableReconciliationAsync(
        ReportPrintActor actor,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<ControlAccountReconciliationReport>();
        }
        var report = await reportingService.AccountsReceivableReconciliationAsync(ToReportActor(actor), cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.AccountsReceivableReconciliation, report, cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<ControlAccountReconciliationReport>>> AccountsPayableReconciliationAsync(
        ReportPrintActor actor,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<ControlAccountReconciliationReport>();
        }
        var report = await reportingService.AccountsPayableReconciliationAsync(ToReportActor(actor), cancellationToken);
        return await WrapAsync(actor, ReportPrintModelTypes.AccountsPayableReconciliation, report, cancellationToken);
    }

    private async Task<ReportResult<ReportPrintSnapshot<TReport>>> WrapAsync<TReport>(
        ReportPrintActor actor,
        string reportType,
        ReportResult<TReport> report,
        CancellationToken cancellationToken)
    {
        if (report.Status != ReportOperationStatus.Success || report.Value is null)
        {
            return new ReportResult<ReportPrintSnapshot<TReport>>(report.Status, null, report.Issues);
        }

        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return IntegrityFault<TReport>(
                ReportPrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for report output.");
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return IntegrityFault<TReport>(
                ReportPrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy.");
        }

        var context = new ReportPrintContext(
            company.Id,
            company.Code,
            company.NameEn,
            company.NameAr,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            reportType,
            timeProvider.GetUtcNow().UtcDateTime,
            actor.UserId,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.ReportHeaderEn,
            company.ReportHeaderAr,
            company.ReportLogoAssetName);

        return new ReportResult<ReportPrintSnapshot<TReport>>(
            ReportOperationStatus.Success,
            new ReportPrintSnapshot<TReport>(context, report.Value),
            []);
    }

    private static bool HasPermission(
        ReportPrintActor actor,
        ReportOutputPurpose purpose)
    {
        var permission = purpose switch
        {
            ReportOutputPurpose.Print => PermissionKeys.ReportsPrint,
            ReportOutputPurpose.Export => PermissionKeys.ReportsExport,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown report output purpose.")
        };

        return actor.Permissions.Contains(permission);
    }

    private static ReportActor ToReportActor(ReportPrintActor actor) =>
        new(actor.CompanyId, actor.Permissions);

    private static ReportResult<ReportPrintSnapshot<TReport>> IntegrityFault<TReport>(
        string code,
        string message) =>
        new(
            ReportOperationStatus.IntegrityFault,
            null,
            [new ReportIssue(code, message)]);
    private static ReportResult<ReportPrintSnapshot<TReport>> Forbidden<TReport>() =>
        new(ReportOperationStatus.Forbidden, null, []);

}
