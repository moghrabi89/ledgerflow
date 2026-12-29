using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Payroll;

namespace LedgerFlow.Application.Printing;

public static class PayrollPrintIssueCodes
{
    public const string CompanyProfileMissing = "PAYROLL_PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "PAYROLL_PRINT_COMPANY_POLICY_INVALID";
    public const string RunNotPrintable = "PAYROLL_PRINT_RUN_NOT_PRINTABLE";
}

public static class PayrollPrintDocumentTypes
{
    public const string EmployeePayslip = "PayrollPayslip";
    public const string PayrollRegister = "PayrollRegister";
}

public enum PayrollPrintOutputPurpose
{
    Print = 0,
    Export = 1
}

public enum PayrollPrintOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    IntegrityFault = 4
}

public sealed record PayrollPrintIssue(
    string Code,
    string Message);

public sealed record PayrollPrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc);

public sealed record PayrollPrintContext(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string DocumentType,
    string TitleEn,
    string TitleAr,
    DateTime GeneratedAtUtc,
    long GeneratedByUserId,
    bool IsOfficial,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record PayrollPayslipPrintSnapshot(
    PayrollPrintContext Context,
    PayrollPayslipSnapshot Payslip);

public sealed record PayrollRegisterPrintSnapshot(
    PayrollPrintContext Context,
    PayrollRunDetailSnapshot Register);

public sealed record PayrollPrintResult<T>(
    PayrollPrintOperationStatus Status,
    T? Value,
    IReadOnlyList<PayrollPrintIssue> Issues);

public sealed class PayrollPrintModelService(
    CompanySettingsService companySettingsService,
    IPayrollService payrollService,
    TimeProvider timeProvider)
{
    public async Task<PayrollPrintResult<PayrollPayslipPrintSnapshot>> PayslipAsync(
        PayrollPrintActor actor,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken,
        PayrollPrintOutputPurpose purpose = PayrollPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<PayrollPayslipPrintSnapshot>();
        }

        var payslipResult = await payrollService.GetPayslipAsync(
            ToPayrollActor(actor),
            payrollRunId,
            employeeId,
            cancellationToken);

        if (payslipResult.Status != PayrollOperationStatus.Success || payslipResult.Value is null)
        {
            return MapPayrollFailure<PayrollPayslipPrintSnapshot>(payslipResult.Status, payslipResult.Issues);
        }

        var payslip = payslipResult.Value;
        if (payslip.RunStatus is PayrollRunStatus.Draft or PayrollRunStatus.Cancelled)
        {
            return Conflict<PayrollPayslipPrintSnapshot>(
                PayrollPrintIssueCodes.RunNotPrintable,
                "Payslip output is unavailable for Draft or Cancelled payroll runs.");
        }

        var isOfficial = payslip.RunStatus is PayrollRunStatus.Posted or PayrollRunStatus.Reversed;
        var contextResult = await ResolveContextAsync(
            actor,
            PayrollPrintDocumentTypes.EmployeePayslip,
            "Employee Payslip",
            "قسيمة راتب موظف",
            isOfficial,
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<PayrollPayslipPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new PayrollPayslipPrintSnapshot(contextResult.Context, payslip));
    }

    public async Task<PayrollPrintResult<PayrollRegisterPrintSnapshot>> PayrollRegisterAsync(
        PayrollPrintActor actor,
        long payrollRunId,
        CancellationToken cancellationToken,
        PayrollPrintOutputPurpose purpose = PayrollPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<PayrollRegisterPrintSnapshot>();
        }

        var runResult = await payrollService.GetRunAsync(
            ToPayrollActor(actor),
            payrollRunId,
            cancellationToken);

        if (runResult.Status != PayrollOperationStatus.Success || runResult.Value is null)
        {
            return MapPayrollFailure<PayrollRegisterPrintSnapshot>(runResult.Status, runResult.Issues);
        }

        var register = runResult.Value;
        if (register.Summary.Status is PayrollRunStatus.Draft or PayrollRunStatus.Cancelled)
        {
            return Conflict<PayrollRegisterPrintSnapshot>(
                PayrollPrintIssueCodes.RunNotPrintable,
                "Payroll register output is unavailable for Draft or Cancelled payroll runs.");
        }

        var isOfficial = register.Summary.Status is PayrollRunStatus.Posted or PayrollRunStatus.Reversed;
        var contextResult = await ResolveContextAsync(
            actor,
            PayrollPrintDocumentTypes.PayrollRegister,
            "Payroll Register",
            "كشف الرواتب",
            isOfficial,
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<PayrollRegisterPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new PayrollRegisterPrintSnapshot(contextResult.Context, register));
    }

    private async Task<(PayrollPrintContext? Context, PayrollPrintIssue? Issue)> ResolveContextAsync(
        PayrollPrintActor actor,
        string documentType,
        string titleEn,
        string titleAr,
        bool isOfficial,
        CancellationToken cancellationToken)
    {
        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return (null, new PayrollPrintIssue(
                PayrollPrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for payroll document output."));
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return (null, new PayrollPrintIssue(
                PayrollPrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy."));
        }

        var context = new PayrollPrintContext(
            CompanyId: company.Id,
            CompanyCode: company.Code,
            CompanyNameEn: company.NameEn,
            CompanyNameAr: company.NameAr,
            BaseCurrencyCode: company.BaseCurrencyCode,
            CurrencyScale: company.CurrencyScale,
            DocumentType: documentType,
            TitleEn: titleEn,
            TitleAr: titleAr,
            GeneratedAtUtc: timeProvider.GetUtcNow().UtcDateTime,
            GeneratedByUserId: actor.UserId,
            IsOfficial: isOfficial,
            TaxRegistrationNo: company.TaxRegistrationNo,
            NationalOrCompanyNo: company.NationalOrCompanyNo,
            ReportHeaderEn: company.ReportHeaderEn,
            ReportHeaderAr: company.ReportHeaderAr,
            ReportLogoAssetName: company.ReportLogoAssetName);

        return (context, null);
    }

    private static bool HasOutputPermission(
        PayrollPrintActor actor,
        PayrollPrintOutputPurpose purpose)
    {
        if (!actor.Permissions.Contains(PermissionKeys.PayrollView))
        {
            return false;
        }

        var outputPermission = purpose switch
        {
            PayrollPrintOutputPurpose.Print => PermissionKeys.ReportsPrint,
            PayrollPrintOutputPurpose.Export => PermissionKeys.ReportsExport,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown payroll print output purpose.")
        };

        return actor.Permissions.Contains(outputPermission);
    }

    private static PayrollActor ToPayrollActor(PayrollPrintActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static PayrollPrintResult<TOut> MapPayrollFailure<TOut>(
        PayrollOperationStatus payrollStatus,
        IReadOnlyList<PayrollIssue> issues)
    {
        var status = payrollStatus switch
        {
            PayrollOperationStatus.Forbidden => PayrollPrintOperationStatus.Forbidden,
            PayrollOperationStatus.NotFound => PayrollPrintOperationStatus.NotFound,
            PayrollOperationStatus.Conflict or PayrollOperationStatus.ConcurrencyConflict =>
                PayrollPrintOperationStatus.Conflict,
            _ => PayrollPrintOperationStatus.IntegrityFault
        };

        return new PayrollPrintResult<TOut>(
            status,
            default,
            issues.Select(i => new PayrollPrintIssue(i.Code, i.Message)).ToArray());
    }

    private static PayrollPrintResult<T> Success<T>(T value) =>
        new(PayrollPrintOperationStatus.Success, value, []);

    private static PayrollPrintResult<T> Forbidden<T>() =>
        new(PayrollPrintOperationStatus.Forbidden, default, []);

    private static PayrollPrintResult<T> Conflict<T>(string code, string message) =>
        new(PayrollPrintOperationStatus.Conflict, default, [new PayrollPrintIssue(code, message)]);

    private static PayrollPrintResult<T> IntegrityFault<T>(string code, string message) =>
        new(PayrollPrintOperationStatus.IntegrityFault, default, [new PayrollPrintIssue(code, message)]);
}
