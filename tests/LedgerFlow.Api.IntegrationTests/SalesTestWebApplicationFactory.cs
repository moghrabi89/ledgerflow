using LedgerFlow.Api.Security;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Sales;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SalesTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public SalesTestWebApplicationFactory()
    {
        var passwordHasher = new AspNetPasswordHashService();
        SalesIdentityStore = new SalesTestSecurityIdentityStore(Store, passwordHasher);
    }

    public SalesTestSecurityIdentityStore SalesIdentityStore { get; }

    public TestSalesOperationsStore OperationsStore { get; } = new();

    public TestCustomerDocumentStore DocumentStore { get; } = new();

    public TestCustomerSettlementStore SettlementStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IUserIdentityStore>();
            services.AddSingleton<IUserIdentityStore>(SalesIdentityStore);
            services.RemoveAll<ISalesOperationsStore>();
            services.AddSingleton<ISalesOperationsStore>(OperationsStore);
            services.RemoveAll<ISalesOrderApprovalGate>();
            services.AddSingleton<ISalesOrderApprovalGate, AlwaysApprovedSalesOrderGate>();
            services.RemoveAll<ICustomerDocumentStore>();
            services.AddSingleton<ICustomerDocumentStore>(DocumentStore);
            services.RemoveAll<ICustomerDocumentApprovalGate>();
            services.AddSingleton<ICustomerDocumentApprovalGate, AlwaysApprovedCustomerDocumentGate>();
            services.RemoveAll<ICustomerSettlementStore>();
            services.AddSingleton<ICustomerSettlementStore>(SettlementStore);
        });
    }
}

public sealed class SalesTestSecurityIdentityStore : IUserIdentityStore
{
    private readonly IUserIdentityStore _inner;
    private readonly Dictionary<long, SecurityUser> _salesUsers;

    public SalesTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
    {
        _inner = inner;
        _salesUsers = new Dictionary<long, SecurityUser>
        {
            [101] = new(
                101,
                1,
                "sales-admin",
                "Sales Administrator",
                passwordHasher.HashPassword("Sales-Admin-2026!"),
                true,
                0,
                null,
                [
                    PermissionKeys.SalesProfileView,
                    PermissionKeys.SalesProfileManage,
                    PermissionKeys.SalesQuotationsView,
                    PermissionKeys.SalesQuotationsCreate,
                    PermissionKeys.SalesQuotationsApprove,
                    PermissionKeys.SalesOrdersView,
                    PermissionKeys.SalesOrdersCreate,
                    PermissionKeys.SalesOrdersApprove,
                    PermissionKeys.SalesDocumentsView,
                    PermissionKeys.SalesDocumentsCreate,
                    PermissionKeys.SalesDocumentsPost,
                    PermissionKeys.SalesDocumentsReverse,
                    PermissionKeys.SalesSettlementsManage,
                    PermissionKeys.SalesAgingView
                ]),
            [102] = new(
                102,
                1,
                "sales-approver",
                "Sales Approver",
                passwordHasher.HashPassword("Sales-Approver-2026!"),
                true,
                0,
                null,
                [
                    PermissionKeys.SalesProfileView,
                    PermissionKeys.SalesQuotationsView,
                    PermissionKeys.SalesQuotationsApprove,
                    PermissionKeys.SalesOrdersView,
                    PermissionKeys.SalesOrdersApprove,
                    PermissionKeys.SalesDocumentsView
                ])
        };
    }

    public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
    {
        var local = _salesUsers.Values.SingleOrDefault(
            user => string.Equals(user.Username, username, StringComparison.Ordinal));
        return local is not null
            ? Task.FromResult<SecurityUser?>(local)
            : _inner.FindByUsernameAsync(username, cancellationToken);
    }

    public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
        _salesUsers.TryGetValue(userId, out var user)
            ? Task.FromResult<SecurityUser?>(user)
            : _inner.FindByIdAsync(userId, cancellationToken);

    public Task<AuthenticationFailureState> RecordFailedLoginAsync(
        long userId,
        int maxFailedAccessAttempts,
        TimeSpan lockoutDuration,
        DateTime nowUtc,
        CancellationToken cancellationToken) =>
        _salesUsers.ContainsKey(userId)
            ? Task.FromResult(new AuthenticationFailureState(1, null, false))
            : _inner.RecordFailedLoginAsync(userId, maxFailedAccessAttempts, lockoutDuration, nowUtc, cancellationToken);

