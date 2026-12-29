namespace LedgerFlow.Contracts;

public sealed record CreatePayrollEmployeeRequest(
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
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null,
    string? PrivacySubjectReference = null);

public sealed record UpdatePayrollEmployeeRequest(
    string FullNameEn,
    string FullNameAr,
    string? Iban,
    string? BankName,
    string Status,
    DateOnly? TerminationDate,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    bool IsSocialSecurityEligible,
    bool IsIncomeTaxExempt,
    decimal AnnualPersonalExemption,
    long ExpenseAccountId,
    string RowVersionBase64,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null,
    string? PrivacySubjectReference = null);

public sealed record PayrollEmployeeResponse(
    long Id,
    long CompanyId,
    string EmployeeCode,
    string FullNameEn,
    string FullNameAr,
    string NationalIdMasked,
    string? IbanMasked,
    string? BankName,
    string Status,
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
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
    string? PrivacySubjectReference,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? UpdatedByUserId,
    DateTimeOffset? UpdatedAtUtc,
    string RowVersionBase64);

public sealed record PayrollTaxBracketContract(
    int BracketOrder,
    decimal AnnualLowerBound,
    decimal? AnnualUpperBound,
    decimal MarginalRate);

public sealed record CreatePayrollStatutoryRuleVersionRequest(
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
    IReadOnlyList<PayrollTaxBracketContract> TaxBrackets);

public sealed record ActivatePayrollStatutoryRuleVersionRequest(
    string RowVersionBase64);

public sealed record PayrollStatutoryRuleVersionResponse(
    long Id,
    long CompanyId,
    string RuleCode,
    int VersionNumber,
    string Status,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal EmployeeSscRate,
    decimal EmployerSscRate,
    decimal? SscMonthlySalaryCeiling,
    decimal StandardAnnualExemption,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string? Notes,
    IReadOnlyList<PayrollTaxBracketContract> TaxBrackets,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string RowVersionBase64);

public sealed record RecordPayrollRegimeActivationRequest(
    string ActivationState,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    string ReviewedBy,
    string PrivacyAssessmentReference,
    DateOnly ReviewValidUntil,
    string? Notes = null);

public sealed record RevokePayrollRegimeActivationRequest(
    string Reason,
    string RowVersionBase64);

public sealed record PayrollRegimeActivationResponse(
    long Id,
    long CompanyId,
    string ActivationState,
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
    string RowVersionBase64);

public sealed record PayrollJournalAccountMapContract(
    long EmployerSscExpenseAccountId,
    long NetPayrollPayableAccountId,
    long SscPayableAccountId,
    long IncomeTaxPayableAccountId,
    long OtherDeductionsPayableAccountId);

public sealed record PayrollEmployeeAdjustmentContract(
    long EmployeeId,
    decimal OtherDeductions);

public sealed record CreatePayrollRunRequest(
    Guid CommandId,
    long FiscalYearId,
    long AccountingPeriodId,
    string RunKind,
    DateOnly PayDate,
    long? RuleVersionId,
    PayrollJournalAccountMapContract Accounts,
    IReadOnlyList<long>? EmployeeIds = null,
    IReadOnlyList<PayrollEmployeeAdjustmentContract>? Adjustments = null,
    string? Notes = null);

public sealed record PostPayrollRunRequest(
    Guid CommandId,
    string RowVersionBase64,
    long? WorkflowApprovalRequestId = null);

public sealed record ReversePayrollRunRequest(
    Guid CommandId,
    DateOnly ReversalPostingDate,
    string Reason,
    string RowVersionBase64);

public sealed record PayrollRunLineResponse(
    long Id,
    long PayrollRunId,
    long EmployeeId,
    string EmployeeCode,
    string EmployeeFullNameEn,
    string EmployeeFullNameAr,
    long ExpenseAccountId,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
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

public sealed record PayrollRunSummaryResponse(
    long Id,
    long CompanyId,
    string RunNo,
    long FiscalYearId,
    long AccountingPeriodId,
    string RunKind,
    string Status,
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
    string RowVersionBase64);

public sealed record PayrollRunDetailResponse(
    PayrollRunSummaryResponse Summary,
    IReadOnlyList<PayrollRunLineResponse> Lines);

public sealed record PayrollLiabilityBucketResponse(
    string BucketName,
    long AccountId,
    decimal SubledgerLiability,
    decimal PostedGlCredit,
    decimal Difference);

public sealed record PayrollLiabilityReconciliationResponse(
    long PayrollRunId,
    string RunNo,
    string Status,
    long? JournalEntryId,
    decimal TotalSubledgerLiability,
    decimal TotalPostedGlCredit,
    decimal TotalDifference,
    bool IsReconciled,
    IReadOnlyList<PayrollLiabilityBucketResponse> Buckets);

public sealed record PayrollPayslipResponse(
    long PayrollRunId,
    string RunNo,
    DateOnly PayDate,
    string CurrencyCode,
    string RunStatus,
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

public sealed record PayrollPrintContextResponse(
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

public sealed record PayrollRegisterPrintModelResponse(
    PayrollPrintContextResponse Context,
    string Purpose,
    PayrollRunDetailResponse Register);

public sealed record PayrollPayslipPrintModelResponse(
    PayrollPrintContextResponse Context,
    string Purpose,
    PayrollPayslipResponse Payslip);
