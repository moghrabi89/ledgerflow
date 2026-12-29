using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Domain.Payroll;

public enum PayrollEmployeeStatus : byte
{
    Active = 1,
    Suspended = 2,
    Terminated = 3
}

public enum PayrollStatutoryRuleStatus : byte
{
    Draft = 0,
    Active = 1,
    Superseded = 2
}

public enum PayrollRunKind : byte
{
    Regular = 1,
    OffCycle = 2
}

public enum PayrollRunStatus : byte
{
    Draft = 0,
    Calculated = 1,
    PendingApproval = 2,
    Approved = 3,
    Posted = 4,
    Reversed = 5,
    Cancelled = 6
}

public enum PayrollActivationState : byte
{
    PendingReview = 0,
    Active = 1,
    Revoked = 2
}

public sealed class PayrollDomainException : Exception
{
    public PayrollDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public PayrollDomainException(string errorCode, string message, Exception innerException)
        : base(ValidateMessage(message), innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public string ErrorCode { get; }

    private static string ValidateMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return message;
    }
}

public sealed record PayrollTaxBracketDefinition(
    int BracketOrder,
    decimal AnnualLowerBound,
    decimal? AnnualUpperBound,
    decimal MarginalRate);

public sealed record PayrollStatutoryRuleDefinition(
    decimal EmployeeSscRate,
    decimal EmployerSscRate,
    decimal? SscMonthlySalaryCeiling,
    decimal StandardAnnualExemption,
    IReadOnlyList<PayrollTaxBracketDefinition> TaxBrackets);

public sealed record PayrollEmployeeCalculationInput(
    long EmployeeId,
    string EmployeeCode,
    string FullNameEn,
    long ExpenseAccountId,
    decimal BaseSalary,
    decimal HousingAllowance,
    decimal TransportAllowance,
    decimal OtherFixedAllowance,
    decimal OtherDeductions,
    bool IsSocialSecurityEligible,
    bool IsIncomeTaxExempt,
    decimal AnnualPersonalExemption,
    DimensionAssignment? Dimensions = null);

public sealed record PayrollLineCalculationResult(
    long EmployeeId,
    string EmployeeCode,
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

public sealed record PayrollRunTotals(
    int EmployeeCount,
    decimal TotalGrossSalary,
    decimal TotalEmployeeSsc,
    decimal TotalEmployerSsc,
    decimal TotalIncomeTax,
    decimal TotalOtherDeductions,
    decimal TotalNetPay)
{
    public decimal TotalDebit => TotalGrossSalary + TotalEmployerSsc;

    public decimal TotalCredit =>
        TotalNetPay + TotalEmployeeSsc + TotalEmployerSsc + TotalIncomeTax + TotalOtherDeductions;

    public bool IsBalanced => TotalDebit == TotalCredit;
}

public sealed record PayrollJournalAccountMap(
    long EmployerSscExpenseAccountId,
    long NetPayrollPayableAccountId,
    long SscPayableAccountId,
    long IncomeTaxPayableAccountId,
    long OtherDeductionsPayableAccountId);

public sealed record PayrollRegimeActivationPolicyInput(
    PayrollActivationState ActivationState,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    string ReviewedBy,
    string PrivacyAssessmentReference,
    DateOnly ReviewValidUntil);
