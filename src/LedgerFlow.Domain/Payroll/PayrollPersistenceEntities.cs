namespace LedgerFlow.Domain.Payroll;

public sealed class PayrollEmployee
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string EmployeeCode { get; set; } = string.Empty;
    public string FullNameEn { get; set; } = string.Empty;
    public string FullNameAr { get; set; } = string.Empty;
    public string NationalIdMasked { get; set; } = string.Empty;
    public byte[] NationalIdHash { get; set; } = [];
    public string? IbanMasked { get; set; }
    public string? BankName { get; set; }
    public byte Status { get; set; }
    public DateOnly HireDate { get; set; }
    public DateOnly? TerminationDate { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal HousingAllowance { get; set; }
    public decimal TransportAllowance { get; set; }
    public decimal OtherFixedAllowance { get; set; }
    public bool IsSocialSecurityEligible { get; set; }
    public bool IsIncomeTaxExempt { get; set; }
    public decimal AnnualPersonalExemption { get; set; }
    public long ExpenseAccountId { get; set; }
    public long? BranchId { get; set; }
    public long? DepartmentId { get; set; }
    public long? CostCenterId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProfitCenterId { get; set; }
    public string? PrivacySubjectReference { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PayrollStatutoryRuleVersion
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RuleCode { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public byte Status { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal EmployeeSscRate { get; set; }
    public decimal EmployerSscRate { get; set; }
    public decimal? SscMonthlySalaryCeiling { get; set; }
    public decimal StandardAnnualExemption { get; set; }
    public string AuthorityReference { get; set; } = string.Empty;
    public DateOnly AuthorityVerifiedOn { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ActivatedByUserId { get; set; }
    public DateTimeOffset? ActivatedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PayrollStatutoryTaxBracket
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long RuleVersionId { get; set; }
    public int BracketOrder { get; set; }
    public decimal AnnualLowerBound { get; set; }
    public decimal? AnnualUpperBound { get; set; }
    public decimal MarginalRate { get; set; }
}

public sealed class PayrollRegimeActivation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public byte ActivationState { get; set; }
    public string AuthorityReference { get; set; } = string.Empty;
    public DateOnly AuthorityVerifiedOn { get; set; }
    public string ProfessionalReviewReference { get; set; } = string.Empty;
    public string ReviewedBy { get; set; } = string.Empty;
    public string PrivacyAssessmentReference { get; set; } = string.Empty;
    public DateOnly ReviewValidUntil { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? RevokedByUserId { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public string? RevocationReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PayrollRun
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RunNo { get; set; } = string.Empty;
    public long FiscalYearId { get; set; }
    public long AccountingPeriodId { get; set; }
    public byte RunKind { get; set; }
    public byte Status { get; set; }
    public DateOnly PayDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public long RuleVersionId { get; set; }
    public long ActivationId { get; set; }
    public long EmployerSscExpenseAccountId { get; set; }
    public long NetPayrollPayableAccountId { get; set; }
    public long SscPayableAccountId { get; set; }
    public long IncomeTaxPayableAccountId { get; set; }
    public long OtherDeductionsPayableAccountId { get; set; }
    public int EmployeeCount { get; set; }
    public decimal TotalGrossSalary { get; set; }
    public decimal TotalEmployeeSsc { get; set; }
    public decimal TotalEmployerSsc { get; set; }
    public decimal TotalIncomeTax { get; set; }
    public decimal TotalOtherDeductions { get; set; }
    public decimal TotalNetPay { get; set; }
    public long? WorkflowApprovalId { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public string? ReversalReason { get; set; }
    public string? Notes { get; set; }
    public Guid CommandId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? CalculatedByUserId { get; set; }
    public DateTimeOffset? CalculatedAtUtc { get; set; }
    public long? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public long? PostedByUserId { get; set; }
    public DateTimeOffset? PostedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PayrollRunLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PayrollRunId { get; set; }
    public long EmployeeId { get; set; }
    public long ExpenseAccountId { get; set; }
    public long? BranchId { get; set; }
    public long? DepartmentId { get; set; }
    public long? CostCenterId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProfitCenterId { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal HousingAllowance { get; set; }
    public decimal TransportAllowance { get; set; }
    public decimal OtherFixedAllowance { get; set; }
    public decimal GrossSalary { get; set; }
    public decimal InsurableSalary { get; set; }
    public decimal EmployeeSscAmount { get; set; }
    public decimal EmployerSscAmount { get; set; }
    public decimal AnnualizedTaxableIncome { get; set; }
    public decimal IncomeTaxAmount { get; set; }
    public decimal OtherDeductionsAmount { get; set; }
    public decimal NetPay { get; set; }
}
