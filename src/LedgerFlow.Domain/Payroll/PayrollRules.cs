using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Domain.Payroll;

public static class PayrollRules
{
    public const int MaximumReviewValidityDays = 366;
    public const int MaximumReferenceLength = 200;

    public const string InvalidInputErrorCode = "PAYROLL_INVALID_INPUT";
    public const string InvalidStatutoryRuleErrorCode = "PAYROLL_INVALID_STATUTORY_RULE";
    public const string RegimeActivationDeniedErrorCode = "PAYROLL_REGIME_ACTIVATION_DENIED";
    public const string InvalidSalaryErrorCode = "PAYROLL_INVALID_SALARY";
    public const string NegativeNetPayErrorCode = "PAYROLL_NEGATIVE_NET_PAY";
    public const string UnbalancedJournalErrorCode = "PAYROLL_UNBALANCED_JOURNAL";

    public static decimal RoundCurrency(decimal value) =>
        decimal.Round(value, JournalRules.CurrencyScale, MidpointRounding.ToEven);

    public static IReadOnlyList<string> ValidateStatutoryRule(
        PayrollStatutoryRuleDefinition rule,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        string authorityReference,
        DateOnly authorityVerifiedOn)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        if (effectiveFrom == default)
        {
            errors.Add("EffectiveFrom date is required.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
        {
            errors.Add("EffectiveTo date must not precede EffectiveFrom date.");
        }

        if (string.IsNullOrWhiteSpace(authorityReference) ||
            authorityReference.Trim().Length > MaximumReferenceLength)
        {
            errors.Add($"AuthorityReference is required and must not exceed {MaximumReferenceLength} characters.");
        }

        if (authorityVerifiedOn == default)
        {
            errors.Add("AuthorityVerifiedOn date is required.");
        }

        if (rule.EmployeeSscRate < 0m || rule.EmployeeSscRate > 1m)
        {
            errors.Add("EmployeeSscRate must be between 0 and 1 inclusive.");
        }

        if (rule.EmployerSscRate < 0m || rule.EmployerSscRate > 1m)
        {
            errors.Add("EmployerSscRate must be between 0 and 1 inclusive.");
        }

        if (rule.SscMonthlySalaryCeiling is < 0m)
        {
            errors.Add("SscMonthlySalaryCeiling cannot be negative.");
        }

        if (rule.StandardAnnualExemption < 0m)
        {
            errors.Add("StandardAnnualExemption cannot be negative.");
        }

        if (rule.TaxBrackets is null)
        {
            errors.Add("TaxBrackets collection is required.");
            return errors;
        }

        if (rule.TaxBrackets.Count > 0)
        {
            var seenOrders = new HashSet<int>();
            foreach (var bracket in rule.TaxBrackets)
            {
                if (bracket.BracketOrder < 1)
                {
                    errors.Add("Tax bracket order must be at least 1.");
                }
                else if (!seenOrders.Add(bracket.BracketOrder))
                {
                    errors.Add($"Duplicate tax bracket order {bracket.BracketOrder} detected.");
                }
            }

            var ordered = rule.TaxBrackets
                .OrderBy(bracket => bracket.BracketOrder)
                .ToArray();

            if (ordered[0].AnnualLowerBound != 0m)
            {
                errors.Add("The first tax bracket must start at an AnnualLowerBound of 0.");
            }

            for (var i = 0; i < ordered.Length; i++)
            {
                var current = ordered[i];
                var isLast = i == ordered.Length - 1;

                if (current.AnnualLowerBound < 0m)
                {
                    errors.Add($"Tax bracket {current.BracketOrder} AnnualLowerBound cannot be negative.");
                }

                if (current.MarginalRate < 0m || current.MarginalRate > 1m)
                {
                    errors.Add($"Tax bracket {current.BracketOrder} MarginalRate must be between 0 and 1 inclusive.");
                }

                if (current.AnnualUpperBound.HasValue && current.AnnualUpperBound.Value <= current.AnnualLowerBound)
                {
                    errors.Add($"Tax bracket {current.BracketOrder} AnnualUpperBound must exceed AnnualLowerBound.");
                }

                if (!isLast && !current.AnnualUpperBound.HasValue)
                {
                    errors.Add($"Non-final tax bracket {current.BracketOrder} must specify an AnnualUpperBound.");
                }

                if (i > 0)
                {
                    var previous = ordered[i - 1];
                    if (current.MarginalRate < previous.MarginalRate)
                    {
                        errors.Add($"Tax bracket {current.BracketOrder} MarginalRate must be monotonically non-decreasing.");
                    }

                    if (previous.AnnualUpperBound.HasValue &&
                        current.AnnualLowerBound != previous.AnnualUpperBound.Value)
                    {
                        errors.Add($"Tax bracket {current.BracketOrder} AnnualLowerBound must equal the previous bracket AnnualUpperBound for strict contiguity.");
                    }
                }
            }
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateRegimeActivation(
        PayrollRegimeActivationPolicyInput input,
        DateOnly evaluationDate)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errors = new List<string>();

        if (!Enum.IsDefined(input.ActivationState))
        {
            errors.Add("ActivationState is invalid.");
        }
        else if (input.ActivationState != PayrollActivationState.Active)
        {
            errors.Add("Payroll regime activation must be in Active state before execution.");
        }

        ValidateRequiredReference(input.AuthorityReference, "AuthorityReference", errors);
        ValidateRequiredReference(input.ProfessionalReviewReference, "ProfessionalReviewReference", errors);
        ValidateRequiredReference(input.ReviewedBy, "ReviewedBy", errors);
        ValidateRequiredReference(input.PrivacyAssessmentReference, "PrivacyAssessmentReference", errors);

        if (input.AuthorityVerifiedOn == default || input.ReviewValidUntil == default)
        {
            errors.Add("AuthorityVerifiedOn and ReviewValidUntil dates are required.");
            return errors;
        }

        if (input.ReviewValidUntil < input.AuthorityVerifiedOn)
        {
            errors.Add("ReviewValidUntil must not precede AuthorityVerifiedOn.");
        }
        else if (input.ReviewValidUntil > input.AuthorityVerifiedOn.AddDays(MaximumReviewValidityDays))
        {
            errors.Add($"ReviewValidUntil must not exceed {MaximumReviewValidityDays} days from AuthorityVerifiedOn.");
        }

        if (evaluationDate == default)
        {
            errors.Add("Evaluation date is required.");
        }
        else if (evaluationDate < input.AuthorityVerifiedOn)
        {
            errors.Add("Evaluation date precedes AuthorityVerifiedOn.");
        }
        else if (evaluationDate > input.ReviewValidUntil)
        {
            errors.Add("Payroll regime activation professional review has expired.");
        }

        return errors;
    }

    public static PayrollLineCalculationResult CalculateEmployeeLine(
        PayrollEmployeeCalculationInput employee,
        PayrollStatutoryRuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(rule);

        if (employee.EmployeeId <= 0)
        {
            throw new PayrollDomainException(InvalidInputErrorCode, "EmployeeId must be positive.");
        }

        if (employee.ExpenseAccountId <= 0)
        {
            throw new PayrollDomainException(InvalidInputErrorCode, "ExpenseAccountId must be positive.");
        }

        if (employee.BaseSalary < 0m ||
            employee.HousingAllowance < 0m ||
            employee.TransportAllowance < 0m ||
            employee.OtherFixedAllowance < 0m ||
            employee.OtherDeductions < 0m ||
            employee.AnnualPersonalExemption < 0m)
        {
            throw new PayrollDomainException(
                InvalidSalaryErrorCode,
                "Employee salary components, deductions, and exemptions cannot be negative.");
        }

        if (rule.EmployeeSscRate < 0m || rule.EmployeeSscRate > 1m ||
            rule.EmployerSscRate < 0m || rule.EmployerSscRate > 1m ||
            rule.SscMonthlySalaryCeiling is < 0m ||
            rule.StandardAnnualExemption < 0m)
        {
            throw new PayrollDomainException(
                InvalidStatutoryRuleErrorCode,
                "Statutory rule contains out-of-range rates, ceiling, or exemption.");
        }

        var baseSalary = RoundCurrency(employee.BaseSalary);
        var housingAllowance = RoundCurrency(employee.HousingAllowance);
        var transportAllowance = RoundCurrency(employee.TransportAllowance);
        var otherFixedAllowance = RoundCurrency(employee.OtherFixedAllowance);
        var grossSalary = RoundCurrency(baseSalary + housingAllowance + transportAllowance + otherFixedAllowance);

        if (grossSalary <= 0m)
        {
            throw new PayrollDomainException(
                InvalidSalaryErrorCode,
                $"Employee '{employee.EmployeeCode}' must have a strictly positive gross salary.");
        }

        decimal insurableSalary;
        decimal employeeSsc;
        decimal employerSsc;
        if (employee.IsSocialSecurityEligible)
        {
            insurableSalary = rule.SscMonthlySalaryCeiling.HasValue
                ? Math.Min(grossSalary, RoundCurrency(rule.SscMonthlySalaryCeiling.Value))
                : grossSalary;
            employeeSsc = RoundCurrency(insurableSalary * rule.EmployeeSscRate);
            employerSsc = RoundCurrency(insurableSalary * rule.EmployerSscRate);
        }
        else
        {
            insurableSalary = 0m;
            employeeSsc = 0m;
            employerSsc = 0m;
        }

        decimal annualizedTaxableIncome;
        decimal incomeTax;
        if (employee.IsIncomeTaxExempt || rule.TaxBrackets is null || rule.TaxBrackets.Count == 0)
        {
            annualizedTaxableIncome = 0m;
            incomeTax = 0m;
        }
        else
        {
            var annualGross = grossSalary * 12m;
            var totalAnnualExemption = rule.StandardAnnualExemption + employee.AnnualPersonalExemption;
            annualizedTaxableIncome = Math.Max(0m, RoundCurrency(annualGross - totalAnnualExemption));

            var annualTax = 0m;
            foreach (var bracket in rule.TaxBrackets.OrderBy(b => b.BracketOrder))
            {
                if (annualizedTaxableIncome <= bracket.AnnualLowerBound)
                {
                    break;
                }

                var upper = bracket.AnnualUpperBound.HasValue
                    ? Math.Min(annualizedTaxableIncome, bracket.AnnualUpperBound.Value)
                    : annualizedTaxableIncome;
                var taxableSlice = upper - bracket.AnnualLowerBound;
                if (taxableSlice > 0m)
                {
                    annualTax += taxableSlice * bracket.MarginalRate;
                }
            }

            incomeTax = RoundCurrency(annualTax / 12m);
        }

        var otherDeductions = RoundCurrency(employee.OtherDeductions);
        var netPay = RoundCurrency(grossSalary - employeeSsc - incomeTax - otherDeductions);

        if (netPay < 0m)
        {
            throw new PayrollDomainException(
                NegativeNetPayErrorCode,
                $"Calculated net pay for employee '{employee.EmployeeCode}' cannot be negative ({netPay}).");
        }

        return new PayrollLineCalculationResult(
            EmployeeId: employee.EmployeeId,
            EmployeeCode: employee.EmployeeCode,
            ExpenseAccountId: employee.ExpenseAccountId,
            Dimensions: employee.Dimensions,
            BaseSalary: baseSalary,
            HousingAllowance: housingAllowance,
            TransportAllowance: transportAllowance,
            OtherFixedAllowance: otherFixedAllowance,
            GrossSalary: grossSalary,
            InsurableSalary: insurableSalary,
            EmployeeSscAmount: employeeSsc,
            EmployerSscAmount: employerSsc,
            AnnualizedTaxableIncome: annualizedTaxableIncome,
            IncomeTaxAmount: incomeTax,
            OtherDeductionsAmount: otherDeductions,
            NetPay: netPay);
    }

    public static PayrollRunTotals CalculateRunTotals(IReadOnlyList<PayrollLineCalculationResult> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var totalGross = 0m;
        var totalEmployeeSsc = 0m;
        var totalEmployerSsc = 0m;
        var totalIncomeTax = 0m;
        var totalOtherDeductions = 0m;
        var totalNetPay = 0m;

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            totalGross = RoundCurrency(totalGross + line.GrossSalary);
            totalEmployeeSsc = RoundCurrency(totalEmployeeSsc + line.EmployeeSscAmount);
            totalEmployerSsc = RoundCurrency(totalEmployerSsc + line.EmployerSscAmount);
            totalIncomeTax = RoundCurrency(totalIncomeTax + line.IncomeTaxAmount);
            totalOtherDeductions = RoundCurrency(totalOtherDeductions + line.OtherDeductionsAmount);
            totalNetPay = RoundCurrency(totalNetPay + line.NetPay);
        }

        return new PayrollRunTotals(
            EmployeeCount: lines.Count,
            TotalGrossSalary: totalGross,
            TotalEmployeeSsc: totalEmployeeSsc,
            TotalEmployerSsc: totalEmployerSsc,
            TotalIncomeTax: totalIncomeTax,
            TotalOtherDeductions: totalOtherDeductions,
            TotalNetPay: totalNetPay);
    }

    public static JournalLineDefinition[] BuildBalancedJournalLines(
        IReadOnlyList<PayrollLineCalculationResult> lines,
        PayrollJournalAccountMap accounts,
        string runNo)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(accounts);

        if (lines.Count == 0)
        {
            throw new PayrollDomainException(
                InvalidInputErrorCode,
                "Payroll journal composition requires at least one calculated payroll line.");
        }

        if (string.IsNullOrWhiteSpace(runNo))
        {
            throw new PayrollDomainException(InvalidInputErrorCode, "Payroll run number is required.");
        }

        if (accounts.EmployerSscExpenseAccountId <= 0 ||
            accounts.NetPayrollPayableAccountId <= 0 ||
            accounts.SscPayableAccountId <= 0 ||
            accounts.IncomeTaxPayableAccountId <= 0 ||
            accounts.OtherDeductionsPayableAccountId <= 0)
        {
            throw new PayrollDomainException(
                InvalidInputErrorCode,
                "All payroll journal mapping accounts must have positive identifiers.");
        }

        var normalizedRunNo = runNo.Trim();
        var expenseBuckets = new Dictionary<
            (long AccountId, long? BranchId, long? DepartmentId, long? CostCenterId, long? ProjectId, long? ProfitCenterId),
            (DimensionAssignment? Dimensions, decimal GrossAmount)>();

        var totalEmployeeSsc = 0m;
        var totalEmployerSsc = 0m;
        var totalIncomeTax = 0m;
        var totalOtherDeductions = 0m;
        var totalNetPay = 0m;

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.ExpenseAccountId <= 0)
            {
                throw new PayrollDomainException(InvalidInputErrorCode, "Payroll line ExpenseAccountId must be positive.");
            }