    public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken) =>
        _salesUsers.ContainsKey(userId)
            ? Task.CompletedTask
            : _inner.RecordSuccessfulLoginAsync(userId, nowUtc, cancellationToken);

    public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken) =>
        _salesUsers.ContainsKey(userId)
            ? Task.CompletedTask
            : _inner.UpdatePasswordHashAsync(userId, passwordHash, cancellationToken);

    public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken) =>
        _inner.WriteSecurityAuditAsync(auditEntry, cancellationToken);
}

public sealed class AlwaysApprovedSalesOrderGate : ISalesOrderApprovalGate
{
    public Task<SalesOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        SalesOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken) =>
        Task.FromResult(new SalesOrderApprovalResult(true, null));
}

public sealed class AlwaysApprovedCustomerDocumentGate : ICustomerDocumentApprovalGate
{
    public Task<CustomerDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        CustomerDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken) =>
        Task.FromResult(new CustomerDocumentApprovalResult(true, null));
}

public sealed class TestSalesOperationsStore : ISalesOperationsStore
{
    public const string DuplicateNumber = "DUPLICATE";

    private readonly object _gate = new();
    private readonly Dictionary<long, CustomerSalesProfileSnapshot> _profiles = [];
    private readonly Dictionary<long, SalesQuotationSnapshot> _quotations = [];
    private readonly Dictionary<long, SalesOrderSnapshot> _orders = [];
    private readonly List<SalesQuotationAction> _quotationActions = [];
    private readonly List<SalesOrderAction> _orderActions = [];
    private long _nextId = 100;
    private long _version = 1;

    public IReadOnlyList<SalesQuotationAction> QuotationActions
    {
        get
        {
            lock (_gate)
            {
                return _quotationActions.ToArray();
            }
        }
    }

    public IReadOnlyList<SalesOrderAction> OrderActions
    {
        get
        {
            lock (_gate)
            {
                return _orderActions.ToArray();
            }
        }
    }

    public Task<IReadOnlyList<SalesQuotationSnapshot>> ListQuotationsAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var query = _quotations.Values.AsEnumerable();
            if (customerPartyId.HasValue)
            {
                query = query.Where(x => x.CustomerPartyId == customerPartyId.Value);
            }

