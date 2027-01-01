using System.Globalization;
using LedgerFlow.Application.Workflow;

namespace LedgerFlow.Application.Sales;

public sealed class WorkflowSalesOrderApprovalGate(WorkflowApprovalGate gate) : ISalesOrderApprovalGate
{
    public const string ApprovalPolicyKey = "sales-order-approve";
    public const string SubjectType = "SalesOrder";

    public static WorkflowPayloadBinding Binding(SalesOrderSnapshot order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return WorkflowPayloadBindingFactory.Create(
            order.RowVersion,
            [
                order.OrderNo,
                order.CustomerPartyId.ToString(CultureInfo.InvariantCulture),
                order.CurrencyCode,
                order.GrossTotal.ToString("0.000000", CultureInfo.InvariantCulture),
                order.Lines.Count.ToString(CultureInfo.InvariantCulture)
            ]);
    }

    public async Task<SalesOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        SalesOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (!await gate.IsPolicyRequiredAsync(companyId, ApprovalPolicyKey, occurredAtUtc, cancellationToken))
        {
            return new SalesOrderApprovalResult(true, null);
        }

        var result = await gate.CheckAsync(
            companyId,
            ApprovalPolicyKey,
            SubjectType,
            order.Id,
            Binding(order),
            cancellationToken,
            requiredAmount: order.GrossTotal);

        return result.Status == WorkflowApprovalGateStatus.Approved
            ? new SalesOrderApprovalResult(true, null)
            : new SalesOrderApprovalResult(false, result.Message ?? "Sales order approval requires an approved workflow.");
    }
}
