using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Payroll;

namespace LedgerFlow.Api.Payroll;

public static class PayrollEndpoints
{
    private const string BasePath = "/api/v1/payroll";

    public static void MapPayrollEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Payroll")
            .RequireAuthorization();

        group.MapGet("/employees", ListEmployeesAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("ListPayrollEmployees")
            .Produces<IReadOnlyList<PayrollEmployeeResponse>>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/employees", CreateEmployeeAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollEmployeesManage)
            .WithName("CreatePayrollEmployee")
            .Produces<PayrollEmployeeResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPut("/employees/{employeeId:long}", UpdateEmployeeAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollEmployeesManage)
            .WithName("UpdatePayrollEmployee")
            .Produces<PayrollEmployeeResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/statutory-rules", ListStatutoryRulesAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("ListPayrollStatutoryRules")
            .Produces<IReadOnlyList<PayrollStatutoryRuleVersionResponse>>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/statutory-rules", CreateStatutoryRuleAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollRulesManage)
            .WithName("CreatePayrollStatutoryRule")
            .Produces<PayrollStatutoryRuleVersionResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/statutory-rules/{ruleVersionId:long}/activate", ActivateStatutoryRuleAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollRulesManage)
            .WithName("ActivatePayrollStatutoryRule")
            .Produces<PayrollStatutoryRuleVersionResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/activations", ListRegimeActivationsAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("ListPayrollRegimeActivations")
            .Produces<IReadOnlyList<PayrollRegimeActivationResponse>>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/activations", RecordRegimeActivationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollActivationManage)
            .WithName("RecordPayrollRegimeActivation")
            .Produces<PayrollRegimeActivationResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/activations/{activationId:long}/revoke", RevokeRegimeActivationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollActivationManage)
            .WithName("RevokePayrollRegimeActivation")
            .Produces<PayrollRegimeActivationResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/runs", ListRunsAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("ListPayrollRuns")
            .Produces<IReadOnlyList<PayrollRunSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/runs/{runId:long}", GetRunAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("GetPayrollRun")
            .Produces<PayrollRunDetailResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/runs", CreateRunAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollRunsManage)
            .WithName("CreatePayrollRun")
            .Produces<PayrollRunDetailResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/runs/{runId:long}/post", PostRunAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollRunsPost)
            .WithName("PostPayrollRun")
            .Produces<PayrollRunDetailResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapPost("/runs/{runId:long}/reverse", ReverseRunAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.PayrollRunsReverse)
            .WithName("ReversePayrollRun")
            .Produces<PayrollRunDetailResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/runs/{runId:long}/reconciliation", GetRunReconciliationAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("GetPayrollRunReconciliation")
            .Produces<PayrollLiabilityReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/runs/{runId:long}/payslips/{employeeId:long}", GetPayslipAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("GetPayrollPayslip")
            .Produces<PayrollPayslipResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems();

        group.MapGet("/runs/{runId:long}/print-model", GetRegisterPrintModelAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("GetPayrollRegisterPrintModel")
            .Produces<PayrollRegisterPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/runs/{runId:long}/payslips/{employeeId:long}/print-model", GetPayslipPrintModelAsync)
            .RequireAuthorization(PermissionKeys.PayrollView)
            .WithName("GetPayrollPayslipPrintModel")
            .Produces<PayrollPayslipPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesPayrollProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static RouteHandlerBuilder ProducesPayrollProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> ListEmployeesAsync(
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        PayrollEmployeeStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out PayrollEmployeeStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    PayrollIssueCodes.ValidationFailed,
                    "Invalid employee status",
                    $"Employee status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var result = await service.ListEmployeesAsync(actor, parsedStatus, cancellationToken);
        return ToHttpResult(httpContext, result, employees => employees.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateEmployeeAsync(
        CreatePayrollEmployeeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new CreatePayrollEmployeeCommand(
            EmployeeCode: request.EmployeeCode ?? string.Empty,
            FullNameEn: request.FullNameEn ?? string.Empty,
            FullNameAr: request.FullNameAr ?? string.Empty,
            NationalId: request.NationalId ?? string.Empty,
            Iban: request.Iban,
            BankName: request.BankName,
            HireDate: request.HireDate,
            BaseSalary: request.BaseSalary,
            HousingAllowance: request.HousingAllowance,
            TransportAllowance: request.TransportAllowance,
            OtherFixedAllowance: request.OtherFixedAllowance,
            IsSocialSecurityEligible: request.IsSocialSecurityEligible,
            IsIncomeTaxExempt: request.IsIncomeTaxExempt,
            AnnualPersonalExemption: request.AnnualPersonalExemption,
            ExpenseAccountId: request.ExpenseAccountId,
            Dimensions: ToDimensions(
                request.BranchId,
                request.DepartmentId,
                request.CostCenterId,
                request.ProjectId,
                request.ProfitCenterId),
            PrivacySubjectReference: request.PrivacySubjectReference);

        var result = await service.CreateEmployeeAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> UpdateEmployeeAsync(
        long employeeId,
        UpdatePayrollEmployeeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Status, out PayrollEmployeeStatus parsedStatus))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.ValidationFailed,
                "Invalid employee status",
                $"Employee status '{request.Status}' is invalid.");
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new UpdatePayrollEmployeeCommand(
            FullNameEn: request.FullNameEn ?? string.Empty,
            FullNameAr: request.FullNameAr ?? string.Empty,
            Iban: request.Iban,
            BankName: request.BankName,
            Status: parsedStatus,
            TerminationDate: request.TerminationDate,
            BaseSalary: request.BaseSalary,
            HousingAllowance: request.HousingAllowance,
            TransportAllowance: request.TransportAllowance,
            OtherFixedAllowance: request.OtherFixedAllowance,
            IsSocialSecurityEligible: request.IsSocialSecurityEligible,
            IsIncomeTaxExempt: request.IsIncomeTaxExempt,
            AnnualPersonalExemption: request.AnnualPersonalExemption,
            ExpenseAccountId: request.ExpenseAccountId,
            Dimensions: ToDimensions(
                request.BranchId,
                request.DepartmentId,
                request.CostCenterId,
                request.ProjectId,
                request.ProfitCenterId),
            PrivacySubjectReference: request.PrivacySubjectReference,
            ExpectedRowVersion: rowVersion);

        var result = await service.UpdateEmployeeAsync(actor, employeeId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListStatutoryRulesAsync(
        string? ruleCode,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        PayrollStatutoryRuleStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out PayrollStatutoryRuleStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    PayrollIssueCodes.ValidationFailed,
                    "Invalid statutory rule status",
                    $"Statutory rule status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var result = await service.ListStatutoryRuleVersionsAsync(
            actor,
            string.IsNullOrWhiteSpace(ruleCode) ? null : ruleCode.Trim(),
            parsedStatus,
            cancellationToken);
        return ToHttpResult(httpContext, result, rules => rules.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateStatutoryRuleAsync(
        CreatePayrollStatutoryRuleVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var brackets = (request.TaxBrackets ?? [])
            .Select(bracket => new PayrollTaxBracketDefinition(
                bracket.BracketOrder,
                bracket.AnnualLowerBound,
                bracket.AnnualUpperBound,
                bracket.MarginalRate))
            .ToArray();

        var command = new CreatePayrollStatutoryRuleVersionCommand(
            RuleCode: request.RuleCode ?? string.Empty,
            EffectiveFrom: request.EffectiveFrom,
            EffectiveTo: request.EffectiveTo,
            EmployeeSscRate: request.EmployeeSscRate,
            EmployerSscRate: request.EmployerSscRate,
            SscMonthlySalaryCeiling: request.SscMonthlySalaryCeiling,
            StandardAnnualExemption: request.StandardAnnualExemption,
            AuthorityReference: request.AuthorityReference ?? string.Empty,
            AuthorityVerifiedOn: request.AuthorityVerifiedOn,
            Notes: request.Notes,
            TaxBrackets: brackets);

        var result = await service.CreateStatutoryRuleVersionAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ActivateStatutoryRuleAsync(
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var result = await service.ActivateStatutoryRuleVersionAsync(
            actor,
            ruleVersionId,
            new ActivatePayrollStatutoryRuleVersionCommand(rowVersion),
            cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListRegimeActivationsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListRegimeActivationsAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, activations => activations.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> RecordRegimeActivationAsync(
        RecordPayrollRegimeActivationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.ActivationState, out PayrollActivationState parsedState))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.ValidationFailed,
                "Invalid activation state",
                $"Payroll activation state '{request.ActivationState}' is invalid.");
        }

        var command = new RecordPayrollRegimeActivationCommand(
            ActivationState: parsedState,
            AuthorityReference: request.AuthorityReference ?? string.Empty,
            AuthorityVerifiedOn: request.AuthorityVerifiedOn,
            ProfessionalReviewReference: request.ProfessionalReviewReference ?? string.Empty,
            ReviewedBy: request.ReviewedBy ?? string.Empty,
            PrivacyAssessmentReference: request.PrivacyAssessmentReference ?? string.Empty,
            ReviewValidUntil: request.ReviewValidUntil,
            Notes: request.Notes);

        var result = await service.RecordRegimeActivationAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> RevokeRegimeActivationAsync(
        long activationId,
        RevokePayrollRegimeActivationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var result = await service.RevokeRegimeActivationAsync(
            actor,
            activationId,
            new RevokePayrollRegimeActivationCommand(request.Reason ?? string.Empty, rowVersion),
            cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListRunsAsync(
        long? fiscalYearId,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        PayrollRunStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out PayrollRunStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    PayrollIssueCodes.ValidationFailed,
                    "Invalid payroll run status",
                    $"Payroll run status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var result = await service.ListRunsAsync(actor, fiscalYearId, parsedStatus, cancellationToken);
        return ToHttpResult(httpContext, result, runs => runs.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetRunAsync(
        long runId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetRunAsync(actor, runId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> CreateRunAsync(
        CreatePayrollRunRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.RunKind, out PayrollRunKind parsedKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.ValidationFailed,
                "Invalid payroll run kind",
                $"Payroll run kind '{request.RunKind}' is invalid.");
        }

        if (request.Accounts is null)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.InvalidAccount,
                "Missing payroll GL account map",
                "Payroll GL account mapping is required.");
        }

        var accounts = new PayrollJournalAccountMap(
            EmployerSscExpenseAccountId: request.Accounts.EmployerSscExpenseAccountId,
            NetPayrollPayableAccountId: request.Accounts.NetPayrollPayableAccountId,
            SscPayableAccountId: request.Accounts.SscPayableAccountId,
            IncomeTaxPayableAccountId: request.Accounts.IncomeTaxPayableAccountId,
            OtherDeductionsPayableAccountId: request.Accounts.OtherDeductionsPayableAccountId);

        var adjustments = request.Adjustments?
            .Select(adjustment => new PayrollEmployeeAdjustmentInput(
                adjustment.EmployeeId,
                adjustment.OtherDeductions))
            .ToArray();

        var command = new CreateAndCalculatePayrollRunCommand(
            CommandId: request.CommandId,
            FiscalYearId: request.FiscalYearId,
            AccountingPeriodId: request.AccountingPeriodId,
            RunKind: parsedKind,
            PayDate: request.PayDate,
            RuleVersionId: request.RuleVersionId,
            Accounts: accounts,
            EmployeeIds: request.EmployeeIds,
            Adjustments: adjustments,
            Notes: request.Notes);

        var result = await service.CreateAndCalculateRunAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> PostRunAsync(
        long runId,
        PostPayrollRunRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new PostPayrollRunCommand(
            CommandId: request.CommandId,
            ExpectedRowVersion: rowVersion,
            WorkflowApprovalRequestId: request.WorkflowApprovalRequestId);

        var result = await service.PostRunAsync(actor, runId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ReverseRunAsync(
        long runId,
        ReversePayrollRunRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new ReversePayrollRunCommand(
            CommandId: request.CommandId,
            ReversalPostingDate: request.ReversalPostingDate,
            Reason: request.Reason ?? string.Empty,
            ExpectedRowVersion: rowVersion);

        var result = await service.ReverseRunAsync(actor, runId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetRunReconciliationAsync(
        long runId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetLiabilityReconciliationAsync(actor, runId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetPayslipAsync(
        long runId,
        long employeeId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IPayrollService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetPayslipAsync(actor, runId, employeeId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetRegisterPrintModelAsync(
        long runId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        PayrollPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var result = await printModelService.PayrollRegisterAsync(
            actor,
            runId,
            cancellationToken,
            outputPurpose);

        if (result.Status == PayrollPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new PayrollRegisterPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Register)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static async Task<IResult> GetPayslipPrintModelAsync(
        long runId,
        long employeeId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        PayrollPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var result = await printModelService.PayslipAsync(
            actor,
            runId,
            employeeId,
            cancellationToken,
            outputPurpose);

        if (result.Status == PayrollPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new PayrollPayslipPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Payslip)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static IResult ToHttpResult<TSource, TResponse>(
        HttpContext httpContext,
        PayrollResult<TSource> result,
        Func<TSource, TResponse> map)
    {
        if (result.Status == PayrollOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(map(result.Value));
        }

        var primary = result.Issues.Count > 0 ? result.Issues[0] : null;
        var detail = result.Issues.Count > 1
            ? string.Join(" ", result.Issues.Select(issue => issue.Message))
            : primary?.Message;

        return result.Status switch
        {
            PayrollOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                primary?.Code ?? PayrollIssueCodes.Forbidden,
                "Forbidden",
                detail ?? "The authenticated user is not permitted to perform this payroll operation."),
            PayrollOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                primary?.Code ?? PayrollIssueCodes.ResourceNotFound,
                "Payroll resource not found",
                detail ?? "The requested payroll resource was not found."),
            PayrollOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                primary?.Code ?? PayrollIssueCodes.ValidationFailed,
                "Payroll validation failed",
                detail ?? "The payroll request failed validation."),
            PayrollOperationStatus.Conflict or
            PayrollOperationStatus.ConcurrencyConflict or
            PayrollOperationStatus.PeriodLocked or
            PayrollOperationStatus.ActivationRequired or
            PayrollOperationStatus.ApprovalRequired => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                primary?.Code ?? DefaultConflictCode(result.Status),
                "Payroll operation conflict",
                detail ?? "The payroll operation could not be completed due to a state or governance conflict."),
            _ => throw new InvalidOperationException("Unknown payroll operation result.")
        };
    }

    private static string DefaultConflictCode(PayrollOperationStatus status) =>
        status switch
        {
            PayrollOperationStatus.ConcurrencyConflict => PayrollIssueCodes.ConcurrencyConflict,
            PayrollOperationStatus.PeriodLocked => PayrollIssueCodes.PeriodLocked,
            PayrollOperationStatus.ActivationRequired => PayrollIssueCodes.ActivationRequired,
            PayrollOperationStatus.ApprovalRequired => PayrollIssueCodes.WorkflowApprovalRequired,
            _ => PayrollIssueCodes.Conflict
        };

    private static IResult WritePrintFailure<T>(
        HttpContext httpContext,
        PayrollPrintResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            PayrollPrintOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                PayrollIssueCodes.Forbidden,
                "Forbidden",
                "The authenticated user is not permitted to output this payroll document."),
            PayrollPrintOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? PayrollIssueCodes.ResourceNotFound,
                "Payroll resource not found",
                issue?.Message ?? "The requested payroll document was not found."),
            PayrollPrintOperationStatus.Conflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                issue?.Code ?? PayrollPrintIssueCodes.RunNotPrintable,
                "Payroll document not printable",
                issue?.Message ?? "The requested payroll document is not in a printable state."),
            PayrollPrintOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? PayrollPrintIssueCodes.CompanyProfileMissing,
                "Payroll output integrity fault",
                issue?.Message ?? "The payroll print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown payroll print operation result.")
        };
    }

    private static bool TryParseOutputPurpose(
        string? purpose,
        HttpContext httpContext,
        out PayrollPrintOutputPurpose parsed,
        out IResult? problem)
    {
        parsed = PayrollPrintOutputPurpose.Print;
        problem = null;
        if (string.IsNullOrWhiteSpace(purpose))
        {
            return true;
        }

        if (TryParseEnum(purpose, out parsed))
        {
            return true;
        }

        problem = ApiProblemResults.Create(
            httpContext,
            StatusCodes.Status400BadRequest,
            PayrollIssueCodes.ValidationFailed,
            "Invalid output purpose",
            $"Output purpose '{purpose}' is invalid. Allowed values are Print or Export.");
        return false;
    }

    private static bool TryDecodeRowVersion(
        string? rowVersionBase64,
        HttpContext httpContext,
        out byte[] rowVersion,
        out IResult? problem)
    {
        rowVersion = [];
        problem = null;
        if (string.IsNullOrWhiteSpace(rowVersionBase64))
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.ValidationFailed,
                "Missing row version",
                "RowVersionBase64 is required and must be a valid base64-encoded 8-byte token.");
            return false;
        }

        try
        {
            var decoded = Convert.FromBase64String(rowVersionBase64.Trim());
            if (decoded.Length != 8)
            {
                problem = ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    PayrollIssueCodes.ValidationFailed,
                    "Invalid row version",
                    "RowVersionBase64 must decode to an 8-byte SQL Server rowversion token.");
                return false;
            }

            rowVersion = decoded;
            return true;
        }
        catch (FormatException)
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PayrollIssueCodes.ValidationFailed,
                "Invalid row version",
                "RowVersionBase64 is not a valid base64 string.");
            return false;
        }
    }

    private static DimensionAssignment? ToDimensions(
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId) =>
        branchId is null &&
        departmentId is null &&
        costCenterId is null &&
        projectId is null &&
        profitCenterId is null
            ? null
            : new DimensionAssignment(branchId, departmentId, costCenterId, projectId, profitCenterId);

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        out PayrollActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = new HashSet<string>(
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(claim => claim.Value),
            StringComparer.Ordinal);
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new PayrollActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow(),
            clientMachine);
        return true;
    }

    private static bool TryPrintActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        out PayrollPrintActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = new HashSet<string>(
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(claim => claim.Value),
            StringComparer.Ordinal);
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();

        actor = new PayrollPrintActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow());
        return true;
    }

