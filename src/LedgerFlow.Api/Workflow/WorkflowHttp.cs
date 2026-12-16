using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Workflow;

public static class WorkflowHttp
{
    public static WorkflowResponse ToResponse(WorkflowSnapshot workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);

        return new WorkflowResponse(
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
    }
}
