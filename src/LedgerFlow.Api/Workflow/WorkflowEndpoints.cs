using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Api.Workflow;

public static class WorkflowEndpoints
{
    public static void MapWorkflowEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var workflows = endpoints.MapGroup("/api/v1/workflows").WithTags("Workflows");

        workflows.MapGet("/{workflowId:long}", GetAsync)
            .RequireAuthorization(WorkflowPermissionKeys.View)
            .WithName("GetWorkflow")
            .Produces<WorkflowResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        workflows.MapGet("/inbox", ListInboxAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Decide)
            .WithName("ListWorkflowInbox")
            .Produces<WorkflowResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        workflows.MapGet("/subjects/{subjectType}/{subjectId:long}/latest", GetLatestSubjectAsync)
            .RequireAuthorization(WorkflowPermissionKeys.View)
            .WithName("GetLatestSubjectWorkflow")
            .Produces<WorkflowResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        workflows.MapPost("", SubmitAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Submit)
            .WithName("SubmitWorkflow")
            .Produces<WorkflowResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        workflows.MapPost("/{workflowId:long}/decision", DecideAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Decide)
            .WithName("DecideWorkflow")
            .Produces<WorkflowResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        workflows.MapPost("/{workflowId:long}/override", OverrideAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Override)
            .WithName("EmergencyOverrideWorkflow")
            .Produces<WorkflowResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var administration = endpoints
            .MapGroup("/api/v1/workflow-administration")
            .WithTags("Workflow Administration");

        administration.MapGet("/policies", ListPoliciesAsync)
            .RequireAuthorization(WorkflowPermissionKeys.ManagePolicies)
            .WithName("ListWorkflowPolicies")
            .Produces<WorkflowPolicyResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        administration.MapPost("/policies", CreatePolicyAsync)
            .RequireAuthorization(WorkflowPermissionKeys.ManagePolicies)
            .WithName("CreateWorkflowPolicy")
            .Produces<WorkflowPolicyResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        administration.MapPost("/policies/{policyId:long}/deactivate", DeactivatePolicyAsync)
            .RequireAuthorization(WorkflowPermissionKeys.ManagePolicies)
            .WithName("DeactivateWorkflowPolicy")
            .Produces<WorkflowPolicyResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        administration.MapGet("/delegations", ListDelegationsAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Delegate)
            .WithName("ListWorkflowDelegations")
            .Produces<WorkflowDelegationResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        administration.MapPost("/delegations", CreateDelegationAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Delegate)
            .WithName("CreateWorkflowDelegation")
            .Produces<WorkflowDelegationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        administration.MapPost("/delegations/{delegationId:long}/deactivate", DeactivateDelegationAsync)
            .RequireAuthorization(WorkflowPermissionKeys.Delegate)
            .WithName("DeactivateWorkflowDelegation")
            .Produces<WorkflowDelegationResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> GetAsync(
        long workflowId,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GetAsync(actor, workflowId, cancellationToken);
        return result.Status == WorkflowOperationStatus.Success && result.Workflow is not null
            ? Results.Ok(ToResponse(result.Workflow))
            : FromRuntimeStatus(context, result);
    }

