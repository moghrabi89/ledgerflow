using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Workflow;

public sealed record WorkflowPayloadBinding(
    long PayloadVersion,
    string PayloadHash);

public static class WorkflowPayloadBindingFactory
{
    public static WorkflowPayloadBinding Create(
        byte[] rowVersion,
        IReadOnlyList<string?> canonicalParts)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        ArgumentNullException.ThrowIfNull(canonicalParts);

        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Workflow payload binding requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var rawVersion = BinaryPrimitives.ReadUInt64BigEndian(rowVersion);
        var payloadVersion = (long)(rawVersion % (ulong)long.MaxValue) + 1L;
        var canonicalJson = JsonSerializer.Serialize(canonicalParts);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));

        return new WorkflowPayloadBinding(
            payloadVersion,
            Convert.ToHexString(hash).ToLowerInvariant());
    }
}

public enum WorkflowApprovalGateStatus
{
    NotRequired = 0,
    Approved = 1,
    Missing = 2,
    Pending = 3,
    Rejected = 4,
    Returned = 5,
    Stale = 6,
    Conflict = 7
}

public sealed record WorkflowApprovalGateResult(
    WorkflowApprovalGateStatus Status,
    WorkflowSnapshot? Workflow,
    string? Message);

public sealed class WorkflowApprovalGate(IWorkflowStore store)
{
    public async Task<bool> IsPolicyRequiredAsync(
        long companyId,
        string policyKey,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        var policy = await store.GetEffectivePolicyAsync(
            companyId,
            policyKey,
            occurredAtUtc,
            cancellationToken);
        return policy is not null;
    }

    public async Task<WorkflowApprovalGateResult> CheckAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        WorkflowPayloadBinding binding,
        CancellationToken cancellationToken,
        decimal? requiredAmount = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectType);
        ArgumentNullException.ThrowIfNull(binding);

        var workflow = await store.FindLatestBySubjectAsync(
            companyId,
            policyKey,
            subjectType,
            subjectId,
            cancellationToken);

        if (workflow is null)
        {
            return new(
                WorkflowApprovalGateStatus.Missing,
                null,
                "No approval workflow exists for the current payload.");
        }

        if (workflow.PayloadVersion != binding.PayloadVersion ||
            !string.Equals(
                workflow.PayloadHash,
                binding.PayloadHash,
                StringComparison.OrdinalIgnoreCase))
        {
            return new(
                WorkflowApprovalGateStatus.Stale,
                workflow,
                "The latest workflow approval is bound to an older payload.");
        }

        if (workflow.State == WorkflowState.Approved &&
            requiredAmount.HasValue &&
            workflow.Amount < requiredAmount.Value)
        {
            return new(
                WorkflowApprovalGateStatus.Conflict,
                workflow,
                $"Approved workflow amount ({workflow.Amount}) is less than the required transaction amount ({requiredAmount.Value}).");
        }

        return workflow.State switch
        {
            WorkflowState.Approved => new(
                WorkflowApprovalGateStatus.Approved,
                workflow,
                null),
            WorkflowState.Submitted => new(
                WorkflowApprovalGateStatus.Pending,
                workflow,
                "The workflow is still awaiting approval."),
            WorkflowState.Rejected => new(
                WorkflowApprovalGateStatus.Rejected,
                workflow,
                "The workflow was rejected and must be resubmitted after correction."),
            WorkflowState.Returned => new(
                WorkflowApprovalGateStatus.Returned,
                workflow,
                "The workflow was returned for rework and must be resubmitted."),
            _ => new(
                WorkflowApprovalGateStatus.Conflict,
                workflow,
                $"Workflow state {workflow.State} cannot authorize this operation.")
        };
    }
}
