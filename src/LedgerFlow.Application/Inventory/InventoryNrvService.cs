using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Application.Inventory;

public enum InventoryNrvAdjustmentStatus : byte
{
    Posted = 1,
    Reversed = 2
}

public sealed record PostInventoryNrvAdjustmentCommand(
    Guid CommandId,
    long InventoryItemId,
    long WarehouseId,
    DateOnly AdjustmentDate,
    decimal EstimatedSellingPricePerUnit,
    decimal EstimatedCompletionCostPerUnit,
    decimal EstimatedSellingCostPerUnit,
    long ContraInventoryAccountId,
    long ExpenseOrRecoveryAccountId,
    string? Notes);

public sealed record ReverseInventoryNrvAdjustmentCommand(
    long AdjustmentId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason);

public sealed record InventoryNrvAdjustmentSummary(
    long Id,
    long CompanyId,
    long InventoryItemId,
    long WarehouseId,
    string AdjustmentNo,
    DateOnly AdjustmentDate,
    InventoryNrvAdjustmentKind Kind,
    decimal QuantityOnHand,
    decimal HistoricalUnitCost,
    decimal NetRealizableValuePerUnit,
    decimal AdjustmentAmount,
    decimal CumulativeWriteDownAfter,
    long ContraInventoryAccountId,
    long ExpenseOrRecoveryAccountId,
    long JournalEntryId,
    InventoryNrvAdjustmentStatus Status,
    long? ReversalJournalEntryId,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string RowVersion);

public sealed record InventoryNrvAssessmentContext(
    long CompanyId,
    byte CurrencyScale,
    long InventoryItemId,
    long WarehouseId,
    decimal QuantityOnHand,
    decimal HistoricalUnitCost,
    decimal PriorCumulativeWriteDown);

