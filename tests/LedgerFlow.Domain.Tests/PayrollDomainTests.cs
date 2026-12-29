using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using Xunit;

namespace LedgerFlow.Domain.Tests;

public sealed class PayrollDomainTests
{
    private static PayrollStatutoryRuleDefinition CreateSampleRule(
        decimal employeeSscRate = 0.075m,
        decimal employerSscRate = 0.1425m,
        decimal? sscCeiling = 3000m,
        decimal standardAnnualExemption = 9000m,
        IReadOnlyList<PayrollTaxBracketDefinition>? brackets = null) =>
        new(
            EmployeeSscRate: employeeSscRate,
            EmployerSscRate: employerSscRate,
            SscMonthlySalaryCeiling: sscCeiling,
            StandardAnnualExemption: standardAnnualExemption,
            TaxBrackets: brackets ??
            [
                new PayrollTaxBracketDefinition(1, 0m, 5000m, 0.05m),
                new PayrollTaxBracketDefinition(2, 5000m, 10000m, 0.10m),
                new PayrollTaxBracketDefinition(3, 10000m, null, 0.15m)
            ]);

    private static PayrollRegimeActivationPolicyInput CreateValidActivation(
        PayrollActivationState state = PayrollActivationState.Active,
        string authorityRef = "AUTH-TEST-2026",
        DateOnly? verifiedOn = null,
        string reviewRef = "PR-PAYROLL-2026-001",
        string reviewedBy = "Licensed Payroll Advisor",
        string privacyRef = "DPIA-PAYROLL-2026-001",
        DateOnly? validUntil = null)
    {
        var verified = verifiedOn ?? new DateOnly(2026, 1, 1);
        var until = validUntil ?? new DateOnly(2026, 12, 31);
        return new PayrollRegimeActivationPolicyInput(
            ActivationState: state,
            AuthorityReference: authorityRef,
            AuthorityVerifiedOn: verified,
            ProfessionalReviewReference: reviewRef,
            ReviewedBy: reviewedBy,
            PrivacyAssessmentReference: privacyRef,
            ReviewValidUntil: until);
    }

    private static PayrollJournalAccountMap CreateAccountMap() =>
        new(
            EmployerSscExpenseAccountId: 5102,
            NetPayrollPayableAccountId: 2101,
            SscPayableAccountId: 2102,
            IncomeTaxPayableAccountId: 2103,
            OtherDeductionsPayableAccountId: 2104);

    [Fact]
    public void CoreEnumsIncludePayrollRun20()
    {
        Assert.Equal((byte)20, (byte)JournalType.PayrollRun);
        Assert.Equal((byte)20, (byte)FinancialDocumentType.PayrollRun);
    }

