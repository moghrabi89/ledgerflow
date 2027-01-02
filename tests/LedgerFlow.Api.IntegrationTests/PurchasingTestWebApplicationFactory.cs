using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Purchasing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PurchasingTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestPurchasingOperationsStore OperationsStore { get; } = new();

    public TestSupplierDocumentStore DocumentStore { get; } = new();

    public TestSupplierSettlementStore SettlementStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPurchasingOperationsStore>();
            services.AddSingleton<IPurchasingOperationsStore>(OperationsStore);
            services.RemoveAll<IPurchaseOrderApprovalGate>();
            services.AddSingleton<IPurchaseOrderApprovalGate, AlwaysApprovedPurchaseOrderGate>();
            services.RemoveAll<ISupplierDocumentStore>();
            services.AddSingleton<ISupplierDocumentStore>(DocumentStore);
            services.RemoveAll<ISupplierDocumentApprovalGate>();
            services.AddSingleton<ISupplierDocumentApprovalGate, AlwaysApprovedSupplierDocumentGate>();
            services.RemoveAll<ISupplierSettlementStore>();
            services.AddSingleton<ISupplierSettlementStore>(SettlementStore);
        });
    }
}

public sealed class AlwaysApprovedPurchaseOrderGate : IPurchaseOrderApprovalGate
{
    public Task<PurchaseOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        PurchaseOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken) =>
        Task.FromResult(new PurchaseOrderApprovalResult(true, null));
}

public sealed class AlwaysApprovedSupplierDocumentGate : ISupplierDocumentApprovalGate
{
    public Task<SupplierDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        SupplierDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken) =>
        Task.FromResult(new SupplierDocumentApprovalResult(true, null));
}

public sealed class TestPurchasingOperationsStore : IPurchasingOperationsStore
{
    public const string DuplicateNumber = "DUPLICATE";

    private readonly object _gate = new();
    private readonly Dictionary<long, SupplierPurchasingProfileSnapshot> _profiles = [];
    private readonly Dictionary<long, PurchaseRequisitionSnapshot> _requisitions = [];
    private readonly Dictionary<long, PurchaseOrderSnapshot> _orders = [];
    private readonly List<PurchaseRequisitionAction> _requisitionActions = [];
    private readonly List<PurchaseOrderAction> _orderActions = [];
    private long _nextId = 100;
    private long _version = 1;

    public IReadOnlyList<PurchaseRequisitionAction> RequisitionActions
    {
        get
        {
            lock (_gate)
            {
                return _requisitionActions.ToArray();
            }
        }
    }

    public IReadOnlyList<PurchaseOrderAction> OrderActions
    {
        get
        {
            lock (_gate)
            {
                return _orderActions.ToArray();
            }
        }
    }

    public Task<IReadOnlyList<PurchaseRequisitionSnapshot>> ListRequisitionsAsync(
        long companyId,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PurchaseRequisitionSnapshot>>(
                _requisitions.Values.OrderByDescending(x => x.RequestDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<IReadOnlyList<PurchaseOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? supplierPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var query = _orders.Values.AsEnumerable();
            if (supplierPartyId.HasValue)
            {
                query = query.Where(x => x.SupplierPartyId == supplierPartyId.Value);
            }

            return Task.FromResult<IReadOnlyList<PurchaseOrderSnapshot>>(
                query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<PurchasingResult<SupplierPurchasingProfileSnapshot>> SaveProfileAsync(
        PurchasingActor actor,
        SaveSupplierPurchasingProfileCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _profiles.TryGetValue(command.PartyId, out var existing);
            if ((existing is null) != (command.ExpectedRowVersion is null) ||
                (existing is not null && !existing.RowVersion.SequenceEqual(command.ExpectedRowVersion!)))
            {
                return Task.FromResult(Failure<SupplierPurchasingProfileSnapshot>(
                    PurchasingOperationStatus.ConcurrencyConflict,
                    PurchasingIssueCodes.ConcurrencyConflict,
                    "The profile rowversion is missing or stale."));
            }

            var saved = new SupplierPurchasingProfileSnapshot(
                existing?.Id ?? NextId(),
                command.PartyId,
                command.Origin,
                command.DefaultCurrencyCode,
                command.PaymentTermsNetDays,
                command.CreditLimit,
                command.DefaultMatchingMode,
                command.OverReceiptPercent,
                command.UnderReceiptPercent,
                command.PriceVariancePercent,
                command.IsActive,
                NextVersion());
            _profiles[command.PartyId] = saved;
            return Task.FromResult(Success(saved));
        }
    }

    public Task<SupplierPurchasingProfileSnapshot?> GetProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_profiles.GetValueOrDefault(partyId));
        }
    }

