using System.Globalization;
using LedgerFlow.Application.Workflow;

namespace LedgerFlow.Application.Purchasing;

public sealed class WorkflowSupplierDocumentApprovalGate(WorkflowApprovalGate gate) : ISupplierDocumentApprovalGate
{
    public const string PostingPolicyKey = "supplier-document-post";
    public const string SubjectType = "SupplierDocument";

    public static WorkflowPayloadBinding Binding(SupplierDocumentSnapshot document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return WorkflowPayloadBindingFactory.Create(
            document.RowVersion,
            [
                document.Fingerprint,
                document.Kind.ToString(),
                document.Settlement.ToString(),
                document.SupplierPartyId.ToString(CultureInfo.InvariantCulture),
                document.SettlementAccountId.ToString(CultureInfo.InvariantCulture),
                document.GrossAmount.ToString("0.000000", CultureInfo.InvariantCulture),
                document.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ]);
    }

    public async Task<SupplierDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        SupplierDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!await gate.IsPolicyRequiredAsync(companyId, PostingPolicyKey, occurredAtUtc, cancellationToken))
        {
            return new SupplierDocumentApprovalResult(true, null);
        }

        var result = await gate.CheckAsync(
            companyId,
            PostingPolicyKey,
            SubjectType,
            document.Id,
            Binding(document),
            cancellationToken,
            requiredAmount: document.GrossAmount);

        return result.Status == WorkflowApprovalGateStatus.Approved
            ? new SupplierDocumentApprovalResult(true, null)
            : new SupplierDocumentApprovalResult(
                false,
                result.Message ?? "Supplier document posting requires an approved maker/checker workflow.");
    }
}