    private static PayrollEmployeeResponse ToResponse(PayrollEmployeeSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.EmployeeCode,
            snapshot.FullNameEn,
            snapshot.FullNameAr,
            snapshot.NationalIdMasked,
            snapshot.IbanMasked,
            snapshot.BankName,
            snapshot.Status.ToString(),
            snapshot.HireDate,
            snapshot.TerminationDate,
            snapshot.BaseSalary,
            snapshot.HousingAllowance,
            snapshot.TransportAllowance,
            snapshot.OtherFixedAllowance,
            snapshot.IsSocialSecurityEligible,
            snapshot.IsIncomeTaxExempt,
            snapshot.AnnualPersonalExemption,
            snapshot.ExpenseAccountId,
            snapshot.Dimensions?.BranchId,
            snapshot.Dimensions?.DepartmentId,
            snapshot.Dimensions?.CostCenterId,
            snapshot.Dimensions?.ProjectId,
            snapshot.Dimensions?.ProfitCenterId,
            snapshot.PrivacySubjectReference,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.UpdatedByUserId,
            snapshot.UpdatedAtUtc,
            Convert.ToBase64String(snapshot.RowVersion));

    private static PayrollStatutoryRuleVersionResponse ToResponse(PayrollStatutoryRuleVersionSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.RuleCode,
            snapshot.VersionNumber,
            snapshot.Status.ToString(),
            snapshot.EffectiveFrom,
            snapshot.EffectiveTo,
            snapshot.EmployeeSscRate,
            snapshot.EmployerSscRate,
            snapshot.SscMonthlySalaryCeiling,
            snapshot.StandardAnnualExemption,
            snapshot.AuthorityReference,
            snapshot.AuthorityVerifiedOn,
            snapshot.Notes,
            snapshot.TaxBrackets
                .Select(bracket => new PayrollTaxBracketContract(
                    bracket.BracketOrder,
                    bracket.AnnualLowerBound,
                    bracket.AnnualUpperBound,
                    bracket.MarginalRate))
                .ToArray(),
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.ActivatedByUserId,
            snapshot.ActivatedAtUtc,
            snapshot.SupersededAtUtc,
            Convert.ToBase64String(snapshot.RowVersion));

