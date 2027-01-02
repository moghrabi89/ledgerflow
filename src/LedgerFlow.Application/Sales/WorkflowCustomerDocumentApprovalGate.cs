using System.Globalization;
using LedgerFlow.Application.Workflow;

namespace LedgerFlow.Application.Sales;

public sealed class WorkflowCustomerDocumentApprovalGate(WorkflowApprovalGate gate) : ICustomerDocumentApprovalGate
{
    public const string PostingPolicyKey = "customer-document-post";
    public const string SubjectType = "CustomerDocument";

    public static WorkflowPayloadBinding Binding(CustomerDocumentSnapshot document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return WorkflowPayloadBindingFactory.Create(
            document.RowVersion,
            [
                document.Fingerprint,
                document.Kind.ToString(),
                document.Settlement.ToString(),
                document.CustomerPartyId.ToString(CultureInfo.InvariantCulture),
                document.SettlementAccountId.ToString(CultureInfo.InvariantCulture),
                document.GrossAmount.ToString("0.000000", CultureInfo.InvariantCulture),
                document.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ]);
    }

    public async Task<CustomerDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        CustomerDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!await gate.IsPolicyRequiredAsync(companyId, PostingPolicyKey, occurredAtUtc, cancellationToken))
        {
            return new CustomerDocumentApprovalResult(true, null);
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
            ? new CustomerDocumentApprovalResult(true, null)
            : new CustomerDocumentApprovalResult(
                false,
                result.Message ?? "Customer document posting requires an approved maker/checker workflow.");
    }
}