            var dims = line.Dimensions;
            var key = (
                line.ExpenseAccountId,
                dims?.BranchId,
                dims?.DepartmentId,
                dims?.CostCenterId,
                dims?.ProjectId,
                dims?.ProfitCenterId);

            if (expenseBuckets.TryGetValue(key, out var existing))
            {
                expenseBuckets[key] = (
                    existing.Dimensions,
                    RoundCurrency(existing.GrossAmount + line.GrossSalary));
            }
            else
            {
                expenseBuckets[key] = (dims, RoundCurrency(line.GrossSalary));
            }

            totalEmployeeSsc = RoundCurrency(totalEmployeeSsc + line.EmployeeSscAmount);
            totalEmployerSsc = RoundCurrency(totalEmployerSsc + line.EmployerSscAmount);
            totalIncomeTax = RoundCurrency(totalIncomeTax + line.IncomeTaxAmount);
            totalOtherDeductions = RoundCurrency(totalOtherDeductions + line.OtherDeductionsAmount);
            totalNetPay = RoundCurrency(totalNetPay + line.NetPay);
        }

        var journalLines = new List<JournalLineDefinition>();
        var lineNo = 1;

        var orderedExpenses = expenseBuckets
            .OrderBy(kvp => kvp.Key.AccountId)
            .ThenBy(kvp => kvp.Key.BranchId)
            .ThenBy(kvp => kvp.Key.DepartmentId)
            .ThenBy(kvp => kvp.Key.CostCenterId)
            .ThenBy(kvp => kvp.Key.ProjectId)
            .ThenBy(kvp => kvp.Key.ProfitCenterId);

        foreach (var kvp in orderedExpenses)
        {
            var amount = RoundCurrency(kvp.Value.GrossAmount);
            if (amount > 0m)
            {
                journalLines.Add(new JournalLineDefinition(
                    LineNo: lineNo++,
                    AccountId: kvp.Key.AccountId,
                    PartyId: null,
                    Debit: amount,
                    Credit: 0m,
                    Description: $"Payroll gross salary expense ({normalizedRunNo})",
                    ReferenceNo: normalizedRunNo,
                    Dimensions: kvp.Value.Dimensions));
            }
        }

        if (totalEmployerSsc > 0m)
        {
            journalLines.Add(new JournalLineDefinition(
                LineNo: lineNo++,
                AccountId: accounts.EmployerSscExpenseAccountId,
                PartyId: null,
                Debit: totalEmployerSsc,
                Credit: 0m,
                Description: $"Employer social security expense ({normalizedRunNo})",
                ReferenceNo: normalizedRunNo));
        }

        if (totalNetPay > 0m)
        {
            journalLines.Add(new JournalLineDefinition(
                LineNo: lineNo++,
                AccountId: accounts.NetPayrollPayableAccountId,
                PartyId: null,
                Debit: 0m,
                Credit: totalNetPay,
                Description: $"Net payroll payable ({normalizedRunNo})",
                ReferenceNo: normalizedRunNo));
        }

        var totalSscPayable = RoundCurrency(totalEmployeeSsc + totalEmployerSsc);
        if (totalSscPayable > 0m)
        {
            journalLines.Add(new JournalLineDefinition(
                LineNo: lineNo++,
                AccountId: accounts.SscPayableAccountId,
                PartyId: null,
                Debit: 0m,
                Credit: totalSscPayable,
                Description: $"Social security payable ({normalizedRunNo})",
                ReferenceNo: normalizedRunNo));
        }

        if (totalIncomeTax > 0m)
        {
            journalLines.Add(new JournalLineDefinition(
                LineNo: lineNo++,
                AccountId: accounts.IncomeTaxPayableAccountId,
                PartyId: null,
                Debit: 0m,
                Credit: totalIncomeTax,
                Description: $"Payroll income tax withholding payable ({normalizedRunNo})",
                ReferenceNo: normalizedRunNo));
        }

        if (totalOtherDeductions > 0m)
        {
            journalLines.Add(new JournalLineDefinition(
                LineNo: lineNo++,
                AccountId: accounts.OtherDeductionsPayableAccountId,
                PartyId: null,
                Debit: 0m,
                Credit: totalOtherDeductions,
                Description: $"Other payroll deductions payable ({normalizedRunNo})",
                ReferenceNo: normalizedRunNo));
        }

        var totals = JournalRules.CalculateTotals(journalLines);
        if (journalLines.Count < 2 || totals.Debit <= 0m || !totals.IsBalanced)
        {
            throw new PayrollDomainException(
                UnbalancedJournalErrorCode,
                $"Payroll journal for run '{normalizedRunNo}' is invalid or unbalanced (Debit={totals.Debit}, Credit={totals.Credit}, Lines={journalLines.Count}).");
        }

        return journalLines.ToArray();
    }

    public static string MaskSensitiveIdentifier(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            throw new PayrollDomainException(
                InvalidInputErrorCode,
                "Sensitive identifier value is required for masking.");
        }

        var trimmed = rawValue.Trim();
        if (trimmed.Length <= 4)
        {
            return new string('*', trimmed.Length);
        }

        return "****" + trimmed[^4..];
    }

    public static byte[] ComputeSha256Hash(string normalizedValue)
    {
        if (string.IsNullOrWhiteSpace(normalizedValue))
        {
            throw new PayrollDomainException(
                InvalidInputErrorCode,
                "Value is required to compute SHA-256 hash.");
        }

        var canonical = normalizedValue.Trim().ToUpperInvariant();
        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }

    private static void ValidateRequiredReference(
        string? value,
        string fieldName,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > MaximumReferenceLength)
        {
            errors.Add($"{fieldName} is required and must not exceed {MaximumReferenceLength} characters.");
        }
    }
}
