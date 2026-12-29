using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Payroll;

namespace LedgerFlow.Application.Payroll;

public sealed record PayrollActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine = null)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public enum PayrollOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5,
    PeriodLocked = 6,
    ActivationRequired = 7,
    ApprovalRequired = 8
}

public sealed record PayrollIssue(
    string Code,
    string Message);

public static class PayrollIssueCodes
{
    public const string ValidationFailed = "PAYROLL_VALIDATION_FAILED";
    public const string ResourceNotFound = "PAYROLL_RESOURCE_NOT_FOUND";
    public const string Forbidden = "PAYROLL_FORBIDDEN";
    public const string Conflict = "PAYROLL_CONFLICT";
    public const string ConcurrencyConflict = "PAYROLL_CONCURRENCY_CONFLICT";
    public const string PeriodLocked = "PAYROLL_PERIOD_LOCKED";
    public const string ActivationRequired = "PAYROLL_ACTIVATION_REQUIRED";
    public const string ActivationExpired = "PAYROLL_ACTIVATION_EXPIRED";
    public const string StatutoryRuleRequired = "PAYROLL_STATUTORY_RULE_REQUIRED";
    public const string StatutoryRuleInvalid = "PAYROLL_STATUTORY_RULE_INVALID";
    public const string WorkflowApprovalRequired = "PAYROLL_WORKFLOW_APPROVAL_REQUIRED";
    public const string WorkflowApprovalPending = "PAYROLL_WORKFLOW_APPROVAL_PENDING";
    public const string WorkflowApprovalStale = "PAYROLL_WORKFLOW_APPROVAL_STALE";
    public const string WorkflowApprovalRejected = "PAYROLL_WORKFLOW_APPROVAL_REJECTED";
    public const string CommandIdReuseMismatch = "PAYROLL_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "PAYROLL_COMMAND_IN_PROGRESS";
    public const string NegativeNetPay = "PAYROLL_NEGATIVE_NET_PAY";
    public const string UnbalancedJournal = "PAYROLL_UNBALANCED_JOURNAL";
    public const string InvalidAccount = "PAYROLL_INVALID_ACCOUNT";
    public const string InvalidDimension = "PAYROLL_INVALID_DIMENSION";
    public const string ReconciliationMismatch = "PAYROLL_RECONCILIATION_MISMATCH";
    public const string DuplicateEmployeeCode = "PAYROLL_DUPLICATE_EMPLOYEE_CODE";
    public const string DuplicateNationalId = "PAYROLL_DUPLICATE_NATIONAL_ID";
    public const string NoActiveEmployees = "PAYROLL_NO_ACTIVE_EMPLOYEES";
}

public sealed record PayrollResult<T>(
    PayrollOperationStatus Status,
    T? Value,
    IReadOnlyList<PayrollIssue> Issues);

public sealed record CreatePayrollEmployeeCommand(
    string EmployeeCode,
    string FullNameEn,
    string FullNameAr,
    string NationalId,
    string? Iban,
    string? BankName,
    DateOnly HireDate,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    bool IsSocialSecurityEligible,
    bool IsIncomeTaxExempt,
    decimal AnnualPersonalExemption,
    long ExpenseAccountId,
    DimensionAssignment? Dimensions = null,
    string? PrivacySubjectReference = null);

public sealed record UpdatePayrollEmployeeCommand(
    string FullNameEn,
    string FullNameAr,
    string? Iban,
    string? BankName,
    PayrollEmployeeStatus Status,
    DateOnly? TerminationDate,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    bool IsSocialSecurityEligible,
    bool IsIncomeTaxExempt,
    decimal AnnualPersonalExemption,
    long ExpenseAccountId,
    DimensionAssignment? Dimensions,
    string? PrivacySubjectReference,
    byte[] ExpectedRowVersion);

public sealed record CreatePayrollStatutoryRuleVersionCommand(
    string RuleCode,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal EmployeeSscRate,
    decimal EmployerSscRate,
    decimal? SscMonthlySalaryCeiling,
    decimal StandardAnnualExemption,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string? Notes,
    IReadOnlyList<PayrollTaxBracketDefinition> TaxBrackets);

public sealed record ActivatePayrollStatutoryRuleVersionCommand(
    byte[] ExpectedRowVersion);

public sealed record RecordPayrollRegimeActivationCommand(
    PayrollActivationState ActivationState,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    string ReviewedBy,
    string PrivacyAssessmentReference,
    DateOnly ReviewValidUntil,
    string? Notes = null);