    [Fact]
    public void ValidateStatutoryRuleValidRuleReturnsNoErrors()
    {
        var rule = CreateSampleRule();
        var errors = PayrollRules.ValidateStatutoryRule(
            rule,
            effectiveFrom: new DateOnly(2026, 1, 1),
            effectiveTo: new DateOnly(2026, 12, 31),
            authorityReference: "STAT-REF-2026",
            authorityVerifiedOn: new DateOnly(2026, 1, 1));

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateStatutoryRuleRejectsNegativeRatesInvalidDatesAndBlankAuthority()
    {
        var rule = CreateSampleRule(
            employeeSscRate: -0.01m,
            employerSscRate: 1.05m,
            sscCeiling: -100m,
            standardAnnualExemption: -1m);

        var errors = PayrollRules.ValidateStatutoryRule(
            rule,
            effectiveFrom: new DateOnly(2026, 6, 1),
            effectiveTo: new DateOnly(2026, 5, 31),
            authorityReference: "   ",
            authorityVerifiedOn: default);

        Assert.Contains(errors, e => e.Contains("EffectiveTo", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("AuthorityReference", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("AuthorityVerifiedOn", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("EmployeeSscRate", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("EmployerSscRate", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("SscMonthlySalaryCeiling", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("StandardAnnualExemption", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateStatutoryRuleRejectsOverlappingNonContiguousOrNonMonotonicBrackets()
    {
        var overlapping = CreateSampleRule(brackets:
        [
            new PayrollTaxBracketDefinition(1, 100m, 5000m, 0.10m),
            new PayrollTaxBracketDefinition(2, 4500m, 10000m, 0.05m),
            new PayrollTaxBracketDefinition(3, 12000m, null, 0.20m)
        ]);

        var errors = PayrollRules.ValidateStatutoryRule(
            overlapping,
            effectiveFrom: new DateOnly(2026, 1, 1),
            effectiveTo: null,
            authorityReference: "STAT-REF-2026",
            authorityVerifiedOn: new DateOnly(2026, 1, 1));

        Assert.Contains(errors, e => e.Contains("AnnualLowerBound of 0", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("monotonically non-decreasing", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("strict contiguity", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateRegimeActivationAllowsValidActiveRecordWithinWindow()
    {
        var activation = CreateValidActivation(
            verifiedOn: new DateOnly(2026, 1, 1),
            validUntil: new DateOnly(2026, 12, 31));

        var errors = PayrollRules.ValidateRegimeActivation(activation, new DateOnly(2026, 12, 31));

        Assert.Empty(errors);
    }

    [Fact]
    public void ValidateRegimeActivationDeniesExpiredByOneDay()
    {
        var activation = CreateValidActivation(
            verifiedOn: new DateOnly(2026, 1, 1),
            validUntil: new DateOnly(2026, 12, 31));

        var errors = PayrollRules.ValidateRegimeActivation(activation, new DateOnly(2027, 1, 1));

        Assert.Contains(errors, e => e.Contains("expired", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateRegimeActivationDeniesValidityExceeding366Days()
    {
        var activation = CreateValidActivation(
            verifiedOn: new DateOnly(2026, 1, 1),
            validUntil: new DateOnly(2026, 1, 1).AddDays(367));

        var errors = PayrollRules.ValidateRegimeActivation(activation, new DateOnly(2026, 6, 1));

        Assert.Contains(errors, e => e.Contains("366", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateRegimeActivationDeniesMissingReviewReferencesAndRevokedState()
    {
        var activation = CreateValidActivation(
            state: PayrollActivationState.Revoked,
            authorityRef: "",
            reviewRef: "  ",
            reviewedBy: "",
            privacyRef: "");

        var errors = PayrollRules.ValidateRegimeActivation(activation, new DateOnly(2026, 6, 1));

        Assert.Contains(errors, e => e.Contains("Active state", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("AuthorityReference", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("ProfessionalReviewReference", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("ReviewedBy", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("PrivacyAssessmentReference", StringComparison.Ordinal));
    }

    [Fact]
    public void CalculateEmployeeLineComputesProgressiveTaxAndSscCeilingWithBankersRounding()
    {
        var rule = CreateSampleRule(
            employeeSscRate: 0.05m,
            employerSscRate: 0.10m,
            sscCeiling: 2000m,
            standardAnnualExemption: 6000m,
            brackets:
            [
                new PayrollTaxBracketDefinition(1, 0m, 10000m, 0.05m),
                new PayrollTaxBracketDefinition(2, 10000m, 20000m, 0.10m),
                new PayrollTaxBracketDefinition(3, 20000m, null, 0.20m)
            ]);

        var employee = new PayrollEmployeeCalculationInput(
            EmployeeId: 101,
            EmployeeCode: "EMP-001",
            FullNameEn: "Tariq Al-Hassan",
            ExpenseAccountId: 5101,
            BaseSalary: 2000m,
            HousingAllowance: 400m,
            TransportAllowance: 100m,
            OtherFixedAllowance: 0m,
            OtherDeductions: 50m,
            IsSocialSecurityEligible: true,
            IsIncomeTaxExempt: false,
            AnnualPersonalExemption: 2000m,
            Dimensions: new DimensionAssignment(CostCenterId: 10, DepartmentId: 20, BranchId: 30, ProjectId: null, ProfitCenterId: null));

        var result = PayrollRules.CalculateEmployeeLine(employee, rule);

        // Gross = 2500.000; Insurable capped at 2000.000
        // Employee SSC = 2000 * 0.05 = 100.000; Employer SSC = 2000 * 0.10 = 200.000
        // Annual gross = 30000; Total exemption = 6000 + 2000 = 8000 -> Annualized taxable = 22000
        // Tax: 10000*0.05 (500) + 10000*0.10 (1000) + 2000*0.20 (400) = 1900 / 12 = 158.3333... -> 158.333
        // NetPay = 2500 - 100 - 158.333 - 50 = 2191.667
        Assert.Equal(2500.000m, result.GrossSalary);
        Assert.Equal(2000.000m, result.InsurableSalary);
        Assert.Equal(100.000m, result.EmployeeSscAmount);
        Assert.Equal(200.000m, result.EmployerSscAmount);
        Assert.Equal(22000.000m, result.AnnualizedTaxableIncome);
        Assert.Equal(158.333m, result.IncomeTaxAmount);
        Assert.Equal(50.000m, result.OtherDeductionsAmount);
        Assert.Equal(2191.667m, result.NetPay);
    }

    [Fact]
    public void CalculateEmployeeLineRejectsNegativeNetPay()
    {
        var rule = CreateSampleRule(employeeSscRate: 0.10m, employerSscRate: 0.10m, sscCeiling: null);
        var employee = new PayrollEmployeeCalculationInput(
            EmployeeId: 102,
            EmployeeCode: "EMP-002",
            FullNameEn: "Over Deducted",
            ExpenseAccountId: 5101,
            BaseSalary: 500m,
            HousingAllowance: 0m,
            TransportAllowance: 0m,
            OtherFixedAllowance: 0m,
            OtherDeductions: 460m,
            IsSocialSecurityEligible: true,
            IsIncomeTaxExempt: true,
            AnnualPersonalExemption: 0m);

        var ex = Assert.Throws<PayrollDomainException>(() => PayrollRules.CalculateEmployeeLine(employee, rule));
        Assert.Equal(PayrollRules.NegativeNetPayErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void CalculateEmployeeLineRejectsZeroGrossSalary()
    {
        var rule = CreateSampleRule();
        var employee = new PayrollEmployeeCalculationInput(
            EmployeeId: 103,
            EmployeeCode: "EMP-003",
            FullNameEn: "Zero Salary",
            ExpenseAccountId: 5101,
            BaseSalary: 0m,
            HousingAllowance: 0m,
            TransportAllowance: 0m,
            OtherFixedAllowance: 0m,
            OtherDeductions: 0m,
            IsSocialSecurityEligible: false,
            IsIncomeTaxExempt: true,
            AnnualPersonalExemption: 0m);

        var ex = Assert.Throws<PayrollDomainException>(() => PayrollRules.CalculateEmployeeLine(employee, rule));
        Assert.Equal(PayrollRules.InvalidSalaryErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildBalancedJournalLinesExemptEmployeeWithZeroDeductionsOmitsZeroLinesAndBalances()
    {
        var rule = CreateSampleRule();
        var employee = new PayrollEmployeeCalculationInput(
            EmployeeId: 104,
            EmployeeCode: "EMP-004",
            FullNameEn: "Exempt Contractor",
            ExpenseAccountId: 5101,
            BaseSalary: 1200m,
            HousingAllowance: 0m,
            TransportAllowance: 0m,
            OtherFixedAllowance: 0m,
            OtherDeductions: 0m,
            IsSocialSecurityEligible: false,
            IsIncomeTaxExempt: true,
            AnnualPersonalExemption: 0m);

        var line = PayrollRules.CalculateEmployeeLine(employee, rule);
        var journalLines = PayrollRules.BuildBalancedJournalLines([line], CreateAccountMap(), "PR-2026-01");

        Assert.Equal(2, journalLines.Length);
        Assert.All(journalLines, jl => Assert.True(jl.Debit > 0m || jl.Credit > 0m));

        var journalTotals = JournalRules.CalculateTotals(journalLines);
        Assert.True(journalTotals.IsBalanced);
        Assert.Equal(1200.000m, journalTotals.Debit);
        Assert.Equal(1200.000m, journalTotals.Credit);

        var validationErrors = JournalRules.ValidateForPosting(new JournalDraftDefinition(
            JournalType.PayrollRun,
            new DateOnly(2026, 1, 31),
            new DateOnly(2026, 1, 31),
            "PR-2026-01",
            "Monthly Payroll Run",
            journalLines));
        Assert.Empty(validationErrors);
    }

    [Fact]
    public void BuildBalancedJournalLinesMultiEmployeeRunSatisfiesDoubleEntryEquation()
    {
        var rule = CreateSampleRule(
            employeeSscRate: 0.05m,
            employerSscRate: 0.12m,
            sscCeiling: 3000m,
            standardAnnualExemption: 9000m);

        var dimDept1 = new DimensionAssignment(CostCenterId: 1, DepartmentId: 10, BranchId: 1, ProjectId: null, ProfitCenterId: null);
        var dimDept2 = new DimensionAssignment(CostCenterId: 2, DepartmentId: 20, BranchId: 1, ProjectId: null, ProfitCenterId: null);

        var emp1 = PayrollRules.CalculateEmployeeLine(
            new PayrollEmployeeCalculationInput(
                1, "EMP-1", "Employee One", 5101, 1500m, 200m, 100m, 0m, 25m, true, false, 0m, dimDept1),
            rule);

        var emp2 = PayrollRules.CalculateEmployeeLine(
            new PayrollEmployeeCalculationInput(
                2, "EMP-2", "Employee Two", 5101, 1000m, 0m, 0m, 0m, 0m, true, true, 0m, dimDept2),
            rule);

        var runTotals = PayrollRules.CalculateRunTotals([emp1, emp2]);
        Assert.Equal(2, runTotals.EmployeeCount);
        Assert.True(runTotals.IsBalanced);
        Assert.Equal(
            runTotals.TotalGrossSalary + runTotals.TotalEmployerSsc,
            runTotals.TotalNetPay + runTotals.TotalEmployeeSsc + runTotals.TotalEmployerSsc + runTotals.TotalIncomeTax + runTotals.TotalOtherDeductions);

        var journalLines = PayrollRules.BuildBalancedJournalLines([emp1, emp2], CreateAccountMap(), "PR-2026-02");
        var journalTotals = JournalRules.CalculateTotals(journalLines);

        Assert.True(journalTotals.IsBalanced);
        Assert.Equal(runTotals.TotalDebit, journalTotals.Debit);
        Assert.Equal(runTotals.TotalCredit, journalTotals.Credit);

        // Verify SSC payable credit equals Employee SSC + Employer SSC
        var sscPayableLine = Assert.Single(journalLines, l => l.AccountId == 2102);
        Assert.Equal(runTotals.TotalEmployeeSsc + runTotals.TotalEmployerSsc, sscPayableLine.Credit);
    }

    [Fact]
    public void MaskSensitiveIdentifierAndSha256HashMaskPiiDeterministically()
    {
        Assert.Equal("****2345", PayrollRules.MaskSensitiveIdentifier("9901012345"));
        Assert.Equal("****0302", PayrollRules.MaskSensitiveIdentifier("  JO94CBJO0010000000000131000302  "));
        Assert.Equal("****", PayrollRules.MaskSensitiveIdentifier("1234"));
        Assert.Equal("***", PayrollRules.MaskSensitiveIdentifier("123"));

        var hash1 = PayrollRules.ComputeSha256Hash("  ab-12345 ");
        var hash2 = PayrollRules.ComputeSha256Hash("AB-12345");
        Assert.Equal(32, hash1.Length);
        Assert.Equal(hash1, hash2);

        Assert.Throws<PayrollDomainException>(() => PayrollRules.MaskSensitiveIdentifier("   "));
        Assert.Throws<PayrollDomainException>(() => PayrollRules.ComputeSha256Hash(""));
    }
}