public sealed record InventoryNrvPostRequest(
    long CompanyId,
    Guid CommandId,
    long InventoryItemId,
    long WarehouseId,
    DateOnly AdjustmentDate,
    decimal EstimatedSellingPricePerUnit,
    decimal EstimatedCompletionCostPerUnit,
    decimal EstimatedSellingCostPerUnit,
    long ContraInventoryAccountId,
    long ExpenseOrRecoveryAccountId,
    string? Notes,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public sealed record InventoryNrvReverseRequest(
    long CompanyId,
    long AdjustmentId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    long UserId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine);

public interface IInventoryNrvStore
{
    Task<IReadOnlyList<InventoryNrvAdjustment>> ListAdjustmentsAsync(
        long companyId,
        long? itemId,
        long? warehouseId,
        CancellationToken cancellationToken);

    Task<InventoryNrvAdjustment?> FindByCommandIdAsync(
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken);

    Task<InventoryNrvAssessmentContext?> GetAssessmentContextAsync(
        long companyId,
        long itemId,
        long warehouseId,
        CancellationToken cancellationToken);

    Task<InventoryNrvAdjustment?> PostAdjustmentAsync(
        InventoryNrvPostRequest request,
        CancellationToken cancellationToken);

    Task<InventoryNrvAdjustment> ReverseAdjustmentAsync(
        InventoryNrvReverseRequest request,
        CancellationToken cancellationToken);
}

public interface IInventoryNrvService
{
    Task<IReadOnlyList<InventoryNrvAdjustmentSummary>> ListAdjustmentsAsync(
        InventoryActor actor,
        long? itemId,
        long? warehouseId,
        CancellationToken cancellationToken);

    Task<InventoryNrvAdjustmentSummary?> PostAdjustmentAsync(
        InventoryActor actor,
        PostInventoryNrvAdjustmentCommand command,
        CancellationToken cancellationToken);

    Task<InventoryNrvAdjustmentSummary> ReverseAdjustmentAsync(
        InventoryActor actor,
        ReverseInventoryNrvAdjustmentCommand command,
        CancellationToken cancellationToken);
}

public sealed class InventoryNrvService(
    IInventoryNrvStore store,
    TimeProvider? timeProvider = null) : IInventoryNrvService
{
    public const string StockBalanceNotFoundErrorCode = "INV_NRV_STOCK_BALANCE_NOT_FOUND";
    public const string AdjustmentNotFoundErrorCode = "INV_NRV_ADJUSTMENT_NOT_FOUND";
    public const string AdjustmentAlreadyReversedErrorCode = "INV_NRV_ADJUSTMENT_ALREADY_REVERSED";
    public const string DuplicateAccountErrorCode = "INV_NRV_DUPLICATE_ACCOUNT";

    private const int MaxNotesLength = 1000;
    private const int MaxReasonLength = 500;

    private readonly IInventoryNrvStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<InventoryNrvAdjustmentSummary>> ListAdjustmentsAsync(
        InventoryActor actor,
        long? itemId,
        long? warehouseId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.InventoryView);

        if (itemId is <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "Inventory item ID filter must be positive when specified.");
        }

        if (warehouseId is <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "Warehouse ID filter must be positive when specified.");
        }

        var adjustments = await _store.ListAdjustmentsAsync(
            actor.CompanyId,
            itemId,
            warehouseId,
            cancellationToken);

        return adjustments.Select(MapSummary).ToArray();
    }

    public async Task<InventoryNrvAdjustmentSummary?> PostAdjustmentAsync(
        InventoryActor actor,
        PostInventoryNrvAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryAdjust);

        ValidatePostCommand(command);

        var existing = await _store.FindByCommandIdAsync(
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existing is not null)
        {
            return MapSummary(existing);
        }

        var assessmentContext = await _store.GetAssessmentContextAsync(
            actor.CompanyId,
            command.InventoryItemId,
            command.WarehouseId,
            cancellationToken);
        if (assessmentContext is null)
        {
            throw new InventoryDomainException(
                StockBalanceNotFoundErrorCode,
                $"Stock balance was not found for item {command.InventoryItemId} in warehouse {command.WarehouseId}.");
        }

        var assessment = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            assessmentContext.QuantityOnHand,
            assessmentContext.HistoricalUnitCost,
            assessmentContext.PriorCumulativeWriteDown,
            command.EstimatedSellingPricePerUnit,
            command.EstimatedCompletionCostPerUnit,
            command.EstimatedSellingCostPerUnit,
            assessmentContext.CurrencyScale));

        if (!assessment.RequiresPosting)
        {
            return null;
        }

        var posted = await _store.PostAdjustmentAsync(
            new InventoryNrvPostRequest(
                actor.CompanyId,
                command.CommandId,
                command.InventoryItemId,
                command.WarehouseId,
                command.AdjustmentDate,
                command.EstimatedSellingPricePerUnit,
                command.EstimatedCompletionCostPerUnit,
                command.EstimatedSellingCostPerUnit,
                command.ContraInventoryAccountId,
                command.ExpenseOrRecoveryAccountId,
                NormalizeOptional(command.Notes),
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return posted is null ? null : MapSummary(posted);
    }

    public async Task<InventoryNrvAdjustmentSummary> ReverseAdjustmentAsync(
        InventoryActor actor,
        ReverseInventoryNrvAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryAdjust);

        if (command.AdjustmentId <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "AdjustmentId must be positive.");
        }

        if (command.CommandId == Guid.Empty)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID.");
        }

        var reason = command.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "Reversal reason is required.");
        }

        if (reason.Length > MaxReasonLength)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                $"Reversal reason must not exceed {MaxReasonLength} characters.");
        }

        var reversed = await _store.ReverseAdjustmentAsync(
            new InventoryNrvReverseRequest(
                actor.CompanyId,
                command.AdjustmentId,
                command.CommandId,
                command.ReversalDate,
                reason,
                actor.UserId,
                _timeProvider.GetUtcNow(),
                actor.ClientMachine),
            cancellationToken);

        return MapSummary(reversed);
    }

    private static void ValidatePostCommand(PostInventoryNrvAdjustmentCommand command)
    {
        if (command.CommandId == Guid.Empty)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID.");
        }

        if (command.InventoryItemId <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "InventoryItemId must be positive.");
        }

        if (command.WarehouseId <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "WarehouseId must be positive.");
        }

        if (command.ContraInventoryAccountId <= 0 || command.ExpenseOrRecoveryAccountId <= 0)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                "ContraInventoryAccountId and ExpenseOrRecoveryAccountId must be positive.");
        }

        if (command.ContraInventoryAccountId == command.ExpenseOrRecoveryAccountId)
        {
            throw new InventoryDomainException(
                DuplicateAccountErrorCode,
                "ContraInventoryAccountId and ExpenseOrRecoveryAccountId must be distinct accounts.");
        }

        if (command.EstimatedSellingPricePerUnit < 0m ||
            command.EstimatedCompletionCostPerUnit < 0m ||
            command.EstimatedSellingCostPerUnit < 0m)
        {
            throw new InventoryDomainException(
                InventoryNrvEngine.InvalidNrvInputErrorCode,
                "Estimated selling price, completion cost, and selling cost per unit must be non-negative.");
        }

        if (command.Notes?.Trim().Length > MaxNotesLength)
        {
            throw new InventoryDomainException(
                InventoryService.InvalidCommandErrorCode,
                $"Notes must not exceed {MaxNotesLength} characters.");
        }
    }

    private static void EnsurePermission(InventoryActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new InventoryDomainException(
                InventoryService.PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this inventory NRV operation.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static InventoryNrvAdjustmentSummary MapSummary(InventoryNrvAdjustment entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.InventoryItemId,
            entity.WarehouseId,
            entity.AdjustmentNo,
            entity.AdjustmentDate,
            (InventoryNrvAdjustmentKind)entity.Kind,
            entity.QuantityOnHand,
            entity.HistoricalUnitCost,
            entity.NetRealizableValuePerUnit,
            entity.AdjustmentAmount,
            entity.CumulativeWriteDownAfter,
            entity.ContraInventoryAccountId,
            entity.ExpenseOrRecoveryAccountId,
            entity.JournalEntryId,
            (InventoryNrvAdjustmentStatus)entity.Status,
            entity.ReversalJournalEntryId,
            entity.CommandId,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.ReversedByUserId,
            entity.ReversedAtUtc,
            Convert.ToBase64String(entity.RowVersion));
}