            return Task.FromResult<IReadOnlyList<SalesQuotationSnapshot>>(
                query.OrderByDescending(x => x.QuotationDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<IReadOnlyList<SalesOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var query = _orders.Values.AsEnumerable();
            if (customerPartyId.HasValue)
            {
                query = query.Where(x => x.CustomerPartyId == customerPartyId.Value);
            }

            return Task.FromResult<IReadOnlyList<SalesOrderSnapshot>>(
                query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<SalesResult<CustomerSalesProfileSnapshot>> SaveCustomerProfileAsync(
        SalesActor actor,
        SaveCustomerSalesProfileCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _profiles.TryGetValue(command.PartyId, out var existing);
            if ((existing is null) != (command.ExpectedRowVersion is null) ||
                (existing is not null && !existing.RowVersion.SequenceEqual(command.ExpectedRowVersion!)))
            {
                return Task.FromResult(Failure<CustomerSalesProfileSnapshot>(
                    SalesOperationStatus.ConcurrencyConflict,
                    SalesIssueCodes.ConcurrencyConflict,
                    "The profile rowversion is missing or stale."));
            }

            var saved = new CustomerSalesProfileSnapshot(
                existing?.Id ?? NextId(),
                command.PartyId,
                command.Origin,
                command.DefaultCurrencyCode,
                command.NetPaymentTermsDays,
                command.CreditLimit,
                command.CreditPolicy,
                command.IsActive,
                NextVersion());
            _profiles[command.PartyId] = saved;
            return Task.FromResult(Success(saved));
        }
    }

    public Task<CustomerSalesProfileSnapshot?> GetCustomerProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_profiles.GetValueOrDefault(partyId));
        }
    }

    public Task<SalesResult<SalesQuotationSnapshot>> CreateQuotationAsync(
        SalesActor actor,
        CreateSalesQuotationCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.QuotationNo == DuplicateNumber)
            {
                return Task.FromResult(Failure<SalesQuotationSnapshot>(
                    SalesOperationStatus.Duplicate,
                    SalesIssueCodes.DuplicateNumber,
                    "The quotation number already exists."));
            }

            var lines = command.Lines
                .Select(line => new SalesQuotationLineSnapshot(
                    NextId(),
                    line.LineNo,
                    line.Description,
                    line.RevenueAccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    decimal.Round(line.Quantity * line.UnitPrice, 3, MidpointRounding.AwayFromZero)))
                .ToArray();
            var quotation = new SalesQuotationSnapshot(
                NextId(),
                command.QuotationNo,
                command.CustomerPartyId,
                command.QuotationDate,
                command.ValidUntilDate,
                "JOD",
                SalesQuotationStatus.Draft,
                command.Description,
                actor.UserId,
                null,
                lines.Sum(line => line.Amount),
                lines,
                NextVersion());
            _quotations[quotation.Id] = quotation;
            return Task.FromResult(Success(quotation));
        }
    }

    public Task<SalesQuotationSnapshot?> GetQuotationAsync(
        long companyId,
        long quotationId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_quotations.GetValueOrDefault(quotationId));
        }
    }

    public Task<SalesResult<SalesQuotationSnapshot>> TransitionQuotationAsync(
        SalesActor actor,
        long quotationId,
        SalesQuotationAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_quotations.TryGetValue(quotationId, out var quotation))
            {
                return Task.FromResult(Failure<SalesQuotationSnapshot>(
                    SalesOperationStatus.NotFound,
                    SalesIssueCodes.ResourceNotFound,
                    "The sales quotation was not found."));
            }

            if (!quotation.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(Failure<SalesQuotationSnapshot>(
                    SalesOperationStatus.ConcurrencyConflict,
                    SalesIssueCodes.ConcurrencyConflict,
                    "The quotation rowversion is stale."));
            }

            _quotationActions.Add(action);
            var changed = quotation with
            {
                Status = SalesDocumentLifecycle.Target(action),
                RowVersion = NextVersion()
            };
            _quotations[quotationId] = changed;
            return Task.FromResult(Success(changed));
        }
    }

    public Task<SalesResult<SalesOrderSnapshot>> CreateOrderAsync(
        SalesActor actor,
        CreateSalesOrderCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.OrderNo == DuplicateNumber)
            {
                return Task.FromResult(Failure<SalesOrderSnapshot>(
                    SalesOperationStatus.Duplicate,
                    SalesIssueCodes.DuplicateNumber,
                    "The order number already exists."));
            }

            var lines = command.Lines
                .Select(line => new SalesOrderLineSnapshot(
                    NextId(),
                    line.LineNo,
                    line.Description,
                    line.RevenueAccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    decimal.Round(line.Quantity * line.UnitPrice, 3, MidpointRounding.AwayFromZero),
                    0m))
                .ToArray();
            var order = new SalesOrderSnapshot(
                NextId(),
                command.OrderNo,
                command.CustomerPartyId,
                command.SalesQuotationId,
                command.OrderDate,
                command.RequestedDeliveryDate,
                "JOD",
                SalesOrderStatus.Draft,
                command.Description,
                30,
                5000m,
                CustomerCreditPolicy.Advisory,
                actor.UserId,
                lines.Sum(line => line.Amount),
                lines,
                NextVersion());
            _orders[order.Id] = order;
            return Task.FromResult(Success(order));
        }
    }

    public Task<SalesOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_orders.GetValueOrDefault(orderId));
        }
    }

    public Task<SalesResult<SalesOrderSnapshot>> TransitionOrderAsync(
        SalesActor actor,
        long orderId,
        SalesOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order))
            {
                return Task.FromResult(Failure<SalesOrderSnapshot>(
                    SalesOperationStatus.NotFound,
                    SalesIssueCodes.ResourceNotFound,
                    "The sales order was not found."));
            }

            if (!order.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(Failure<SalesOrderSnapshot>(
                    SalesOperationStatus.ConcurrencyConflict,
                    SalesIssueCodes.ConcurrencyConflict,
                    "The order rowversion is stale."));
            }

            _orderActions.Add(action);
            var changed = order with
            {
                Status = SalesDocumentLifecycle.Target(action),
                RowVersion = NextVersion()
            };
            _orders[orderId] = changed;
            return Task.FromResult(Success(changed));
        }
    }

    private static SalesResult<T> Success<T>(T value) =>
        new(SalesOperationStatus.Success, value, []);

    private static SalesResult<T> Failure<T>(SalesOperationStatus status, string code, string message)
        where T : class =>
        new(status, null, [new SalesIssue(code, message)]);

    private long NextId() => ++_nextId;

    private byte[] NextVersion() => BitConverter.GetBytes(++_version);
}