    public Task<PurchasingResult<PurchaseRequisitionSnapshot>> CreateRequisitionAsync(
        PurchasingActor actor,
        CreatePurchaseRequisitionCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.RequisitionNo == DuplicateNumber)
            {
                return Task.FromResult(Failure<PurchaseRequisitionSnapshot>(
                    PurchasingOperationStatus.Duplicate,
                    PurchasingIssueCodes.DuplicateNumber,
                    "The requisition number already exists."));
            }

            var requisition = new PurchaseRequisitionSnapshot(
                NextId(),
                command.RequisitionNo,
                command.RequestDate,
                PurchaseRequisitionStatus.Draft,
                command.Description,
                actor.UserId,
                command.Lines,
                NextVersion());
            _requisitions[requisition.Id] = requisition;
            return Task.FromResult(Success(requisition));
        }
    }

    public Task<PurchaseRequisitionSnapshot?> GetRequisitionAsync(
        long companyId,
        long requisitionId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_requisitions.GetValueOrDefault(requisitionId));
        }
    }

    public Task<PurchasingResult<PurchaseRequisitionSnapshot>> ChangeRequisitionAsync(
        PurchasingActor actor,
        long requisitionId,
        PurchaseRequisitionAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_requisitions.TryGetValue(requisitionId, out var requisition))
            {
                return Task.FromResult(Failure<PurchaseRequisitionSnapshot>(
                    PurchasingOperationStatus.NotFound,
                    PurchasingIssueCodes.ResourceNotFound,
                    "The purchase requisition was not found."));
            }

            if (!requisition.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(Failure<PurchaseRequisitionSnapshot>(
                    PurchasingOperationStatus.ConcurrencyConflict,
                    PurchasingIssueCodes.ConcurrencyConflict,
                    "The requisition rowversion is stale."));
            }

            _requisitionActions.Add(action);
            var changed = requisition with
            {
                Status = action switch
                {
                    PurchaseRequisitionAction.Submit => PurchaseRequisitionStatus.PendingApproval,
                    PurchaseRequisitionAction.Approve => PurchaseRequisitionStatus.Approved,
                    PurchaseRequisitionAction.Reject => PurchaseRequisitionStatus.Rejected,
                    PurchaseRequisitionAction.ReturnToDraft => PurchaseRequisitionStatus.Draft,
                    _ => PurchaseRequisitionStatus.Cancelled
                },
                RowVersion = NextVersion()
            };
            _requisitions[requisitionId] = changed;
            return Task.FromResult(Success(changed));
        }
    }

    public Task<PurchasingResult<PurchaseOrderSnapshot>> CreateOrderAsync(
        PurchasingActor actor,
        CreatePurchaseOrderCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.OrderNo == DuplicateNumber)
            {
                return Task.FromResult(Failure<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.Duplicate,
                    PurchasingIssueCodes.DuplicateNumber,
                    "The order number already exists."));
            }

            var lines = command.Lines
                .Select(line => new PurchaseOrderLineSnapshot(
                    NextId(),
                    line.LineNo,
                    line.Description,
                    line.AccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    decimal.Round(line.Quantity * line.UnitPrice, 3, MidpointRounding.AwayFromZero),
                    0m,
                    0m))
                .ToArray();
            var order = new PurchaseOrderSnapshot(
                NextId(),
                command.OrderNo,
                command.SupplierPartyId,
                command.PurchaseRequisitionId,
                command.OrderDate,
                command.ExpectedDate,
                "JOD",
                PurchaseOrderStatus.Draft,
                PurchaseMatchingMode.ThreeWay,
                new PurchaseMatchTolerance(5m, 5m, 2m),
                actor.UserId,
                lines.Sum(line => line.Amount),
                lines,
                NextVersion());
            _orders[order.Id] = order;
            return Task.FromResult(Success(order));
        }
    }

    public Task<PurchaseOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_orders.GetValueOrDefault(orderId));
        }
    }

    public Task<PurchasingResult<PurchaseOrderSnapshot>> ChangeOrderAsync(
        PurchasingActor actor,
        long orderId,
        PurchaseOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order))
            {
                return Task.FromResult(Failure<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.NotFound,
                    PurchasingIssueCodes.ResourceNotFound,
                    "The purchase order was not found."));
            }

            if (!order.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(Failure<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.ConcurrencyConflict,
                    PurchasingIssueCodes.ConcurrencyConflict,
                    "The order rowversion is stale."));
            }

            _orderActions.Add(action);
            var changed = order with
            {
                Status = action switch
                {
                    PurchaseOrderAction.Submit => PurchaseOrderStatus.PendingApproval,
                    PurchaseOrderAction.Approve => PurchaseOrderStatus.Approved,
                    PurchaseOrderAction.ReturnToDraft => PurchaseOrderStatus.Draft,
                    PurchaseOrderAction.Issue => PurchaseOrderStatus.Issued,
                    PurchaseOrderAction.Close => PurchaseOrderStatus.Closed,
                    _ => PurchaseOrderStatus.Cancelled
                },
                RowVersion = NextVersion()
            };
            _orders[orderId] = changed;
            return Task.FromResult(Success(changed));
        }
    }

    public Task<PurchasingResult<GoodsReceiptSnapshot>> RecordReceiptAsync(
        PurchasingActor actor,
        RecordGoodsReceiptCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(command.PurchaseOrderId, out var order))
            {
                return Task.FromResult(Failure<GoodsReceiptSnapshot>(
                    PurchasingOperationStatus.NotFound,
                    PurchasingIssueCodes.ResourceNotFound,
                    "The purchase order was not found."));
            }

            if (!order.RowVersion.SequenceEqual(command.ExpectedOrderRowVersion))
            {
                return Task.FromResult(Failure<GoodsReceiptSnapshot>(
                    PurchasingOperationStatus.ConcurrencyConflict,
                    PurchasingIssueCodes.ConcurrencyConflict,
                    "The order rowversion is stale."));
            }

            if (order.Status != PurchaseOrderStatus.Issued)
            {
                return Task.FromResult(Failure<GoodsReceiptSnapshot>(
                    PurchasingOperationStatus.LifecycleConflict,
                    PurchasingIssueCodes.ReceiptRejected,
                    "Goods can be received only against an issued purchase order."));
            }

            return Task.FromResult(Success(new GoodsReceiptSnapshot(
                NextId(),
                command.ReceiptNo,
                command.PurchaseOrderId,
                command.ReceiptDate,
                PurchaseOrderStatus.PartiallyReceived,
                command.Lines)));
        }
    }

    private static PurchasingResult<T> Success<T>(T value) =>
        new(PurchasingOperationStatus.Success, value, []);

    private static PurchasingResult<T> Failure<T>(PurchasingOperationStatus status, string code, string message)
        where T : class =>
        new(status, null, [new PurchasingIssue(code, message)]);

    private long NextId() => ++_nextId;

    private byte[] NextVersion() => BitConverter.GetBytes(++_version);
}

