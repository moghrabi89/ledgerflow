namespace LedgerFlow.Contracts;

public sealed record WorkflowStepResponse(
    int Sequence,
    string RequiredPermission,
    string? Decision,
    long? DecidedByUserId,
    long? DelegatedFromUserId,
    DateTime? DecidedAtUtc,
    string? Reason);

public sealed record WorkflowResponse(
    long Id,
    string PolicyKey,
    string SubjectType,
    long SubjectId,
    string State,
    decimal Amount,
    long MakerUserId,
    long PayloadVersion,
    string PayloadHash,
    int CurrentStepSequence,
    bool RequireMakerCheckerSeparation,
    IReadOnlyList<WorkflowStepResponse> Steps,
    string RowVersion);

public sealed record SubmitWorkflowRequest(
    string PolicyKey,
    string SubjectType,
    long SubjectId,
    decimal Amount,
    long PayloadVersion,
    string PayloadHash);

public sealed record DecideWorkflowRequest(
    string Decision,
    long PayloadVersion,
    string PayloadHash,
    string RowVersion,
    string? Reason);

public sealed record EmergencyOverrideWorkflowRequest(
    long PayloadVersion,
    string PayloadHash,
    string RowVersion,
    string Reason);

public sealed record WorkflowApprovalStepRequest(
    int Sequence,
    string RequiredPermission);

public sealed record WorkflowThresholdRouteRequest(
    decimal MinimumAmountInclusive,
    decimal? MaximumAmountExclusive,
    IReadOnlyList<WorkflowApprovalStepRequest> Steps);

public sealed record CreateWorkflowPolicyRequest(
    string PolicyKey,
    string SubjectType,
    bool RequireMakerCheckerSeparation,
    DateTime EffectiveFromUtc,
    DateTime? EffectiveToUtc,
    IReadOnlyList<WorkflowThresholdRouteRequest> Routes);

public sealed record WorkflowPolicyResponse(
    long Id,
    string PolicyKey,
    string SubjectType,
    bool RequireMakerCheckerSeparation,
    DateTime EffectiveFromUtc,
    DateTime? EffectiveToUtc,
    bool IsActive,
    IReadOnlyList<WorkflowThresholdRouteRequest> Routes,
    string RowVersion);

public sealed record WorkflowPolicyStateChangeRequest(
    string Reason,
    string RowVersion);

public sealed record CreateWorkflowDelegationRequest(
    long DelegatorUserId,
    long DelegateUserId,
    string RequiredPermission,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    string Reason);

public sealed record WorkflowDelegationResponse(
    long Id,
    long DelegatorUserId,
    long DelegateUserId,
    string RequiredPermission,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    bool IsActive,
    string Reason,
    string RowVersion);

public sealed record WorkflowDelegationStateChangeRequest(
    string Reason,
    string RowVersion);
