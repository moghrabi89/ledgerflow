using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Reporting;

public sealed class BudgetingPrintModelService(
    CompanySettingsService companySettingsService,
    IBudgetingService budgetingService,
    TimeProvider timeProvider)
{
    public async Task<ReportResult<ReportPrintSnapshot<BudgetVarianceReportDto>>> BudgetVarianceAsync(
        ReportPrintActor actor,
        BudgetVarianceQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<BudgetVarianceReportDto>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.BudgetVarianceReport,
            () => budgetingService.GetBudgetVarianceReportAsync(ToBudgetingActor(actor), query, cancellationToken),
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<RollingForecastReportDto>>> RollingForecastAsync(
        ReportPrintActor actor,
        RollingForecastQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<RollingForecastReportDto>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.RollingForecastReport,
            () => budgetingService.GetRollingForecastReportAsync(ToBudgetingActor(actor), query, cancellationToken),
            cancellationToken);
    }

    private async Task<ReportResult<ReportPrintSnapshot<TReport>>> ExecuteAndWrapAsync<TReport>(
        ReportPrintActor actor,
        string reportType,
        Func<Task<TReport>> loadReport,
        CancellationToken cancellationToken)
    {
        try
        {
            var value = await loadReport();
            return await WrapValueAsync(actor, reportType, value, cancellationToken);
        }
        catch (BudgetingDomainException ex)
        {
            return MapDomainException<TReport>(ex);
        }
    }

    private async Task<ReportResult<ReportPrintSnapshot<TReport>>> WrapValueAsync<TReport>(
        ReportPrintActor actor,
        string reportType,
        TReport value,
        CancellationToken cancellationToken)
    {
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
            new ReportPrintSnapshot<TReport>(context, value),
            []);
    }

    private static bool HasOutputPermission(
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

    private static BudgetingActor ToBudgetingActor(ReportPrintActor actor) =>
        new(actor.UserId, actor.CompanyId, actor.Permissions);

    private static ReportResult<ReportPrintSnapshot<TReport>> MapDomainException<TReport>(
        BudgetingDomainException ex)
    {
        var status = ex.ErrorCode switch
        {
            BudgetingService.PermissionDeniedErrorCode => ReportOperationStatus.Forbidden,
            BudgetingService.ResourceNotFoundErrorCode => ReportOperationStatus.NotFound,
            BudgetingRules.InvalidInputErrorCode or
            BudgetingService.InvalidCommandErrorCode => ReportOperationStatus.ValidationFailed,
            _ => ReportOperationStatus.IntegrityFault
        };

        return new ReportResult<ReportPrintSnapshot<TReport>>(
            status,
            null,
            status == ReportOperationStatus.Forbidden ? [] : [new ReportIssue(ex.ErrorCode, ex.Message)]);
    }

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