public sealed record RevokePayrollRegimeActivationCommand(
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record PayrollEmployeeAdjustmentInput(
    long EmployeeId,
    decimal OtherDeductions);

public sealed record CreateAndCalculatePayrollRunCommand(
    Guid CommandId,
    long FiscalYearId,
    long AccountingPeriodId,
    PayrollRunKind RunKind,
    DateOnly PayDate,
    long? RuleVersionId,
    PayrollJournalAccountMap Accounts,
    IReadOnlyList<long>? EmployeeIds = null,
    IReadOnlyList<PayrollEmployeeAdjustmentInput>? Adjustments = null,
    string? Notes = null);

public sealed record PostPayrollRunCommand(
    Guid CommandId,
    byte[] ExpectedRowVersion,
    long? WorkflowApprovalRequestId = null);

public sealed record ReversePayrollRunCommand(
    Guid CommandId,
    DateOnly ReversalPostingDate,
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record PayrollEmployeeSnapshot(
    long Id,
    long CompanyId,
    string EmployeeCode,
    string FullNameEn,
    string FullNameAr,
    string NationalIdMasked,
    string? IbanMasked,
    string? BankName,
    PayrollEmployeeStatus Status,
    DateOnly HireDate,
    DateOnly? TerminationDate,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    bool IsSocialSecurityEligible,
    bool IsIncomeTaxExempt,
    decimal AnnualPersonalExemption,
    long ExpenseAccountId,
    DimensionAssignment? Dimensions,
    string? PrivacySubjectReference,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    byte[] RowVersion);

public sealed record PayrollStatutoryRuleVersionSnapshot(
    long Id,
    long CompanyId,
    string RuleCode,
    int VersionNumber,
    PayrollStatutoryRuleStatus Status,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal EmployeeSscRate,
    decimal EmployerSscRate,
    decimal? SscMonthlySalaryCeiling,
    decimal StandardAnnualExemption,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string? Notes,
    IReadOnlyList<PayrollTaxBracketDefinition> TaxBrackets,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    byte[] RowVersion);

public sealed record PayrollRegimeActivationSnapshot(
    long Id,
    long CompanyId,
    PayrollActivationState ActivationState,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    string ReviewedBy,
    string PrivacyAssessmentReference,
    DateOnly ReviewValidUntil,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? RevokedByUserId,
    DateTimeOffset? RevokedAtUtc,
    string? RevocationReason,
    byte[] RowVersion);

public sealed record PayrollRunLineSnapshot(
    long Id,
    long PayrollRunId,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeFullNameEn,
    string EmployeeFullNameAr,
    long ExpenseAccountId,
    DimensionAssignment? Dimensions,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    decimal GrossSalary,
    decimal InsurableSalary,
    decimal EmployeeSscAmount,
    decimal EmployerSscAmount,
    decimal AnnualizedTaxableIncome,
    decimal IncomeTaxAmount,
    decimal OtherDeductionsAmount,
    decimal NetPay);

public sealed record PayrollRunSummarySnapshot(
    long Id,
    long CompanyId,
    string RunNo,
    long FiscalYearId,
    long AccountingPeriodId,
    PayrollRunKind RunKind,
    PayrollRunStatus Status,
    DateOnly PayDate,
    string CurrencyCode,
    long RuleVersionId,
    long ActivationId,
    long EmployerSscExpenseAccountId,
    long NetPayrollPayableAccountId,
    long SscPayableAccountId,
    long IncomeTaxPayableAccountId,
    long OtherDeductionsPayableAccountId,
    int EmployeeCount,
    decimal TotalGrossSalary,
    decimal TotalEmployeeSsc,
    decimal TotalEmployerSsc,
    decimal TotalIncomeTax,
    decimal TotalOtherDeductions,
    decimal TotalNetPay,
    long? WorkflowApprovalId,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    string? ReversalReason,
    string? Notes,
    Guid CommandId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? CalculatedByUserId,
    DateTimeOffset? CalculatedAtUtc,
    long? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    long? PostedByUserId,
    DateTimeOffset? PostedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    byte[] RowVersion);

public sealed record PayrollRunDetailSnapshot(
    PayrollRunSummarySnapshot Summary,
    IReadOnlyList<PayrollRunLineSnapshot> Lines);

public sealed record PayrollLiabilityBucketSnapshot(
    string BucketName,
    long AccountId,
    decimal SubledgerLiability,
    decimal PostedGlCredit,
    decimal Difference);

public sealed record PayrollLiabilityReconciliationSnapshot(
    long PayrollRunId,
    string RunNo,
    PayrollRunStatus Status,
    long? JournalEntryId,
    decimal TotalSubledgerLiability,
    decimal TotalPostedGlCredit,
    decimal TotalDifference,
    bool IsReconciled,
    IReadOnlyList<PayrollLiabilityBucketSnapshot> Buckets);

public sealed record PayrollPayslipSnapshot(
    long PayrollRunId,
    string RunNo,
    DateOnly PayDate,
    string CurrencyCode,
    PayrollRunStatus RunStatus,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeFullNameEn,
    string EmployeeFullNameAr,
    string NationalIdMasked,
    string? IbanMasked,
    string? BankName,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    decimal GrossSalary,
    decimal InsurableSalary,
    decimal EmployeeSscAmount,
    decimal EmployerSscAmount,
    decimal AnnualizedTaxableIncome,
    decimal IncomeTaxAmount,
    decimal OtherDeductionsAmount,
    decimal NetPay);

public interface IPayrollStore
{
    Task<IReadOnlyList<PayrollEmployeeSnapshot>> ListEmployeesAsync(
        long companyId,
        PayrollEmployeeStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollEmployeeSnapshot>> CreateEmployeeAsync(
        PayrollActor actor,
        CreatePayrollEmployeeCommand command,
        string nationalIdMasked,
        byte[] nationalIdHash,
        string? ibanMasked,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollEmployeeSnapshot>> UpdateEmployeeAsync(
        PayrollActor actor,
        long employeeId,
        UpdatePayrollEmployeeCommand command,
        string? ibanMasked,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>> ListStatutoryRuleVersionsAsync(
        long companyId,
        string? ruleCode,
        PayrollStatutoryRuleStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollStatutoryRuleVersionSnapshot?> GetStatutoryRuleVersionAsync(
        long companyId,
        long ruleVersionId,
        CancellationToken cancellationToken);

    Task<PayrollStatutoryRuleVersionSnapshot?> GetActiveStatutoryRuleVersionForDateAsync(
        long companyId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> CreateStatutoryRuleVersionAsync(
        PayrollActor actor,
        CreatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> ActivateStatutoryRuleVersionAsync(
        PayrollActor actor,
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PayrollRegimeActivationSnapshot>> ListRegimeActivationsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<PayrollRegimeActivationSnapshot?> GetLatestActiveRegimeActivationAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRegimeActivationSnapshot>> RecordRegimeActivationAsync(
        PayrollActor actor,
        RecordPayrollRegimeActivationCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRegimeActivationSnapshot>> RevokeRegimeActivationAsync(
        PayrollActor actor,
        long activationId,
        RevokePayrollRegimeActivationCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PayrollRunSummarySnapshot>> ListRunsAsync(
        long companyId,
        long? fiscalYearId,
        PayrollRunStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollRunDetailSnapshot?> GetRunAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
        PayrollActor actor,
        CreateAndCalculatePayrollRunCommand command,
        long ruleVersionId,
        long activationId,
        IReadOnlyList<PayrollLineCalculationResult> calculatedLines,
        PayrollRunTotals totals,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
        PayrollActor actor,
        long payrollRunId,
        PostPayrollRunCommand command,
        long? resolvedWorkflowApprovalId,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
        PayrollActor actor,
        long payrollRunId,
        ReversePayrollRunCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken);

    Task<PayrollPayslipSnapshot?> GetPayslipAsync(
        long companyId,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken);
}

public interface IPayrollService
{
    Task<PayrollResult<IReadOnlyList<PayrollEmployeeSnapshot>>> ListEmployeesAsync(
        PayrollActor actor,
        PayrollEmployeeStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollEmployeeSnapshot>> CreateEmployeeAsync(
        PayrollActor actor,
        CreatePayrollEmployeeCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollEmployeeSnapshot>> UpdateEmployeeAsync(
        PayrollActor actor,
        long employeeId,
        UpdatePayrollEmployeeCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>>> ListStatutoryRuleVersionsAsync(
        PayrollActor actor,
        string? ruleCode,
        PayrollStatutoryRuleStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> CreateStatutoryRuleVersionAsync(
        PayrollActor actor,
        CreatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> ActivateStatutoryRuleVersionAsync(
        PayrollActor actor,
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<IReadOnlyList<PayrollRegimeActivationSnapshot>>> ListRegimeActivationsAsync(
        PayrollActor actor,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRegimeActivationSnapshot>> RecordRegimeActivationAsync(
        PayrollActor actor,
        RecordPayrollRegimeActivationCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRegimeActivationSnapshot>> RevokeRegimeActivationAsync(
        PayrollActor actor,
        long activationId,
        RevokePayrollRegimeActivationCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<IReadOnlyList<PayrollRunSummarySnapshot>>> ListRunsAsync(
        PayrollActor actor,
        long? fiscalYearId,
        PayrollRunStatus? status,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> GetRunAsync(
        PayrollActor actor,
        long payrollRunId,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
        PayrollActor actor,
        CreateAndCalculatePayrollRunCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
        PayrollActor actor,
        long payrollRunId,
        PostPayrollRunCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
        PayrollActor actor,
        long payrollRunId,
        ReversePayrollRunCommand command,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
        PayrollActor actor,
        long payrollRunId,
        CancellationToken cancellationToken);

    Task<PayrollResult<PayrollPayslipSnapshot>> GetPayslipAsync(
        PayrollActor actor,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken);
}