    private static PayrollRegimeActivationResponse ToResponse(PayrollRegimeActivationSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.ActivationState.ToString(),
            snapshot.AuthorityReference,
            snapshot.AuthorityVerifiedOn,
            snapshot.ProfessionalReviewReference,
            snapshot.ReviewedBy,
            snapshot.PrivacyAssessmentReference,
            snapshot.ReviewValidUntil,
            snapshot.Notes,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.RevokedByUserId,
            snapshot.RevokedAtUtc,
            snapshot.RevocationReason,
            Convert.ToBase64String(snapshot.RowVersion));

    private static PayrollRunLineResponse ToResponse(PayrollRunLineSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.PayrollRunId,
            snapshot.EmployeeId,
            snapshot.EmployeeCode,
            snapshot.EmployeeFullNameEn,
            snapshot.EmployeeFullNameAr,
            snapshot.ExpenseAccountId,
            snapshot.Dimensions?.BranchId,
            snapshot.Dimensions?.DepartmentId,
            snapshot.Dimensions?.CostCenterId,
            snapshot.Dimensions?.ProjectId,
            snapshot.Dimensions?.ProfitCenterId,
            snapshot.BaseSalary,
            snapshot.HousingAllowance,
            snapshot.TransportAllowance,
            snapshot.OtherFixedAllowance,
            snapshot.GrossSalary,
            snapshot.InsurableSalary,
            snapshot.EmployeeSscAmount,
            snapshot.EmployerSscAmount,
            snapshot.AnnualizedTaxableIncome,
            snapshot.IncomeTaxAmount,
            snapshot.OtherDeductionsAmount,
            snapshot.NetPay);

