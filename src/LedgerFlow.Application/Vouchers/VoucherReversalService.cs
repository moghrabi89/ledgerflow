using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Application.Vouchers;

public sealed record ReverseVoucherCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    byte[] RowVersion);

public sealed record VoucherReversalOutcomeSnapshot(
    long VoucherId,
    string VoucherNo,
    VoucherStatus Status,
    decimal Amount,
    long OriginalJournalEntryId,
    long ReversalJournalEntryId,
    string ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string Reason,
    long ReversedByUserId,
    DateTime ReversedAtUtc,
    byte[] RowVersion);

public enum VoucherReverseStoreStatus
{
    Success = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    LifecycleConflict = 3,
    TypeMismatch = 4,
    ValidationFailed = 5,
    PeriodLocked = 6,
    CommandConflict = 7
}

public sealed record VoucherReverseStoreResult(
    VoucherReverseStoreStatus Status,
    VoucherReversalOutcomeSnapshot? Outcome,
    IReadOnlyList<VoucherIssue> Issues);

public interface IVoucherReversalStore
{
    Task<VoucherReverseStoreResult?> ResolveReverseCommandAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken);

    Task<VoucherReverseStoreResult> ReverseAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken);
}

public sealed class VoucherReversalService(
    IVoucherDraftStore voucherStore,
    IVoucherReversalStore reversalStore,
    FiscalPeriodService fiscalPeriodService)
{
    public async Task<VoucherResult<VoucherReversalOutcomeSnapshot>> ReverseVoucherAsync(
        VoucherActor actor,
        long voucherId,
        ReverseVoucherCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.RowVersion);

        if (command.CommandId == Guid.Empty)
        {
            return Invalid(
                new VoucherIssue(VoucherIssueCodes.ValidationFailed, "CommandId is required."));
        }

        if (command.RowVersion.Length != 8)
        {
            return Invalid(
                new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be an 8-byte SQL Server rowversion token."));
        }

        var reason = NormalizeOptional(command.Reason);
        if (reason is null)
        {
            return Invalid(
                new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "Voucher reversal reason is required."));
        }

        if (reason.Length > 500)
        {
            return Invalid(
                new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "Voucher reversal reason must not exceed 500 characters."));
        }

        if (command.PostingDate == default)
        {
            return Invalid(
                new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "Voucher reversal posting date is required."));
        }

        var voucher = await voucherStore.GetAsync(
            actor.CompanyId,
            voucherId,
            cancellationToken);
        if (voucher is null)
        {
            return NotFound();
        }

        var behavior = ReversalBehavior(voucher.VoucherType);
        if (!actor.Permissions.Contains(behavior.RequiredPermission))
        {
            return Forbidden();
        }

        var resolvedCommand = await reversalStore.ResolveReverseCommandAsync(
            behavior.VoucherType,
            actor.CompanyId,
            voucherId,
            command.CommandId,
            command.RowVersion,
            command.PostingDate,
            reason,
            cancellationToken);
        if (resolvedCommand is not null)
        {
            return MapStoreResult(resolvedCommand);
        }

        if (voucher.Status == VoucherStatus.Reversed)
        {
            return Conflict(
                new VoucherIssue(
                    VoucherIssueCodes.VoucherAlreadyReversed,
                    $"The {behavior.DisplayName} Voucher is already Reversed."));
        }

        if (voucher.Status != VoucherStatus.Posted)
        {
            return Conflict(
                new VoucherIssue(
                    VoucherIssueCodes.VoucherNotPosted,
                    $"Only a Posted {behavior.DisplayName} Voucher may be reversed."));
        }

        if (!voucher.RowVersion.SequenceEqual(command.RowVersion))
        {
            return ConcurrencyConflict();
        }

        if (voucher.JournalEntryId is null || string.IsNullOrWhiteSpace(voucher.VoucherNo))
        {
            return Invalid(
                new VoucherIssue(
                    VoucherIssueCodes.VoucherReversalSourceInvalid,
                    $"The Posted {behavior.DisplayName} does not have a valid canonical Journal link."));
        }

        var period = await fiscalPeriodService.ResolvePostingPeriodAsync(
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        if (period.Status != FiscalPeriodOperationStatus.Success)
        {
            return period.Status switch
            {
                FiscalPeriodOperationStatus.NotFound =>
                    Invalid(new VoucherIssue(
                        VoucherIssueCodes.PeriodNotFound,
                        $"{behavior.DisplayName} reversal date does not belong to an accounting period.")),
                FiscalPeriodOperationStatus.PeriodLocked =>
                    PeriodLocked(new VoucherIssue(
                        VoucherIssueCodes.PeriodLocked,
                        $"{behavior.DisplayName} reversal posting period is locked.")),
                _ =>
                    Conflict(new VoucherIssue(
                        VoucherIssueCodes.PostingDateOutsidePeriod,
                        period.Errors.Count > 0
                            ? string.Join(" ", period.Errors)
                            : $"{behavior.DisplayName} reversal date cannot resolve to one eligible fiscal period."))
            };
        }

        var resolvedPeriod = period.Value
            ?? throw new InvalidOperationException(
                $"Successful {behavior.DisplayName} reversal period resolution did not return a period.");

        return MapStoreResult(await reversalStore.ReverseAsync(
            behavior.VoucherType,
            actor.CompanyId,
            voucherId,
            actor.UserId,
            command.CommandId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            command.RowVersion,
            command.PostingDate,
            resolvedPeriod.FiscalYearId,
            resolvedPeriod.Id,
            reason,
            cancellationToken));
    }

    private static VoucherReversalBehavior ReversalBehavior(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => new(
                VoucherType.Receipt,
                "Receipt",
                PermissionKeys.ReceiptPost),
            VoucherType.Payment => new(
                VoucherType.Payment,
                "Payment",
                PermissionKeys.PaymentPost),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static VoucherResult<VoucherReversalOutcomeSnapshot> MapStoreResult(
        VoucherReverseStoreResult result) =>
        result.Status switch
        {
            VoucherReverseStoreStatus.Success when result.Outcome is not null =>
                Success(result.Outcome),
            VoucherReverseStoreStatus.NotFound =>
                NotFound(),
            VoucherReverseStoreStatus.ConcurrencyConflict =>
                new VoucherResult<VoucherReversalOutcomeSnapshot>(
                    VoucherOperationStatus.ConcurrencyConflict,
                    null,
                    result.Issues),
            VoucherReverseStoreStatus.LifecycleConflict or
            VoucherReverseStoreStatus.TypeMismatch or
            VoucherReverseStoreStatus.CommandConflict =>
                new VoucherResult<VoucherReversalOutcomeSnapshot>(
                    VoucherOperationStatus.Conflict,
                    null,
                    result.Issues),
            VoucherReverseStoreStatus.ValidationFailed =>
                new VoucherResult<VoucherReversalOutcomeSnapshot>(
                    VoucherOperationStatus.ValidationFailed,
                    null,
                    result.Issues),
            VoucherReverseStoreStatus.PeriodLocked =>
                new VoucherResult<VoucherReversalOutcomeSnapshot>(
                    VoucherOperationStatus.PeriodLocked,
                    null,
                    result.Issues),
            _ => throw new InvalidOperationException(
                "Unknown Voucher reversal store result.")
        };

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static VoucherResult<VoucherReversalOutcomeSnapshot> Success(
        VoucherReversalOutcomeSnapshot value) =>
        new(VoucherOperationStatus.Success, value, []);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> Forbidden() =>
        new(VoucherOperationStatus.Forbidden, null, []);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> NotFound() =>
        new(VoucherOperationStatus.NotFound, null, []);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> Invalid(
        VoucherIssue issue) =>
        new(VoucherOperationStatus.ValidationFailed, null, [issue]);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> Conflict(
        VoucherIssue issue) =>
        new(VoucherOperationStatus.Conflict, null, [issue]);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> PeriodLocked(
        VoucherIssue issue) =>
        new(VoucherOperationStatus.PeriodLocked, null, [issue]);

    private static VoucherResult<VoucherReversalOutcomeSnapshot> ConcurrencyConflict() =>
        new(
            VoucherOperationStatus.ConcurrencyConflict,
            null,
            [new VoucherIssue(
                VoucherIssueCodes.ConcurrencyConflict,
                "Voucher rowversion is stale.")]);

    private sealed record VoucherReversalBehavior(
        VoucherType VoucherType,
        string DisplayName,
        string RequiredPermission);
}