    private static async Task<IResult> ListInboxAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListInboxAsync(actor, cancellationToken);
        return result.Status switch
        {
            WorkflowOperationStatus.Success =>
                Results.Ok(result.Workflows.Select(ToResponse).ToArray()),
            WorkflowOperationStatus.Forbidden => Problem(
                context, 403, "PERMISSION_DENIED", "Permission denied",
                "The authenticated user is not permitted to review workflow approvals."),
            _ => throw new InvalidOperationException("Unknown workflow inbox result.")
        };
    }

    private static async Task<IResult> GetLatestSubjectAsync(
        string subjectType,
        long subjectId,
        string policyKey,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GetLatestForSubjectAsync(
            actor,
            policyKey ?? string.Empty,
            subjectType ?? string.Empty,
            subjectId,
            cancellationToken);

        return result.Status == WorkflowOperationStatus.Success && result.Workflow is not null
            ? Results.Ok(ToResponse(result.Workflow))
            : FromRuntimeStatus(context, result);
    }

    private static async Task<IResult> SubmitAsync(
        SubmitWorkflowRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.SubmitAsync(
            actor,
            new SubmitWorkflowCommand(
                request.PolicyKey ?? string.Empty,
                request.SubjectType ?? string.Empty,
                request.SubjectId,
                request.Amount,
                request.PayloadVersion,
                request.PayloadHash ?? string.Empty),
            cancellationToken);

        return result.Status == WorkflowOperationStatus.Success && result.Workflow is not null
            ? Results.Json(
                ToResponse(result.Workflow),
                statusCode: StatusCodes.Status201Created)
            : FromRuntimeStatus(context, result);
    }

    private static async Task<IResult> DecideAsync(
        long workflowId,
        DecideWorkflowRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!Enum.TryParse<WorkflowDecisionKind>(request.Decision, true, out var decision) ||
            !Enum.IsDefined(decision))
        {
            return ValidationProblem(context, ["Decision is invalid."]);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationProblem(context, ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = await service.DecideAsync(
            actor,
            workflowId,
            new DecideWorkflowCommand(
                decision,
                request.PayloadVersion,
                request.PayloadHash ?? string.Empty,
                rowVersion,
                request.Reason),
            cancellationToken);

        return result.Status == WorkflowOperationStatus.Success && result.Workflow is not null
            ? Results.Ok(ToResponse(result.Workflow))
            : FromRuntimeStatus(context, result);
    }

    private static async Task<IResult> OverrideAsync(
        long workflowId,
        EmergencyOverrideWorkflowRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationProblem(context, ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = await service.EmergencyOverrideAsync(
            actor,
            workflowId,
            new EmergencyOverrideWorkflowCommand(
                request.PayloadVersion,
                request.PayloadHash ?? string.Empty,
                rowVersion,
                request.Reason ?? string.Empty),
            cancellationToken);

        return result.Status == WorkflowOperationStatus.Success && result.Workflow is not null
            ? Results.Ok(ToResponse(result.Workflow))
            : FromRuntimeStatus(context, result);
    }

    private static async Task<IResult> ListPoliciesAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListPoliciesAsync(actor, cancellationToken);
        return result.Status == WorkflowAdministrationOperationStatus.Success
            ? Results.Ok(result.Policies.Select(ToResponse).ToArray())
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static async Task<IResult> CreatePolicyAsync(
        CreateWorkflowPolicyRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var definition = new WorkflowPolicyDefinition(
            request.PolicyKey ?? string.Empty,
            request.SubjectType ?? string.Empty,
            request.RequireMakerCheckerSeparation,
            (request.Routes ?? [])
                .Select(route => new WorkflowThresholdRoute(
                    route.MinimumAmountInclusive,
                    route.MaximumAmountExclusive,
                    (route.Steps ?? [])
                        .Select(step => new WorkflowApprovalStepDefinition(
                            step.Sequence,
                            step.RequiredPermission ?? string.Empty))
                        .ToArray()))
                .ToArray());

        var result = await service.CreatePolicyAsync(
            actor,
            new CreateWorkflowPolicyCommand(
                definition,
                request.EffectiveFromUtc,
                request.EffectiveToUtc),
            cancellationToken);

        return result.Status == WorkflowAdministrationOperationStatus.Success && result.Policy is not null
            ? Results.Json(ToResponse(result.Policy), statusCode: StatusCodes.Status201Created)
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static async Task<IResult> DeactivatePolicyAsync(
        long policyId,
        WorkflowPolicyStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationProblem(context, ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = await service.DeactivatePolicyAsync(
            actor,
            policyId,
            new DeactivateWorkflowPolicyCommand(
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        return result.Status == WorkflowAdministrationOperationStatus.Success && result.Policy is not null
            ? Results.Ok(ToResponse(result.Policy))
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static async Task<IResult> ListDelegationsAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListDelegationsAsync(actor, cancellationToken);
        return result.Status == WorkflowAdministrationOperationStatus.Success
            ? Results.Ok(result.Delegations.Select(ToResponse).ToArray())
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static async Task<IResult> CreateDelegationAsync(
        CreateWorkflowDelegationRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateDelegationAsync(
            actor,
            new CreateWorkflowDelegationCommand(
                request.DelegatorUserId,
                request.DelegateUserId,
                request.RequiredPermission ?? string.Empty,
                request.ValidFromUtc,
                request.ValidToUtc,
                request.Reason ?? string.Empty),
            cancellationToken);

        return result.Status == WorkflowAdministrationOperationStatus.Success &&
               result.Delegation is not null
            ? Results.Json(ToResponse(result.Delegation), statusCode: StatusCodes.Status201Created)
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static async Task<IResult> DeactivateDelegationAsync(
        long delegationId,
        WorkflowDelegationStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        WorkflowAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationProblem(context, ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = await service.DeactivateDelegationAsync(
            actor,
            delegationId,
            new DeactivateWorkflowDelegationCommand(
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        return result.Status == WorkflowAdministrationOperationStatus.Success &&
               result.Delegation is not null
            ? Results.Ok(ToResponse(result.Delegation))
            : FromAdministrationStatus(context, result.Status, result.Errors);
    }

    private static WorkflowResponse ToResponse(WorkflowSnapshot workflow) =>
        new(
            workflow.Id,
            workflow.PolicyKey,
            workflow.SubjectType,
            workflow.SubjectId,
            workflow.State.ToString(),
            workflow.Amount,
            workflow.MakerUserId,
            workflow.PayloadVersion,
            workflow.PayloadHash,
            workflow.CurrentStepSequence,
            workflow.RequireMakerCheckerSeparation,
            workflow.Steps.Select(step => new WorkflowStepResponse(
                step.Sequence,
                step.RequiredPermission,
                step.Decision?.ToString(),
                step.DecidedByUserId,
                step.DelegatedFromUserId,
                step.DecidedAtUtc,
                step.Reason)).ToArray(),
            Convert.ToBase64String(workflow.RowVersion));

    private static WorkflowPolicyResponse ToResponse(WorkflowPolicySnapshot policy) =>
        new(
            policy.Id,
            policy.Definition.PolicyKey,
            policy.Definition.SubjectType,
            policy.Definition.RequireMakerCheckerSeparation,
            policy.EffectiveFromUtc,
            policy.EffectiveToUtc,
            policy.IsActive,
            policy.Definition.Routes.Select(route => new WorkflowThresholdRouteRequest(
                route.MinimumAmountInclusive,
                route.MaximumAmountExclusive,
                route.Steps.Select(step => new WorkflowApprovalStepRequest(
                    step.Sequence,
                    step.RequiredPermission)).ToArray())).ToArray(),
            Convert.ToBase64String(policy.RowVersion));

    private static WorkflowDelegationResponse ToResponse(
        WorkflowDelegationAdministrationSnapshot delegation) =>
        new(
            delegation.Id,
            delegation.DelegatorUserId,
            delegation.DelegateUserId,
            delegation.RequiredPermission,
            delegation.ValidFromUtc,
            delegation.ValidToUtc,
            delegation.IsActive,
            delegation.Reason,
            Convert.ToBase64String(delegation.RowVersion));

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out WorkflowActor actor)
    {
        actor = default!;

        if (!long.TryParse(
                principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) ||
            !long.TryParse(
                principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        actor = new WorkflowActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static bool TryDecodeRowVersion(string? value, out byte[] rowVersion)
    {
        try
        {
            rowVersion = Convert.FromBase64String(value ?? string.Empty);
            return rowVersion.Length == 8;
        }
        catch (FormatException)
        {
            rowVersion = [];
            return false;
        }
    }

    private static IResult FromRuntimeStatus(
        HttpContext context,
        WorkflowOperationResult result) =>
        result.Status switch
        {
            WorkflowOperationStatus.Forbidden => Problem(
                context, 403, "PERMISSION_DENIED", "Permission denied",
                "The authenticated user is not permitted to perform this workflow action."),
            WorkflowOperationStatus.NotFound => Problem(
                context, 404, "WORKFLOW_NOT_FOUND", "Workflow not found",
                "The requested workflow is not available in the authenticated company."),
            WorkflowOperationStatus.ValidationFailed => ValidationProblem(context, result.Errors),
            WorkflowOperationStatus.ConcurrencyConflict => Problem(
                context, 409, "CONCURRENCY_CONFLICT", "Concurrency conflict",
                "The workflow changed after it was loaded. Reload and retry."),
            WorkflowOperationStatus.StalePayload => Problem(
                context, 409, "WORKFLOW_STALE_PAYLOAD", "Stale approval payload",
                string.Join(" ", result.Errors)),
            WorkflowOperationStatus.InvalidState => Problem(
                context, 409, "WORKFLOW_INVALID_STATE", "Invalid workflow state",
                string.Join(" ", result.Errors)),
            WorkflowOperationStatus.Conflict => Problem(
                context, 409, "WORKFLOW_CONFLICT", "Workflow conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown workflow operation status.")
        };

    private static IResult FromAdministrationStatus(
        HttpContext context,
        WorkflowAdministrationOperationStatus status,
        IReadOnlyList<string> errors) =>
        status switch
        {
            WorkflowAdministrationOperationStatus.Forbidden => Problem(
                context, 403, "PERMISSION_DENIED", "Permission denied",
                "The authenticated user is not permitted to administer workflow controls."),
            WorkflowAdministrationOperationStatus.ValidationFailed => ValidationProblem(context, errors),
            WorkflowAdministrationOperationStatus.NotFound => Problem(
                context, 404, "WORKFLOW_RESOURCE_NOT_FOUND", "Workflow resource not found",
                "The requested workflow policy or delegation is not available in the authenticated company."),
            WorkflowAdministrationOperationStatus.Duplicate => Problem(
                context, 409, "DUPLICATE_WORKFLOW_RESOURCE", "Duplicate workflow resource",
                "A workflow resource with the same controlled identity already exists."),
            WorkflowAdministrationOperationStatus.ConcurrencyConflict => Problem(
                context, 409, "CONCURRENCY_CONFLICT", "Concurrency conflict",
                "The workflow administration resource changed after it was loaded. Reload and retry."),
            WorkflowAdministrationOperationStatus.InvalidReference => Problem(
                context, 400, "INVALID_REFERENCE", "Invalid reference",
                "A referenced workflow user or permission is invalid for the authenticated company."),
            WorkflowAdministrationOperationStatus.Conflict => Problem(
                context, 409, "WORKFLOW_POLICY_CONFLICT", "Workflow policy conflict",
                "The requested policy or delegation overlaps an active controlled interval."),
            _ => throw new InvalidOperationException("Unknown workflow administration operation status.")
        };

    private static IResult ValidationProblem(HttpContext context, IReadOnlyList<string> errors) =>
        Problem(
            context,
            400,
            "VALIDATION_FAILED",
            "Validation failed",
            string.Join(" ", errors),
            errors);

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            401,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();
}