    private static PayrollRunSummaryResponse ToResponse(PayrollRunSummarySnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.RunNo,
            snapshot.FiscalYearId,
            snapshot.AccountingPeriodId,
            snapshot.RunKind.ToString(),
            snapshot.Status.ToString(),
            snapshot.PayDate,
            snapshot.CurrencyCode,
            snapshot.RuleVersionId,
            snapshot.ActivationId,
            snapshot.EmployerSscExpenseAccountId,
            snapshot.NetPayrollPayableAccountId,
            snapshot.SscPayableAccountId,
            snapshot.IncomeTaxPayableAccountId,
            snapshot.OtherDeductionsPayableAccountId,
            snapshot.EmployeeCount,
            snapshot.TotalGrossSalary,
            snapshot.TotalEmployeeSsc,
            snapshot.TotalEmployerSsc,
            snapshot.TotalIncomeTax,
            snapshot.TotalOtherDeductions,
            snapshot.TotalNetPay,
            snapshot.WorkflowApprovalId,
            snapshot.JournalEntryId,
            snapshot.ReversalJournalEntryId,
            snapshot.ReversalReason,
            snapshot.Notes,
            snapshot.CommandId,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.CalculatedByUserId,
            snapshot.CalculatedAtUtc,
            snapshot.ApprovedByUserId,
            snapshot.ApprovedAtUtc,
            snapshot.PostedByUserId,
            snapshot.PostedAtUtc,
            snapshot.ReversedByUserId,
            snapshot.ReversedAtUtc,
            Convert.ToBase64String(snapshot.RowVersion));