public sealed class TestSupplierDocumentStore : ISupplierDocumentStore
{
    public const string DuplicateInvoiceNumber = "INV-DUPLICATE";
    public static readonly DateOnly LockedPostingDate = new(2026, 1, 1);

    private readonly object _gate = new();
    private readonly Dictionary<long, SupplierDocumentSnapshot> _documents = [];
    private long _nextId = 500;
    private long _version = 1;

    public Task<IReadOnlyList<SupplierDocumentSnapshot>> ListAsync(
        long companyId,
        long? supplierPartyId,
        SupplierDocumentStatus? status,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var query = _documents.Values.AsEnumerable();
            if (supplierPartyId.HasValue)
            {
                query = query.Where(x => x.SupplierPartyId == supplierPartyId.Value);
            }

            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return Task.FromResult<IReadOnlyList<SupplierDocumentSnapshot>>(
                query.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<SupplierDocumentResult<SupplierDocumentSnapshot>> CreateDraftAsync(
        PurchasingActor actor,
        CreateSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.SupplierInvoiceNumber == DuplicateInvoiceNumber)
            {
                return Task.FromResult(new SupplierDocumentResult<SupplierDocumentSnapshot>(
                    SupplierDocumentOperationStatus.Duplicate,
                    null,
                    [new SupplierDocumentIssue(SupplierDocumentIssueCodes.DuplicateSupplierInvoice, "The supplier invoice number already exists for the supplier.")]));
            }

            var document = new SupplierDocumentSnapshot(
                ++_nextId,
                command.SupplierPartyId,
                command.Kind,
                command.Settlement,
                command.SupplierInvoiceNumber,
                command.SupplierInvoiceNumber.ToUpperInvariant(),
                "FINGERPRINT",
                command.InvoiceDate,
                command.InvoiceDate.AddDays(30),
                command.OriginalSupplierDocumentId,
                command.PurchaseOrderId,
                command.SettlementAccountId,
                "JOD",
                command.Lines.Sum(line => line.Amount),
                SupplierDocumentStatus.Draft,
                null,
                BitConverter.GetBytes(++_version));
            _documents[document.Id] = document;
            return Task.FromResult(new SupplierDocumentResult<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.Success,
                document,
                []));
        }
    }

    public Task<SupplierDocumentSnapshot?> GetAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_documents.GetValueOrDefault(documentId));
        }
    }

    public Task<SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        PurchasingActor actor,
        long documentId,
        PostSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.PostingDate == LockedPostingDate)
            {
                return Task.FromResult(new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    SupplierDocumentOperationStatus.PeriodLocked,
                    null,
                    [new SupplierDocumentIssue("PERIOD_LOCKED", "The accounting period of the posting date is locked.")]));
            }

            var document = _documents[documentId];
            _documents[documentId] = document with
            {
                Status = SupplierDocumentStatus.Posted,
                JournalEntryId = 9001,
                RowVersion = BitConverter.GetBytes(++_version)
            };
            return Task.FromResult(new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                SupplierDocumentOperationStatus.Success,
                new TaxDocumentPostOutcomeSnapshot(
                    9001,
                    "PI-2026-000001",
                    command.PostingDate,
                    116.000m,
                    116.000m,
                    100.000m,
                    16.000m,
                    116.000m,
                    1,
                    actor.UserId,
                    actor.OccurredAtUtc),
                []));
        }
    }

    public Task<SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        PurchasingActor actor,
        long documentId,
        ReverseSupplierDocumentCommand command,
        CancellationToken cancellationToken) =>
        Task.FromResult(new SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
            SupplierDocumentOperationStatus.Success,
            new TaxDocumentReversalOutcomeSnapshot(
                9001,
                "PI-2026-000001",
                9002,
                "RX-2026-000001",
                command.PostingDate,
                116.000m,
                116.000m,
                1,
                command.Reason,
                actor.UserId,
                actor.OccurredAtUtc),
            []));
}

