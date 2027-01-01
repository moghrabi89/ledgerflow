using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Payroll;

namespace LedgerFlow.Application.Payroll;

public sealed class PayrollService(
    IPayrollStore store,
    WorkflowApprovalGate? workflowApprovalGate = null) : IPayrollService
{
    public const string PostRunWorkflowPolicyKey = "payroll-run-post";
    public const string PostRunWorkflowSubjectType = "PayrollRun";

    private readonly IPayrollStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;

    public static WorkflowPayloadBinding BuildPostRunApprovalWorkflowBinding(
        PayrollRunSummarySnapshot run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return WorkflowPayloadBindingFactory.Create(
            run.RowVersion,
            [
                run.Id.ToString(CultureInfo.InvariantCulture),
                run.RunNo.Trim(),
                run.FiscalYearId.ToString(CultureInfo.InvariantCulture),
                run.AccountingPeriodId.ToString(CultureInfo.InvariantCulture),
                run.RunKind.ToString(),
                run.PayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                run.RuleVersionId.ToString(CultureInfo.InvariantCulture),
                run.ActivationId.ToString(CultureInfo.InvariantCulture),
                run.EmployeeCount.ToString(CultureInfo.InvariantCulture),
                run.TotalGrossSalary.ToString("0.000", CultureInfo.InvariantCulture),
                run.TotalEmployeeSsc.ToString("0.000", CultureInfo.InvariantCulture),
                run.TotalEmployerSsc.ToString("0.000", CultureInfo.InvariantCulture),
                run.TotalIncomeTax.ToString("0.000", CultureInfo.InvariantCulture),
                run.TotalOtherDeductions.ToString("0.000", CultureInfo.InvariantCulture),
                run.TotalNetPay.ToString("0.000", CultureInfo.InvariantCulture)
            ]);
    }

    public async Task<PayrollResult<IReadOnlyList<PayrollEmployeeSnapshot>>> ListEmployeesAsync(
        PayrollActor actor,
        PayrollEmployeeStatus? status,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<IReadOnlyList<PayrollEmployeeSnapshot>>();
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            return Invalid<IReadOnlyList<PayrollEmployeeSnapshot>>(
                PayrollIssueCodes.ValidationFailed,
                "Employee status filter is invalid.");
        }

        var employees = await _store.ListEmployeesAsync(actor.CompanyId, status, cancellationToken);
        return Success(employees);
    }

    public async Task<PayrollResult<PayrollEmployeeSnapshot>> CreateEmployeeAsync(
        PayrollActor actor,
        CreatePayrollEmployeeCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollEmployeesManage))
        {
            return Forbidden<PayrollEmployeeSnapshot>();
        }

        var issues = ValidateCreateEmployee(command);
        if (issues.Count > 0)
        {
            return Invalid<PayrollEmployeeSnapshot>(issues);
        }

        string nationalIdMasked;
        byte[] nationalIdHash;
        string? ibanMasked = null;
        try
        {
            nationalIdMasked = PayrollRules.MaskSensitiveIdentifier(command.NationalId);
            nationalIdHash = PayrollRules.ComputeSha256Hash(command.NationalId);
            if (!string.IsNullOrWhiteSpace(command.Iban))
            {
                ibanMasked = PayrollRules.MaskSensitiveIdentifier(command.Iban);
            }
        }
        catch (PayrollDomainException ex)
        {
            return Invalid<PayrollEmployeeSnapshot>(ex.ErrorCode, ex.Message);
        }

        return await _store.CreateEmployeeAsync(
            actor,
            command,
            nationalIdMasked,
            nationalIdHash,
            ibanMasked,
            cancellationToken);
    }

    public async Task<PayrollResult<PayrollEmployeeSnapshot>> UpdateEmployeeAsync(
        PayrollActor actor,
        long employeeId,
        UpdatePayrollEmployeeCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollEmployeesManage))
        {
            return Forbidden<PayrollEmployeeSnapshot>();
        }

        if (employeeId < 1)
        {
            return Invalid<PayrollEmployeeSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "EmployeeId must be positive.");
        }

        var issues = ValidateUpdateEmployee(command);
        if (issues.Count > 0)
        {
            return Invalid<PayrollEmployeeSnapshot>(issues);
        }

        string? ibanMasked = null;
        if (!string.IsNullOrWhiteSpace(command.Iban))
        {
            try
            {
                ibanMasked = PayrollRules.MaskSensitiveIdentifier(command.Iban);
            }
            catch (PayrollDomainException ex)
            {
                return Invalid<PayrollEmployeeSnapshot>(ex.ErrorCode, ex.Message);
            }
        }

        return await _store.UpdateEmployeeAsync(
            actor,
            employeeId,
            command,
            ibanMasked,
            cancellationToken);
    }

    public async Task<PayrollResult<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>>> ListStatutoryRuleVersionsAsync(
        PayrollActor actor,
        string? ruleCode,
        PayrollStatutoryRuleStatus? status,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>>();
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            return Invalid<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>>(
                PayrollIssueCodes.ValidationFailed,
                "Statutory rule status filter is invalid.");
        }

        var rules = await _store.ListStatutoryRuleVersionsAsync(
            actor.CompanyId,
            ruleCode,
            status,
            cancellationToken);
        return Success(rules);
    }

    public async Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> CreateStatutoryRuleVersionAsync(
        PayrollActor actor,
        CreatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollRulesManage))
        {
            return Forbidden<PayrollStatutoryRuleVersionSnapshot>();
        }

        var issues = new List<PayrollIssue>();
        if (string.IsNullOrWhiteSpace(command.RuleCode) || command.RuleCode.Trim().Length > 64)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "RuleCode is required and must not exceed 64 characters."));
        }

        if (command.Notes is not null && command.Notes.Trim().Length > 1000)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "Notes must not exceed 1000 characters."));
        }

        var definition = new PayrollStatutoryRuleDefinition(
            command.EmployeeSscRate,
            command.EmployerSscRate,
            command.SscMonthlySalaryCeiling,
            command.StandardAnnualExemption,
            command.TaxBrackets ?? []);

        var domainErrors = PayrollRules.ValidateStatutoryRule(
            definition,
            command.EffectiveFrom,
            command.EffectiveTo,
            command.AuthorityReference,
            command.AuthorityVerifiedOn);

        foreach (var error in domainErrors)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.StatutoryRuleInvalid, error));
        }

        if (issues.Count > 0)
        {
            return Invalid<PayrollStatutoryRuleVersionSnapshot>(issues);
        }

        return await _store.CreateStatutoryRuleVersionAsync(actor, command, cancellationToken);
    }

    public async Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> ActivateStatutoryRuleVersionAsync(
        PayrollActor actor,
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollRulesManage))
        {
            return Forbidden<PayrollStatutoryRuleVersionSnapshot>();
        }

        if (ruleVersionId < 1)
        {
            return Invalid<PayrollStatutoryRuleVersionSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "RuleVersionId must be positive.");
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            return Invalid<PayrollStatutoryRuleVersionSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ExpectedRowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return await _store.ActivateStatutoryRuleVersionAsync(
            actor,
            ruleVersionId,
            command,
            cancellationToken);
    }

    public async Task<PayrollResult<IReadOnlyList<PayrollRegimeActivationSnapshot>>> ListRegimeActivationsAsync(
        PayrollActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<IReadOnlyList<PayrollRegimeActivationSnapshot>>();
        }

        var activations = await _store.ListRegimeActivationsAsync(actor.CompanyId, cancellationToken);
        return Success(activations);
    }

    public async Task<PayrollResult<PayrollRegimeActivationSnapshot>> RecordRegimeActivationAsync(
        PayrollActor actor,
        RecordPayrollRegimeActivationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollActivationManage))
        {
            return Forbidden<PayrollRegimeActivationSnapshot>();
        }

        var issues = new List<PayrollIssue>();
        if (!Enum.IsDefined(command.ActivationState) ||
            command.ActivationState == PayrollActivationState.Revoked)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "ActivationState must be PendingReview or Active when recording an activation."));
        }

        if (command.Notes is not null && command.Notes.Trim().Length > 1000)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "Notes must not exceed 1000 characters."));
        }

        if (command.ActivationState == PayrollActivationState.Active)
        {
            var policyInput = new PayrollRegimeActivationPolicyInput(
                command.ActivationState,
                command.AuthorityReference,
                command.AuthorityVerifiedOn,
                command.ProfessionalReviewReference,
                command.ReviewedBy,
                command.PrivacyAssessmentReference,
                command.ReviewValidUntil);

            var evaluationDate = DateOnly.FromDateTime(actor.OccurredAtUtc.UtcDateTime);
            var activationErrors = PayrollRules.ValidateRegimeActivation(policyInput, evaluationDate);
            foreach (var error in activationErrors)
            {
                issues.Add(new PayrollIssue(PayrollIssueCodes.ActivationRequired, error));
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(command.AuthorityReference) ||
                string.IsNullOrWhiteSpace(command.ProfessionalReviewReference) ||
                string.IsNullOrWhiteSpace(command.ReviewedBy) ||
                string.IsNullOrWhiteSpace(command.PrivacyAssessmentReference) ||
                command.AuthorityVerifiedOn == default ||
                command.ReviewValidUntil == default ||
                command.ReviewValidUntil < command.AuthorityVerifiedOn)
            {
                issues.Add(new PayrollIssue(
                    PayrollIssueCodes.ValidationFailed,
                    "All regime activation governance references and valid review dates are required."));
            }
        }

        if (issues.Count > 0)
        {
            return Invalid<PayrollRegimeActivationSnapshot>(issues);
        }

        return await _store.RecordRegimeActivationAsync(actor, command, cancellationToken);
    }

    public async Task<PayrollResult<PayrollRegimeActivationSnapshot>> RevokeRegimeActivationAsync(
        PayrollActor actor,
        long activationId,
        RevokePayrollRegimeActivationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollActivationManage))
        {
            return Forbidden<PayrollRegimeActivationSnapshot>();
        }

        if (activationId < 1)
        {
            return Invalid<PayrollRegimeActivationSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ActivationId must be positive.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
        {
            return Invalid<PayrollRegimeActivationSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "Revocation reason is required and must not exceed 500 characters.");
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            return Invalid<PayrollRegimeActivationSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ExpectedRowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return await _store.RevokeRegimeActivationAsync(actor, activationId, command, cancellationToken);
    }

    public async Task<PayrollResult<IReadOnlyList<PayrollRunSummarySnapshot>>> ListRunsAsync(
        PayrollActor actor,
        long? fiscalYearId,
        PayrollRunStatus? status,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<IReadOnlyList<PayrollRunSummarySnapshot>>();
        }

        if (fiscalYearId.HasValue && fiscalYearId.Value < 1)
        {
            return Invalid<IReadOnlyList<PayrollRunSummarySnapshot>>(
                PayrollIssueCodes.ValidationFailed,
                "FiscalYearId must be positive.");
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            return Invalid<IReadOnlyList<PayrollRunSummarySnapshot>>(
                PayrollIssueCodes.ValidationFailed,
                "Payroll run status filter is invalid.");
        }

        var runs = await _store.ListRunsAsync(actor.CompanyId, fiscalYearId, status, cancellationToken);
        return Success(runs);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> GetRunAsync(
        PayrollActor actor,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<PayrollRunDetailSnapshot>();
        }

        if (payrollRunId < 1)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "PayrollRunId must be positive.");
        }

        var run = await _store.GetRunAsync(actor.CompanyId, payrollRunId, cancellationToken);
        return run is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(run);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
        PayrollActor actor,
        CreateAndCalculatePayrollRunCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollRunsManage))
        {
            return Forbidden<PayrollRunDetailSnapshot>();
        }

        var basicIssues = ValidateCreateRunCommand(command);
        if (basicIssues.Count > 0)
        {
            return Invalid<PayrollRunDetailSnapshot>(basicIssues);
        }

        var activationCheck = await ValidateActiveRegimeAsync(
            actor.CompanyId,
            command.PayDate,
            cancellationToken);
        if (activationCheck.Failure is not null || activationCheck.Activation is null)
        {
            return activationCheck.Failure!;
        }

        var rule = command.RuleVersionId.HasValue
            ? await _store.GetStatutoryRuleVersionAsync(
                actor.CompanyId,
                command.RuleVersionId.Value,
                cancellationToken)
            : await _store.GetActiveStatutoryRuleVersionForDateAsync(
                actor.CompanyId,
                command.PayDate,
                cancellationToken);

        if (rule is null)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.StatutoryRuleRequired,
                "An active payroll statutory rule version effective on the pay date is required.");
        }

        if (rule.Status != PayrollStatutoryRuleStatus.Active ||
            command.PayDate < rule.EffectiveFrom ||
            (rule.EffectiveTo.HasValue && command.PayDate > rule.EffectiveTo.Value))
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.StatutoryRuleInvalid,
                "The selected statutory rule version is not active or does not cover the pay date.");
        }

        var allActiveEmployees = await _store.ListEmployeesAsync(
            actor.CompanyId,
            PayrollEmployeeStatus.Active,
            cancellationToken);

        PayrollEmployeeSnapshot[] selectedEmployees;
        if (command.EmployeeIds is { Count: > 0 })
        {
            var requestedIds = command.EmployeeIds.Distinct().ToHashSet();
            selectedEmployees = allActiveEmployees
                .Where(e => requestedIds.Contains(e.Id))
                .OrderBy(e => e.EmployeeCode, StringComparer.Ordinal)
                .ToArray();

            if (selectedEmployees.Length != requestedIds.Count)
            {
                return Invalid<PayrollRunDetailSnapshot>(
                    PayrollIssueCodes.ValidationFailed,
                    "One or more requested EmployeeIds were not found or are not Active.");
            }
        }
        else
        {
            selectedEmployees = allActiveEmployees
                .Where(e => e.HireDate <= command.PayDate && (!e.TerminationDate.HasValue || e.TerminationDate.Value >= command.PayDate))
                .OrderBy(e => e.EmployeeCode, StringComparer.Ordinal)
                .ToArray();
        }

        if (selectedEmployees.Length == 0)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.NoActiveEmployees,
                "No eligible active employees were found for the payroll run.");
        }

        var adjustmentsByEmployee = new Dictionary<long, decimal>();
        if (command.Adjustments is { Count: > 0 })
        {
            foreach (var adj in command.Adjustments)
            {
                if (adj.EmployeeId < 1 || adj.OtherDeductions < 0m)
                {
                    return Invalid<PayrollRunDetailSnapshot>(
                        PayrollIssueCodes.ValidationFailed,
                        "Employee adjustment must have a positive EmployeeId and non-negative OtherDeductions.");
                }

                if (!adjustmentsByEmployee.TryAdd(adj.EmployeeId, adj.OtherDeductions))
                {
                    return Invalid<PayrollRunDetailSnapshot>(
                        PayrollIssueCodes.ValidationFailed,
                        $"Duplicate adjustment provided for EmployeeId {adj.EmployeeId}.");
                }
            }
        }

        var ruleDefinition = new PayrollStatutoryRuleDefinition(
            rule.EmployeeSscRate,
            rule.EmployerSscRate,
            rule.SscMonthlySalaryCeiling,
            rule.StandardAnnualExemption,
            rule.TaxBrackets);

        var calculatedLines = new List<PayrollLineCalculationResult>(selectedEmployees.Length);
        try
        {
            foreach (var employee in selectedEmployees)
            {
                var otherDeductions = adjustmentsByEmployee.GetValueOrDefault(employee.Id, 0m);
                var calcInput = new PayrollEmployeeCalculationInput(
                    EmployeeId: employee.Id,
                    EmployeeCode: employee.EmployeeCode,
                    FullNameEn: employee.FullNameEn,
                    ExpenseAccountId: employee.ExpenseAccountId,
                    BaseSalary: employee.BaseSalary,
                    HousingAllowance: employee.HousingAllowance,
                    TransportAllowance: employee.TransportAllowance,
                    OtherFixedAllowance: employee.OtherFixedAllowance,
                    OtherDeductions: otherDeductions,
                    IsSocialSecurityEligible: employee.IsSocialSecurityEligible,
                    IsIncomeTaxExempt: employee.IsIncomeTaxExempt,
                    AnnualPersonalExemption: employee.AnnualPersonalExemption,
                    Dimensions: employee.Dimensions);

                calculatedLines.Add(PayrollRules.CalculateEmployeeLine(calcInput, ruleDefinition));
            }

            var totals = PayrollRules.CalculateRunTotals(calculatedLines);
            if (!totals.IsBalanced)
            {
                return Invalid<PayrollRunDetailSnapshot>(
                    PayrollIssueCodes.UnbalancedJournal,
                    "Calculated payroll run totals are not balanced.");
            }

            // Pre-validate balanced journal composition before persistence.
            _ = PayrollRules.BuildBalancedJournalLines(calculatedLines, command.Accounts, "PREVIEW");

            return await _store.CreateAndCalculateRunAsync(
                actor,
                command,
                rule.Id,
                activationCheck.Activation.Id,
                calculatedLines,
                totals,
                cancellationToken);
        }
        catch (PayrollDomainException ex)
        {
            var code = ex.ErrorCode switch
            {
                PayrollRules.NegativeNetPayErrorCode => PayrollIssueCodes.NegativeNetPay,
                PayrollRules.UnbalancedJournalErrorCode => PayrollIssueCodes.UnbalancedJournal,
                _ => ex.ErrorCode
            };
            return Invalid<PayrollRunDetailSnapshot>(code, ex.Message);
        }
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
        PayrollActor actor,
        long payrollRunId,
        PostPayrollRunCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollRunsPost))
        {
            return Forbidden<PayrollRunDetailSnapshot>();
        }

        if (payrollRunId < 1)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "PayrollRunId must be positive.");
        }

        if (command.CommandId == Guid.Empty)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "CommandId is required.");
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ExpectedRowVersion must be an 8-byte SQL Server rowversion token.");
        }

        var existing = await _store.GetRunAsync(actor.CompanyId, payrollRunId, cancellationToken);
        if (existing is null)
        {
            return NotFound<PayrollRunDetailSnapshot>();
        }

        if (existing.Summary.Status is PayrollRunStatus.Posted or PayrollRunStatus.Reversed)
        {
            // Delegate to store so idempotent replay with same CommandId succeeds cleanly.
            return await _store.PostRunAsync(
                actor,
                payrollRunId,
                command,
                command.WorkflowApprovalRequestId,
                cancellationToken);
        }

        var activationCheck = await ValidateActiveRegimeAsync(
            actor.CompanyId,
            existing.Summary.PayDate,
            cancellationToken);
        if (activationCheck.Failure is not null)
        {
            return activationCheck.Failure;
        }

        long? resolvedWorkflowApprovalId = command.WorkflowApprovalRequestId;
        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                PostRunWorkflowPolicyKey,
                actor.OccurredAtUtc.UtcDateTime,
                cancellationToken);

            var binding = BuildPostRunApprovalWorkflowBinding(existing.Summary);
            var gateResult = await _workflowApprovalGate.CheckAsync(
                actor.CompanyId,
                PostRunWorkflowPolicyKey,
                PostRunWorkflowSubjectType,
                existing.Summary.Id,
                binding,
                cancellationToken,
                requiredAmount: existing.Summary.TotalGrossSalary + existing.Summary.TotalEmployerSsc);

            if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                gateResult.Workflow is not null)
            {
                resolvedWorkflowApprovalId = gateResult.Workflow.Id;
            }
            else if (isPolicyRequired)
            {
                var issueCode = gateResult.Status switch
                {
                    WorkflowApprovalGateStatus.Pending => PayrollIssueCodes.WorkflowApprovalPending,
                    WorkflowApprovalGateStatus.Stale => PayrollIssueCodes.WorkflowApprovalStale,
                    WorkflowApprovalGateStatus.Rejected or WorkflowApprovalGateStatus.Returned =>
                        PayrollIssueCodes.WorkflowApprovalRejected,
                    _ => PayrollIssueCodes.WorkflowApprovalRequired
                };

                return new PayrollResult<PayrollRunDetailSnapshot>(
                    PayrollOperationStatus.ApprovalRequired,
                    null,
                    [
                        new PayrollIssue(
                            issueCode,
                            gateResult.Message ?? "An approved workflow is required to post this payroll run.")
                    ]);
            }
        }

        return await _store.PostRunAsync(
            actor,
            payrollRunId,
            command,
            resolvedWorkflowApprovalId,
            cancellationToken);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
        PayrollActor actor,
        long payrollRunId,
        ReversePayrollRunCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.HasPermission(PermissionKeys.PayrollRunsReverse))
        {
            return Forbidden<PayrollRunDetailSnapshot>();
        }

        if (payrollRunId < 1)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "PayrollRunId must be positive.");
        }

        if (command.CommandId == Guid.Empty)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "CommandId is required.");
        }

        if (command.ReversalPostingDate == default)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ReversalPostingDate is required.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "Reversal reason is required and must not exceed 500 characters.");
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            return Invalid<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "ExpectedRowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return await _store.ReverseRunAsync(actor, payrollRunId, command, cancellationToken);
    }

    public async Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
        PayrollActor actor,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<PayrollLiabilityReconciliationSnapshot>();
        }

        if (payrollRunId < 1)
        {
            return Invalid<PayrollLiabilityReconciliationSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "PayrollRunId must be positive.");
        }

        return await _store.GetLiabilityReconciliationAsync(actor.CompanyId, payrollRunId, cancellationToken);
    }

    public async Task<PayrollResult<PayrollPayslipSnapshot>> GetPayslipAsync(
        PayrollActor actor,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.HasPermission(PermissionKeys.PayrollView))
        {
            return Forbidden<PayrollPayslipSnapshot>();
        }

        if (payrollRunId < 1 || employeeId < 1)
        {
            return Invalid<PayrollPayslipSnapshot>(
                PayrollIssueCodes.ValidationFailed,
                "PayrollRunId and EmployeeId must be positive.");
        }

        var payslip = await _store.GetPayslipAsync(actor.CompanyId, payrollRunId, employeeId, cancellationToken);
        return payslip is null
            ? NotFound<PayrollPayslipSnapshot>()
            : Success(payslip);
    }

    private async Task<(PayrollRegimeActivationSnapshot? Activation, PayrollResult<PayrollRunDetailSnapshot>? Failure)>
        ValidateActiveRegimeAsync(
            long companyId,
            DateOnly evaluationDate,
            CancellationToken cancellationToken)
    {
        var activation = await _store.GetLatestActiveRegimeActivationAsync(companyId, cancellationToken);
        if (activation is null)
        {
            return (null, new PayrollResult<PayrollRunDetailSnapshot>(
                PayrollOperationStatus.ActivationRequired,
                null,
                [
                    new PayrollIssue(
                        PayrollIssueCodes.ActivationRequired,
                        "An active, professionally reviewed payroll regime activation is required before executing or posting payroll runs.")
                ]));
        }

        var policyInput = new PayrollRegimeActivationPolicyInput(
            activation.ActivationState,
            activation.AuthorityReference,
            activation.AuthorityVerifiedOn,
            activation.ProfessionalReviewReference,
            activation.ReviewedBy,
            activation.PrivacyAssessmentReference,
            activation.ReviewValidUntil);

        var errors = PayrollRules.ValidateRegimeActivation(policyInput, evaluationDate);
        if (errors.Count > 0)
        {
            var code = evaluationDate > activation.ReviewValidUntil
                ? PayrollIssueCodes.ActivationExpired
                : PayrollIssueCodes.ActivationRequired;

            return (null, new PayrollResult<PayrollRunDetailSnapshot>(
                PayrollOperationStatus.ActivationRequired,
                null,
                errors.Select(error => new PayrollIssue(code, error)).ToArray()));
        }

        return (activation, null);
    }

    private static List<PayrollIssue> ValidateCreateEmployee(CreatePayrollEmployeeCommand command)
    {
        var issues = new List<PayrollIssue>();

        if (string.IsNullOrWhiteSpace(command.EmployeeCode) || command.EmployeeCode.Trim().Length > 64)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "EmployeeCode is required and must not exceed 64 characters."));
        }

        if (string.IsNullOrWhiteSpace(command.FullNameEn) || command.FullNameEn.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "FullNameEn is required and must not exceed 200 characters."));
        }

        if (string.IsNullOrWhiteSpace(command.FullNameAr) || command.FullNameAr.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "FullNameAr is required and must not exceed 200 characters."));
        }

        if (string.IsNullOrWhiteSpace(command.NationalId))
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "NationalId is required."));
        }

        if (command.BankName is not null && command.BankName.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "BankName must not exceed 200 characters."));
        }

        if (command.HireDate == default)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "HireDate is required."));
        }

        if (command.ExpenseAccountId < 1)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.InvalidAccount, "ExpenseAccountId must be positive."));
        }

        ValidateEmployeeAmounts(
            command.BaseSalary,
            command.HousingAllowance,
            command.TransportAllowance,
            command.OtherFixedAllowance,
            command.AnnualPersonalExemption,
            issues);

        if (command.PrivacySubjectReference is not null && command.PrivacySubjectReference.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "PrivacySubjectReference must not exceed 200 characters."));
        }

        return issues;
    }

    private static List<PayrollIssue> ValidateUpdateEmployee(UpdatePayrollEmployeeCommand command)
    {
        var issues = new List<PayrollIssue>();

        if (string.IsNullOrWhiteSpace(command.FullNameEn) || command.FullNameEn.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "FullNameEn is required and must not exceed 200 characters."));
        }

        if (string.IsNullOrWhiteSpace(command.FullNameAr) || command.FullNameAr.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "FullNameAr is required and must not exceed 200 characters."));
        }

        if (!Enum.IsDefined(command.Status))
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "Employee status is invalid."));
        }

        if (command.BankName is not null && command.BankName.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "BankName must not exceed 200 characters."));
        }

        if (command.ExpenseAccountId < 1)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.InvalidAccount, "ExpenseAccountId must be positive."));
        }

        ValidateEmployeeAmounts(
            command.BaseSalary,
            command.HousingAllowance,
            command.TransportAllowance,
            command.OtherFixedAllowance,
            command.AnnualPersonalExemption,
            issues);

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "ExpectedRowVersion must be an 8-byte SQL Server rowversion token."));
        }

        if (command.PrivacySubjectReference is not null && command.PrivacySubjectReference.Trim().Length > 200)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "PrivacySubjectReference must not exceed 200 characters."));
        }

        return issues;
    }

    private static void ValidateEmployeeAmounts(
        decimal baseSalary,
        decimal housingAllowance,
        decimal transportAllowance,
        decimal otherFixedAllowance,
        decimal annualPersonalExemption,
        List<PayrollIssue> issues)
    {
        if (baseSalary < 0m ||
            housingAllowance < 0m ||
            transportAllowance < 0m ||
            otherFixedAllowance < 0m ||
            annualPersonalExemption < 0m)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "Employee salary components and exemptions cannot be negative."));
        }
        else if (PayrollRules.RoundCurrency(baseSalary + housingAllowance + transportAllowance + otherFixedAllowance) <= 0m)
        {
            issues.Add(new PayrollIssue(
                PayrollIssueCodes.ValidationFailed,
                "Employee gross salary must be strictly positive."));
        }
    }

    private static List<PayrollIssue> ValidateCreateRunCommand(CreateAndCalculatePayrollRunCommand command)
    {
        var issues = new List<PayrollIssue>();

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "CommandId is required."));
        }

        if (command.FiscalYearId < 1 || command.AccountingPeriodId < 1)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "FiscalYearId and AccountingPeriodId must be positive."));
        }

        if (!Enum.IsDefined(command.RunKind))
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "RunKind is invalid."));
        }

        if (command.PayDate == default)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "PayDate is required."));
        }

        if (command.Accounts is null ||
            command.Accounts.EmployerSscExpenseAccountId < 1 ||
            command.Accounts.NetPayrollPayableAccountId < 1 ||
            command.Accounts.SscPayableAccountId < 1 ||
            command.Accounts.IncomeTaxPayableAccountId < 1 ||
            command.Accounts.OtherDeductionsPayableAccountId < 1)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.InvalidAccount, "All payroll GL mapping account identifiers must be positive."));
        }

        if (command.Notes is not null && command.Notes.Trim().Length > 1000)
        {
            issues.Add(new PayrollIssue(PayrollIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        return issues;
    }

    private static PayrollResult<T> Success<T>(T value) =>
        new(PayrollOperationStatus.Success, value, []);

    private static PayrollResult<T> Forbidden<T>() =>
        new(PayrollOperationStatus.Forbidden, default, []);

    private static PayrollResult<T> NotFound<T>() =>
        new(PayrollOperationStatus.NotFound, default, [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Requested payroll resource was not found.")]);

    private static PayrollResult<T> Invalid<T>(string code, string message) =>
        new(PayrollOperationStatus.ValidationFailed, default, [new PayrollIssue(code, message)]);

    private static PayrollResult<T> Invalid<T>(IReadOnlyList<PayrollIssue> issues) =>
        new(PayrollOperationStatus.ValidationFailed, default, issues);
}