    private static PayrollRunDetailResponse ToResponse(PayrollRunDetailSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Summary),
            snapshot.Lines.Select(ToResponse).ToArray());

    private static PayrollLiabilityReconciliationResponse ToResponse(PayrollLiabilityReconciliationSnapshot snapshot) =>
        new(
            snapshot.PayrollRunId,
            snapshot.RunNo,
            snapshot.Status.ToString(),
            snapshot.JournalEntryId,
            snapshot.TotalSubledgerLiability,
            snapshot.TotalPostedGlCredit,
            snapshot.TotalDifference,
            snapshot.IsReconciled,
            snapshot.Buckets
                .Select(bucket => new PayrollLiabilityBucketResponse(
                    bucket.BucketName,
                    bucket.AccountId,
                    bucket.SubledgerLiability,
                    bucket.PostedGlCredit,
                    bucket.Difference))
                .ToArray());

    private static PayrollPayslipResponse ToResponse(PayrollPayslipSnapshot snapshot) =>
        new(
            snapshot.PayrollRunId,
            snapshot.RunNo,
            snapshot.PayDate,
            snapshot.CurrencyCode,
            snapshot.RunStatus.ToString(),
            snapshot.EmployeeId,
            snapshot.EmployeeCode,
            snapshot.EmployeeFullNameEn,
            snapshot.EmployeeFullNameAr,
            snapshot.NationalIdMasked,
            snapshot.IbanMasked,
            snapshot.BankName,
            snapshot.BaseSalary,
            snapshot.HousingAllowance,
            snapshot.TransportAllowance,
            snapshot.OtherFixedAllowance,
            snapshot.GrossSalary,
            snapshot.InsurableSalary,
            snapshot.EmployeeSscAmount,
            snapshot.EmployerSscAmount,
            snapshot.AnnualizedTaxableIncome,
            snapshot.IncomeTaxAmount,
            snapshot.OtherDeductionsAmount,
            snapshot.NetPay);

    private static PayrollPrintContextResponse ToResponse(PayrollPrintContext context) =>
        new(
            context.CompanyId,
            context.CompanyCode,
            context.CompanyNameEn,
            context.CompanyNameAr,
            context.BaseCurrencyCode,
            context.CurrencyScale,
            context.DocumentType,
            context.TitleEn,
            context.TitleAr,
            context.GeneratedAtUtc,
            context.GeneratedByUserId,
            context.IsOfficial,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);
}