public sealed class TestSupplierSettlementStore : ISupplierSettlementStore
{
    public const decimal RejectedAmount = 999m;
    public const long MissingAllocationId = 99;

    public Task<SupplierSettlementResult<SupplierAllocationSnapshot>> AllocateAsync(
        PurchasingActor actor,
        AllocateSupplierSettlementCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Amount == RejectedAmount)
        {
            return Task.FromResult(new SupplierSettlementResult<SupplierAllocationSnapshot>(
                SupplierSettlementOperationStatus.LifecycleConflict,
                null,
                [new SupplierSettlementIssue(SupplierSettlementIssueCodes.AllocationRejected, "The allocation exceeds the open amount.")]));
        }

        return Task.FromResult(new SupplierSettlementResult<SupplierAllocationSnapshot>(
            SupplierSettlementOperationStatus.Success,
            new SupplierAllocationSnapshot(
                700,
                10,
                command.SupplierDocumentId,
                command.SourceKind,
                command.SourceKind == SupplierSettlementSourceKind.Payment ? command.SourceId : null,
                command.SourceKind == SupplierSettlementSourceKind.CreditNote ? command.SourceId : null,
                command.Amount,
                command.AllocationDate,
                SupplierAllocationStatus.Active,
                null,
                BitConverter.GetBytes(2L)),
            []));
    }

    public Task<SupplierSettlementResult<SupplierAllocationSnapshot>> ReleaseAsync(
        PurchasingActor actor,
        long allocationId,
        ReleaseSupplierAllocationCommand command,
        CancellationToken cancellationToken)
    {
        if (allocationId == MissingAllocationId)
        {
            return Task.FromResult(new SupplierSettlementResult<SupplierAllocationSnapshot>(
                SupplierSettlementOperationStatus.NotFound,
                null,
                [new SupplierSettlementIssue(SupplierSettlementIssueCodes.ResourceNotFound, "The allocation was not found.")]));
        }

        return Task.FromResult(new SupplierSettlementResult<SupplierAllocationSnapshot>(
            SupplierSettlementOperationStatus.Success,
            new SupplierAllocationSnapshot(
                allocationId,
                10,
                500,
                SupplierSettlementSourceKind.Payment,
                31,
                null,
                40.000m,
                new DateOnly(2026, 12, 10),
                SupplierAllocationStatus.Released,
                command.ReleasedOn,
                BitConverter.GetBytes(3L)),
            []));
    }

    public Task<PayablesAgingReport> AgingAsync(
        long companyId,
        PayablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        var totals = new PayablesAgingTotals(60m, 40m, 0m, 0m, 0m);
        var document = new PayablesOpenDocumentLine(
            500,
            "INV-1",
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 12, 1),
            100m,
            100m,
            PayablesAgingBucket.Overdue1To30);
        return Task.FromResult(new PayablesAgingReport(
            query.AsOfDate,
            totals,
            0m,
            0m,
            100m,
            100m,
            0m,
            [
                new PayablesAgingRow(
                    query.SupplierPartyId ?? 10,
                    "S-001",
                    "Supplier One",
                    totals,
                    0m,
                    0m,
                    100m,
                    100m,
                    0m,
                    [document])
            ]));
    }
}