public sealed class TestCustomerDocumentStore : ICustomerDocumentStore
{
    public const string DuplicateDocumentNumber = "SI-DUPLICATE";
    public static readonly DateOnly LockedPostingDate = new(2026, 1, 1);
    public static readonly Guid CommandConflictId = Guid.Parse("cccccccc-0000-4000-8000-000000000001");
    public static readonly Guid LifecycleConflictId = Guid.Parse("cccccccc-0000-4000-8000-000000000002");
    public const long MissingDocumentId = 9998;

    private readonly object _gate = new();
    private readonly Dictionary<long, CustomerDocumentSnapshot> _documents = [];
    private long _nextId = 500;
    private long _version = 1;

    public Task<IReadOnlyList<CustomerDocumentSnapshot>> ListAsync(
        long companyId,
        long? customerPartyId,
        CustomerDocumentStatus? status,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var query = _documents.Values.AsEnumerable();
            if (customerPartyId.HasValue)
            {
                query = query.Where(x => x.CustomerPartyId == customerPartyId.Value);
            }

            if (status.HasValue)
            {
                query = query.Where(x => x.Status == status.Value);
            }

            return Task.FromResult<IReadOnlyList<CustomerDocumentSnapshot>>(
                query.OrderByDescending(x => x.DocumentDate).ThenByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToArray());
        }
    }

    public Task<CustomerDocumentResult<CustomerDocumentSnapshot>> CreateDraftAsync(
        SalesActor actor,
        CreateCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.DocumentNumber == DuplicateDocumentNumber)
            {
                return Task.FromResult(new CustomerDocumentResult<CustomerDocumentSnapshot>(
                    CustomerDocumentOperationStatus.Duplicate,
                    null,
                    [new CustomerDocumentIssue(CustomerDocumentIssueCodes.DuplicateCustomerDocument, "The customer document number already exists.")]));
            }

            var document = new CustomerDocumentSnapshot(
                ++_nextId,
                command.CustomerPartyId,
                command.Kind,
                command.Settlement,
                command.DocumentNumber,
                command.DocumentNumber.ToUpperInvariant(),
                "FINGERPRINT",
                command.DocumentDate,
                command.DocumentDate.AddDays(30),
                command.OriginalCustomerDocumentId,
                command.SalesOrderId,
                command.SettlementAccountId,
                "JOD",
                command.Lines.Sum(line => line.Amount),
                CustomerDocumentStatus.Draft,
                null,
                null,
                BitConverter.GetBytes(++_version));
            _documents[document.Id] = document;
            return Task.FromResult(new CustomerDocumentResult<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.Success,
                document,
                []));
        }
    }

    public Task<CustomerDocumentSnapshot?> GetByIdAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_documents.GetValueOrDefault(documentId));
        }
    }

    public Task<CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        SalesActor actor,
        long documentId,
        PostCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (command.CommandId == CommandConflictId)
            {
                return Task.FromResult(new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    CustomerDocumentOperationStatus.CommandConflict,
                    null,
                    [new CustomerDocumentIssue("COMMAND_ID_REUSE_MISMATCH", "CommandId was reused with different request material.")]));
            }

            if (command.CommandId == LifecycleConflictId)
            {
                return Task.FromResult(new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    CustomerDocumentOperationStatus.LifecycleConflict,
                    null,
                    [new CustomerDocumentIssue(CustomerDocumentIssueCodes.LifecycleConflict, "The customer document cannot be posted in its current state.")]));
            }

            if (command.PostingDate == LockedPostingDate)
            {
                return Task.FromResult(new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    CustomerDocumentOperationStatus.PeriodLocked,
                    null,
                    [new CustomerDocumentIssue("PERIOD_LOCKED", "The accounting period of the posting date is locked.")]));
            }

            var document = _documents[documentId];
            _documents[documentId] = document with
            {
                Status = CustomerDocumentStatus.Posted,
                JournalEntryId = 9101,
                RowVersion = BitConverter.GetBytes(++_version)
            };
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                CustomerDocumentOperationStatus.Success,
                new TaxDocumentPostOutcomeSnapshot(
                    9101,
                    "SI-2026-000001",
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

    public Task<CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        SalesActor actor,
        long documentId,
        ReverseCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        if (documentId == MissingDocumentId)
        {
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                CustomerDocumentOperationStatus.NotFound,
                null,
                [new CustomerDocumentIssue(CustomerDocumentIssueCodes.ResourceNotFound, "The customer document was not found.")]));
        }

        if (command.PostingDate == LockedPostingDate)
        {
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                CustomerDocumentOperationStatus.PeriodLocked,
                null,
                [new CustomerDocumentIssue("PERIOD_LOCKED", "The accounting period of the reversal date is locked.")]));
        }

        if (command.CommandId == CommandConflictId)
        {
            return Task.FromResult(new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                CustomerDocumentOperationStatus.CommandConflict,
                null,
                [new CustomerDocumentIssue("COMMAND_ID_REUSE_MISMATCH", "CommandId was reused with different reversal material.")]));
        }

        return Task.FromResult(new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
            CustomerDocumentOperationStatus.Success,
            new TaxDocumentReversalOutcomeSnapshot(
                9101,
                "SI-2026-000001",
                9102,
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
}

public sealed class TestCustomerSettlementStore : ICustomerSettlementStore
{
    public const decimal RejectedAmount = 999m;
    public const decimal ConcurrencyConflictAmount = 998m;
    public const decimal CommandConflictAmount = 997m;
    public const long MissingAllocationId = 99;
    public const long StaleAllocationId = 98;

    public Task<CustomerSettlementResult<CustomerAllocationSnapshot>> AllocateAsync(
        SalesActor actor,
        AllocateCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Amount == RejectedAmount)
        {
            return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.LifecycleConflict,
                null,
                [new CustomerSettlementIssue(CustomerSettlementIssueCodes.AllocationRejected, "The allocation exceeds the open amount.")]));
        }

        if (command.Amount == ConcurrencyConflictAmount)
        {
            return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.ConcurrencyConflict,
                null,
                [new CustomerSettlementIssue(CustomerSettlementIssueCodes.ConcurrencyConflict, "The target document rowversion is stale.")]));
        }

        if (command.Amount == CommandConflictAmount)
        {
            return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.CommandConflict,
                null,
                [new CustomerSettlementIssue(CustomerSettlementIssueCodes.CommandIdReuseMismatch, "CommandId was reused with different allocation material.")]));
        }

        return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
            CustomerSettlementOperationStatus.Success,
            new CustomerAllocationSnapshot(
                700,
                10,
                command.TargetCustomerDocumentId,
                command.SourceKind,
                command.SourceKind is CustomerSettlementSourceKind.ReceiptVoucher or CustomerSettlementSourceKind.CustomerAdvance ? command.SourceId : null,
                command.SourceKind is CustomerSettlementSourceKind.CreditNote or CustomerSettlementSourceKind.SalesReturn ? command.SourceId : null,
                command.Amount,
                command.AllocationDate,
                CustomerAllocationStatus.Active,
                null,
                BitConverter.GetBytes(2L)),
            []));
    }

    public Task<CustomerSettlementResult<CustomerAllocationSnapshot>> ReleaseAsync(
        SalesActor actor,
        long allocationId,
        ReleaseCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        if (allocationId == MissingAllocationId)
        {
            return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.NotFound,
                null,
                [new CustomerSettlementIssue(CustomerSettlementIssueCodes.ResourceNotFound, "The allocation was not found.")]));
        }

        if (allocationId == StaleAllocationId)
        {
            return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.ConcurrencyConflict,
                null,
                [new CustomerSettlementIssue(CustomerSettlementIssueCodes.ConcurrencyConflict, "The allocation rowversion is stale.")]));
        }

        return Task.FromResult(new CustomerSettlementResult<CustomerAllocationSnapshot>(
            CustomerSettlementOperationStatus.Success,
            new CustomerAllocationSnapshot(
                allocationId,
                10,
                500,
                CustomerSettlementSourceKind.ReceiptVoucher,
                31,
                null,
                40.000m,
                new DateOnly(2026, 12, 10),
                CustomerAllocationStatus.Released,
                actor.OccurredAtUtc,
                BitConverter.GetBytes(3L)),
            []));
    }

    public Task<ReceivablesAgingReport> GetAgingAsync(
        long companyId,
        ReceivablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        var totals = new ReceivablesAgingTotals(60m, 40m, 0m, 0m, 0m);
        var document = new ReceivablesOpenDocumentLine(
            500,
            "SI-1",
            CustomerDocumentKind.Invoice,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 12, 1),
            100m,
            100m,
            ReceivablesAgingBucket.Days1To30);
        return Task.FromResult(new ReceivablesAgingReport(
            query.AsOfDate,
            totals,
            0m,
            0m,
            100m,
            100m,
            0m,
            [
                new ReceivablesAgingRow(
                    query.CustomerPartyId ?? 10,
                    "C-001",
                    "Customer One",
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
