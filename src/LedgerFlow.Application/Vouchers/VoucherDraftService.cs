using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Application.Vouchers;

public static class VoucherIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string VoucherAlreadyPosted = "VOUCHER_ALREADY_POSTED";
    public const string VoucherAlreadyReversed = "VOUCHER_ALREADY_REVERSED";
    public const string VoucherNotPosted = "VOUCHER_NOT_POSTED";
    public const string VoucherReversalSourceInvalid = "VOUCHER_REVERSAL_SOURCE_INVALID";
    public const string VoucherTypeMismatch = "VOUCHER_TYPE_MISMATCH";
    public const string CashBankAccountInvalid = "CASH_BANK_ACCOUNT_INVALID";
    public const string AccountInactive = "ACCOUNT_INACTIVE";
    public const string AccountNotPosting = "ACCOUNT_NOT_POSTING";
    public const string AccountPartyRequired = "ACCOUNT_PARTY_REQUIRED";
    public const string AccountInvalidControlType = "ACCOUNT_INVALID_CONTROL_TYPE";
    public const string PartyInvalidRole = "PARTY_INVALID_ROLE";
    public const string PartyInactive = "PARTY_INACTIVE";
    public const string PeriodNotFound = "PERIOD_NOT_FOUND";
    public const string PostingDateOutsidePeriod = "POSTING_DATE_OUTSIDE_PERIOD";
    public const string PeriodLocked = "PERIOD_LOCKED";
    public const string VoucherAmountMismatch = "VOUCHER_AMOUNT_MISMATCH";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "COMMAND_IN_PROGRESS";
    public const string SupplierAllocationsOutstanding = "VOUCHER_SUPPLIER_ALLOCATIONS_OUTSTANDING";
    public const string FxBankAccountNotSupported = "VOUCHER_FX_BANK_ACCOUNT_NOT_SUPPORTED";
}

public sealed record VoucherActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record VoucherLineCommand(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record CreateReceiptDraftCommand(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineCommand> Lines);

public sealed record CreatePaymentDraftCommand(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineCommand> Lines);

public sealed record ReplaceVoucherDraftCommand(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineCommand> Lines,
    byte[] RowVersion);

public sealed record ReplaceReceiptDraftCommand(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineCommand> Lines,
    byte[] RowVersion);

public sealed record ReplacePaymentDraftCommand(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineCommand> Lines,
    byte[] RowVersion);

public sealed record VoucherLineSnapshot(
    long Id,
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record VoucherSnapshot(
    long Id,
    long CompanyId,
    VoucherType VoucherType,
    string? VoucherNo,
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    decimal Amount,
    VoucherStatus Status,
    long? JournalEntryId,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? PostedByUserId,
    DateTime? PostedAtUtc,
    byte[] RowVersion,
    IReadOnlyList<VoucherLineSnapshot> Lines);

public sealed record VoucherLineMutation(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record VoucherDraftMutation(
    VoucherType VoucherType,
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    decimal Amount,
    IReadOnlyList<VoucherLineMutation> Lines);

public enum VoucherStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    LifecycleConflict = 3,
    TypeMismatch = 4
}

public sealed record VoucherStoreWriteResult(
    VoucherStoreWriteStatus Status,
    VoucherSnapshot? Voucher);

public sealed record VoucherPostOutcomeSnapshot(
    long VoucherId,
    string VoucherNo,
    VoucherStatus Status,
    decimal Amount,
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    long PostedByUserId,
    DateTime PostedAtUtc,
    byte[] RowVersion);

public enum VoucherPostStoreStatus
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

public sealed record VoucherPostStoreResult(
    VoucherPostStoreStatus Status,
    VoucherPostOutcomeSnapshot? Outcome,
    IReadOnlyList<VoucherIssue> Issues);

public interface IVoucherDraftStore
{
    Task<VoucherSnapshot?> GetAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken);

    Task<VoucherStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        CancellationToken cancellationToken);

    Task<VoucherStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<VoucherStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<VoucherPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<VoucherPostStoreResult?> ResolvePaymentPostCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<VoucherPostStoreResult> PostReceiptAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<VoucherPostStoreResult> PostPaymentAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum VoucherOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    ConcurrencyConflict = 4,
    Conflict = 5,
    PeriodLocked = 6
}

public sealed record VoucherIssue(
    string Code,
    string Message,
    int? LineNo = null);

public sealed record VoucherResult<T>(
    VoucherOperationStatus Status,
    T? Value,
    IReadOnlyList<VoucherIssue> Issues);

public sealed class VoucherDraftService(
    IVoucherDraftStore voucherStore,
    IAccountStore accountStore,
    IPartyStore partyStore,
    FiscalPeriodService fiscalPeriodService)
{
    public async Task<VoucherResult<VoucherSnapshot>> CreateReceiptDraftAsync(
        VoucherActor actor,
        CreateReceiptDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        if (!HasPermission(actor, PermissionKeys.ReceiptCreate))
        {
            return Forbidden();
        }

        var definition = Definition(command);
        var issues = ReceiptVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Receipt,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidateDraftPostingDateAsync(actor.CompanyId, definition.PostingDate, issues, cancellationToken);

        if (issues.Count > 0)
        {
            return Invalid(issues);
        }

        return MapStoreWrite(await voucherStore.CreateDraftAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            cancellationToken));
    }

    public async Task<VoucherResult<VoucherSnapshot>> CreatePaymentDraftAsync(
        VoucherActor actor,
        CreatePaymentDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        if (!HasPermission(actor, PermissionKeys.PaymentCreate))
        {
            return Forbidden();
        }

        var definition = Definition(command);
        var issues = PaymentVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Payment,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidateDraftPostingDateAsync(
            actor.CompanyId,
            definition.PostingDate,
            issues,
            cancellationToken);

        if (issues.Count > 0)
        {
            return Invalid(issues);
        }

        return MapPaymentStoreWrite(await voucherStore.CreateDraftAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            cancellationToken));
    }

    public async Task<VoucherResult<VoucherSnapshot>> GetReceiptAsync(
        VoucherActor actor,
        long voucherId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.ReceiptCreate) &&
            !HasPermission(actor, PermissionKeys.ReceiptPost) &&
            !HasPermission(actor, PermissionKeys.ReceiptPrint))
        {
            return Forbidden();
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null || existing.VoucherType != VoucherType.Receipt)
        {
            return NotFound();
        }

        return Success(existing);
    }

    public async Task<VoucherResult<VoucherSnapshot>> GetPaymentAsync(
        VoucherActor actor,
        long voucherId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.PaymentCreate) &&
            !HasPermission(actor, PermissionKeys.PaymentPost) &&
            !HasPermission(actor, PermissionKeys.PaymentPrint))
        {
            return Forbidden();
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null || existing.VoucherType != VoucherType.Payment)
        {
            return NotFound();
        }

        return Success(existing);
    }

    public async Task<VoucherResult<VoucherSnapshot>> ReplaceVoucherDraftAsync(
        VoucherActor actor,
        long voucherId,
        ReplaceVoucherDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);
        ArgumentNullException.ThrowIfNull(command.RowVersion);

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        return existing.VoucherType switch
        {
            VoucherType.Receipt => await ReplaceReceiptDraftAsync(
                actor,
                voucherId,
                new ReplaceReceiptDraftCommand(
                    command.VoucherDate,
                    command.PostingDate,
                    command.CashBankAccountId,
                    command.PrimaryPartyId,
                    command.CounterpartyName,
                    command.ReferenceNo,
                    command.PaymentMethod,
                    command.Description,
                    command.Lines,
                    command.RowVersion),
                cancellationToken),
            VoucherType.Payment => await ReplacePaymentDraftAsync(
                actor,
                voucherId,
                new ReplacePaymentDraftCommand(
                    command.VoucherDate,
                    command.PostingDate,
                    command.CashBankAccountId,
                    command.PrimaryPartyId,
                    command.CounterpartyName,
                    command.ReferenceNo,
                    command.PaymentMethod,
                    command.Description,
                    command.Lines,
                    command.RowVersion),
                cancellationToken),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };
    }

    public async Task<VoucherResult<VoucherSnapshot>> ReplaceReceiptDraftAsync(
        VoucherActor actor,
        long voucherId,
        ReplaceReceiptDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);
        ArgumentNullException.ThrowIfNull(command.RowVersion);

        if (!HasPermission(actor, PermissionKeys.ReceiptCreate))
        {
            return Forbidden();
        }

        if (command.RowVersion.Length != 8)
        {
            return Invalid([Issue(
                VoucherIssueCodes.ValidationFailed,
                "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var lifecycle = ValidateMutableReceiptDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(command.RowVersion))
        {
            return ConcurrencyConflict();
        }

        var definition = Definition(command);
        var issues = ReceiptVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Receipt,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidateDraftPostingDateAsync(actor.CompanyId, definition.PostingDate, issues, cancellationToken);

        if (issues.Count > 0)
        {
            return Invalid(issues);
        }

        return MapStoreWrite(await voucherStore.ReplaceDraftAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<VoucherResult<VoucherSnapshot>> ReplacePaymentDraftAsync(
        VoucherActor actor,
        long voucherId,
        ReplacePaymentDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);
        ArgumentNullException.ThrowIfNull(command.RowVersion);

        if (!HasPermission(actor, PermissionKeys.PaymentCreate))
        {
            return Forbidden();
        }

        if (command.RowVersion.Length != 8)
        {
            return Invalid([Issue(
                VoucherIssueCodes.ValidationFailed,
                "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var lifecycle = ValidateMutablePaymentDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(command.RowVersion))
        {
            return ConcurrencyConflict();
        }

        var definition = Definition(command);
        var issues = PaymentVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Payment,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidateDraftPostingDateAsync(
            actor.CompanyId,
            definition.PostingDate,
            issues,
            cancellationToken);

        if (issues.Count > 0)
        {
            return Invalid(issues);
        }

        return MapPaymentStoreWrite(await voucherStore.ReplaceDraftAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<VoucherResult<VoucherSnapshot>> DiscardVoucherDraftAsync(
        VoucherActor actor,
        long voucherId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        return existing.VoucherType switch
        {
            VoucherType.Receipt => await DiscardReceiptDraftAsync(
                actor,
                voucherId,
                expectedRowVersion,
                cancellationToken),
            VoucherType.Payment => await DiscardPaymentDraftAsync(
                actor,
                voucherId,
                expectedRowVersion,
                cancellationToken),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };
    }

    public async Task<VoucherResult<VoucherSnapshot>> DiscardReceiptDraftAsync(
        VoucherActor actor,
        long voucherId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.ReceiptCreate))
        {
            return Forbidden();
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid([Issue(
                VoucherIssueCodes.ValidationFailed,
                "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var lifecycle = ValidateMutableReceiptDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflict();
        }

        var result = await voucherStore.DiscardDraftAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken);

        return result.Status switch
        {
            VoucherStoreWriteStatus.Success =>
                new VoucherResult<VoucherSnapshot>(VoucherOperationStatus.Success, null, []),
            VoucherStoreWriteStatus.NotFound => NotFound(),
            VoucherStoreWriteStatus.ConcurrencyConflict => ConcurrencyConflict(),
            VoucherStoreWriteStatus.LifecycleConflict =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Only a Draft Receipt may be discarded.")),
            VoucherStoreWriteStatus.TypeMismatch =>
                Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Receipt.")),
            _ => throw new InvalidOperationException("Unknown Voucher store result.")
        };
    }

    public async Task<VoucherResult<VoucherSnapshot>> DiscardPaymentDraftAsync(
        VoucherActor actor,
        long voucherId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PaymentCreate))
        {
            return Forbidden();
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid([Issue(
                VoucherIssueCodes.ValidationFailed,
                "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var lifecycle = ValidateMutablePaymentDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflict();
        }

        var result = await voucherStore.DiscardDraftAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken);

        return result.Status switch
        {
            VoucherStoreWriteStatus.Success =>
                new VoucherResult<VoucherSnapshot>(VoucherOperationStatus.Success, null, []),
            VoucherStoreWriteStatus.NotFound => NotFound(),
            VoucherStoreWriteStatus.ConcurrencyConflict => ConcurrencyConflict(),
            VoucherStoreWriteStatus.LifecycleConflict =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Only a Draft Payment may be discarded.")),
            VoucherStoreWriteStatus.TypeMismatch =>
                Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Payment.")),
            _ => throw new InvalidOperationException("Unknown Voucher store result.")
        };
    }

    public async Task<VoucherResult<VoucherPostOutcomeSnapshot>> PostVoucherAsync(
        VoucherActor actor,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFoundPost();
        }

        return existing.VoucherType switch
        {
            VoucherType.Receipt => await PostReceiptAsync(
                actor,
                voucherId,
                commandId,
                expectedRowVersion,
                cancellationToken),
            VoucherType.Payment => await PostPaymentAsync(
                actor,
                voucherId,
                commandId,
                expectedRowVersion,
                cancellationToken),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };
    }

    public async Task<VoucherResult<VoucherPostOutcomeSnapshot>> PostReceiptAsync(
        VoucherActor actor,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.ReceiptPost))
        {
            return ForbiddenPost();
        }

        if (commandId == Guid.Empty)
        {
            return InvalidPost([
                Issue(VoucherIssueCodes.ValidationFailed, "CommandId is required.")
            ]);
        }

        if (expectedRowVersion.Length != 8)
        {
            return InvalidPost([
                Issue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be an 8-byte SQL Server rowversion token.")
            ]);
        }

        var resolvedCommand = await voucherStore.ResolvePostCommandAsync(
            actor.CompanyId,
            voucherId,
            commandId,
            expectedRowVersion,
            cancellationToken);
        if (resolvedCommand is not null)
        {
            return MapPostStoreResult(resolvedCommand);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFoundPost();
        }

        var lifecycle = ValidateMutableReceiptDraft(existing);
        if (lifecycle is not null)
        {
            return new VoucherResult<VoucherPostOutcomeSnapshot>(
                lifecycle.Status,
                null,
                lifecycle.Issues);
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflictPost();
        }

        var definition = Definition(existing);
        var issues = ReceiptVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Receipt,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidatePostingDateAsync(actor.CompanyId, existing.PostingDate, issues, cancellationToken);

        if (issues.Count > 0)
        {
            return InvalidPost(issues);
        }

        return MapPostStoreResult(await voucherStore.PostReceiptAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            commandId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken));
    }

    public async Task<VoucherResult<VoucherPostOutcomeSnapshot>> PostPaymentAsync(
        VoucherActor actor,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.PaymentPost))
        {
            return ForbiddenPost();
        }

        if (commandId == Guid.Empty)
        {
            return InvalidPost([
                Issue(VoucherIssueCodes.ValidationFailed, "CommandId is required.")
            ]);
        }

        if (expectedRowVersion.Length != 8)
        {
            return InvalidPost([
                Issue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be an 8-byte SQL Server rowversion token.")
            ]);
        }

        var resolvedCommand = await voucherStore.ResolvePaymentPostCommandAsync(
            actor.CompanyId,
            voucherId,
            commandId,
            expectedRowVersion,
            cancellationToken);
        if (resolvedCommand is not null)
        {
            return MapPaymentPostStoreResult(resolvedCommand);
        }

        var existing = await voucherStore.GetAsync(actor.CompanyId, voucherId, cancellationToken);
        if (existing is null)
        {
            return NotFoundPost();
        }

        var lifecycle = ValidateMutablePaymentDraft(existing);
        if (lifecycle is not null)
        {
            return new VoucherResult<VoucherPostOutcomeSnapshot>(
                lifecycle.Status,
                null,
                lifecycle.Issues);
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflictPost();
        }

        var definition = PaymentDefinition(existing);
        var issues = PaymentVoucherRules.Validate(definition)
            .Select(message => Issue(VoucherIssueCodes.ValidationFailed, message))
            .ToList();

        await ValidateMasterDataAsync(
            actor.CompanyId,
            VoucherType.Payment,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            definition.Lines,
            issues,
            cancellationToken);
        await ValidatePostingDateAsync(
            actor.CompanyId,
            existing.PostingDate,
            issues,
            cancellationToken);

        if (issues.Count > 0)
        {
            return InvalidPost(issues);
        }

        return MapPaymentPostStoreResult(await voucherStore.PostPaymentAsync(
            actor.CompanyId,
            voucherId,
            actor.UserId,
            commandId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken));
    }

    private async Task ValidateMasterDataAsync(
        long companyId,
        VoucherType voucherType,
        long cashBankAccountId,
        long? primaryPartyId,
        IReadOnlyList<VoucherLineDefinition> lines,
        List<VoucherIssue> issues,
        CancellationToken cancellationToken)
    {
        var voucherName = voucherType switch
        {
            VoucherType.Receipt => "Receipt",
            VoucherType.Payment => "Payment",
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

        var cashBankAccount = await accountStore.GetAsync(
            companyId,
            cashBankAccountId,
            cancellationToken);

        if (cashBankAccount is null)
        {
            issues.Add(Issue(
                VoucherIssueCodes.ResourceNotFound,
                "Cash/Bank Account was not found in the authenticated company."));
        }
        else
        {
            if (!cashBankAccount.IsActive)
            {
                issues.Add(Issue(VoucherIssueCodes.AccountInactive, "Cash/Bank Account is inactive."));
            }

            if (!cashBankAccount.IsPostingAccount)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.AccountNotPosting,
                    "Cash/Bank Account is not a posting account."));
            }

            if (!cashBankAccount.IsCashAccount && !cashBankAccount.IsBankAccount)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.CashBankAccountInvalid,
                    $"{voucherName} CashBankAccountId must reference a Cash or Bank account."));
            }
        }

        if (primaryPartyId is { } requiredPrimaryPartyId)
        {
            var primaryParty = await partyStore.GetAsync(
                companyId,
                requiredPrimaryPartyId,
                cancellationToken);
            if (primaryParty is null)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.ResourceNotFound,
                    "Primary Party was not found in the authenticated company."));
            }
            else
            {
                if (!primaryParty.IsActive)
                {
                    issues.Add(Issue(VoucherIssueCodes.PartyInactive, "Primary Party is inactive."));
                }

                var validRole = voucherType switch
                {
                    VoucherType.Receipt =>
                        primaryParty.PartyType is PartyType.Customer or PartyType.Both,
                    VoucherType.Payment =>
                        primaryParty.PartyType is PartyType.Supplier or PartyType.Both,
                    _ => false
                };

                if (!validRole)
                {
                    var expectedRole = voucherType == VoucherType.Receipt
                        ? "Customer or Both"
                        : "Supplier or Both";
                    issues.Add(Issue(
                        VoucherIssueCodes.PartyInvalidRole,
                        $"{voucherName} Primary Party must be {expectedRole}."));
                }
            }
        }

        var accounts = new Dictionary<long, AccountSnapshot>();
        var parties = new Dictionary<long, PartySnapshot>();

        foreach (var accountId in lines.Select(line => line.AccountId).Distinct())
        {
            var account = await accountStore.GetAsync(companyId, accountId, cancellationToken);
            if (account is not null)
            {
                accounts[accountId] = account;
            }
        }

        foreach (var partyId in lines
                     .Where(line => line.PartyId.HasValue)
                     .Select(line => line.PartyId.GetValueOrDefault())
                     .Distinct())
        {
            var party = await partyStore.GetAsync(companyId, partyId, cancellationToken);
            if (party is not null)
            {
                parties[partyId] = party;
            }
        }

        foreach (var line in lines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account))
            {
                issues.Add(Issue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Account was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!account.IsActive)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.AccountInactive,
                    $"{voucherName} allocation Account is inactive.",
                    line.LineNo));
            }

            if (!account.IsPostingAccount)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.AccountNotPosting,
                    $"{voucherName} allocation Account is not a posting account.",
                    line.LineNo));
            }

            var requiredRole = RequiredPartyRole(account);
            var partyRequired = account.RequiresParty ||
                                (account.IsControlAccount &&
                                 account.ControlAccountType is
                                     ControlAccountType.AccountsReceivable or
                                     ControlAccountType.AccountsPayable);

            if (HasInvalidPartyConfiguration(account))
            {
                issues.Add(Issue(
                    VoucherIssueCodes.AccountInvalidControlType,
                    $"{voucherName} allocation Account has inconsistent Party/control-account configuration.",
                    line.LineNo));
            }

            if (partyRequired && line.PartyId is null)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.AccountPartyRequired,
                    $"{voucherName} allocation Account requires a Party.",
                    line.LineNo));
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!parties.TryGetValue(partyId, out var party))
            {
                issues.Add(Issue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Party was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!party.IsActive)
            {
                issues.Add(Issue(
                    VoucherIssueCodes.PartyInactive,
                    $"{voucherName} allocation Party is inactive.",
                    line.LineNo));
            }

            if (!IsPartyRoleAllowed(requiredRole, party.PartyType))
            {
                issues.Add(Issue(
                    VoucherIssueCodes.PartyInvalidRole,
                    $"{voucherName} allocation Party role is incompatible with the Account requirement.",
                    line.LineNo));
            }
        }
    }

    private async Task ValidateDraftPostingDateAsync(
        long companyId,
        DateOnly postingDate,
        List<VoucherIssue> issues,
        CancellationToken cancellationToken)
    {
        var period = await fiscalPeriodService.ResolveDraftPeriodAsync(
            companyId,
            postingDate,
            cancellationToken);

        switch (period.Status)
        {
            case FiscalPeriodOperationStatus.Success:
                return;
            case FiscalPeriodOperationStatus.NotFound:
                issues.Add(Issue(VoucherIssueCodes.PeriodNotFound, "Posting date does not belong to an accounting period."));
                return;
            default:
                issues.Add(Issue(
                    VoucherIssueCodes.PostingDateOutsidePeriod,
                    period.Errors.Count > 0
                        ? string.Join(" ", period.Errors)
                        : "Posting date cannot resolve to one fiscal period."));
                return;
        }
    }

    private async Task ValidatePostingDateAsync(
        long companyId,
        DateOnly postingDate,
        List<VoucherIssue> issues,
        CancellationToken cancellationToken)
    {
        var period = await fiscalPeriodService.ResolvePostingPeriodAsync(
            companyId,
            postingDate,
            cancellationToken);

        switch (period.Status)
        {
            case FiscalPeriodOperationStatus.Success:
                return;
            case FiscalPeriodOperationStatus.NotFound:
                issues.Add(Issue(
                    VoucherIssueCodes.PeriodNotFound,
                    "Posting date does not belong to an accounting period."));
                return;
            case FiscalPeriodOperationStatus.PeriodLocked:
                issues.Add(Issue(
                    VoucherIssueCodes.PeriodLocked,
                    "Posting period is locked."));
                return;
            default:
                issues.Add(Issue(
                    VoucherIssueCodes.PostingDateOutsidePeriod,
                    period.Errors.Count > 0
                        ? string.Join(" ", period.Errors)
                        : "Posting date cannot resolve to one open fiscal period."));
                return;
        }
    }

    private static PartyRoleRequirement RequiredPartyRole(AccountSnapshot account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? account.PartyRoleRequirement
                : PartyRoleRequirement.None;
        }

        return account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable => PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsPayable => PartyRoleRequirement.SupplierOrBoth,
            _ => PartyRoleRequirement.None
        };
    }

    private static bool HasInvalidPartyConfiguration(AccountSnapshot account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? account.PartyRoleRequirement == PartyRoleRequirement.None
                : account.PartyRoleRequirement != PartyRoleRequirement.None;
        }

        if (!account.RequiresParty)
        {
            return true;
        }

        return account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable =>
                account.PartyRoleRequirement is not
                    (PartyRoleRequirement.CustomerOrBoth or PartyRoleRequirement.AnyParty),
            ControlAccountType.AccountsPayable =>
                account.PartyRoleRequirement is not
                    (PartyRoleRequirement.SupplierOrBoth or PartyRoleRequirement.AnyParty),
            _ => true
        };
    }

    private static bool IsPartyRoleAllowed(
        PartyRoleRequirement requirement,
        PartyType partyType) =>
        requirement switch
        {
            PartyRoleRequirement.None => true,
            PartyRoleRequirement.AnyParty => true,
            PartyRoleRequirement.CustomerOrBoth =>
                partyType is PartyType.Customer or PartyType.Both,
            PartyRoleRequirement.SupplierOrBoth =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };

    private static VoucherResult<VoucherSnapshot>? ValidateMutableReceiptDraft(VoucherSnapshot voucher)
    {
        if (voucher.VoucherType != VoucherType.Receipt)
        {
            return Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Receipt."));
        }

        return voucher.Status switch
        {
            VoucherStatus.Draft => null,
            VoucherStatus.Posted =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Posted Receipt payload is immutable.")),
            VoucherStatus.Reversed =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyReversed, "Reversed Receipt payload is immutable.")),
            _ => throw new InvalidOperationException("Unknown Voucher status.")
        };
    }

    private static VoucherResult<VoucherSnapshot>? ValidateMutablePaymentDraft(VoucherSnapshot voucher)
    {
        if (voucher.VoucherType != VoucherType.Payment)
        {
            return Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Payment."));
        }

        return voucher.Status switch
        {
            VoucherStatus.Draft => null,
            VoucherStatus.Posted =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Posted Payment payload is immutable.")),
            VoucherStatus.Reversed =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyReversed, "Reversed Payment payload is immutable.")),
            _ => throw new InvalidOperationException("Unknown Voucher status.")
        };
    }

    private static ReceiptVoucherDraftDefinition Definition(CreateReceiptDraftCommand command) =>
        new(
            command.VoucherDate,
            command.PostingDate,
            command.CashBankAccountId,
            command.PrimaryPartyId,
            command.CounterpartyName,
            command.ReferenceNo,
            command.PaymentMethod,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static PaymentVoucherDraftDefinition Definition(CreatePaymentDraftCommand command) =>
        new(
            command.VoucherDate,
            command.PostingDate,
            command.CashBankAccountId,
            command.PrimaryPartyId,
            command.CounterpartyName,
            command.ReferenceNo,
            command.PaymentMethod,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static ReceiptVoucherDraftDefinition Definition(ReplaceReceiptDraftCommand command) =>
        new(
            command.VoucherDate,
            command.PostingDate,
            command.CashBankAccountId,
            command.PrimaryPartyId,
            command.CounterpartyName,
            command.ReferenceNo,
            command.PaymentMethod,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static PaymentVoucherDraftDefinition Definition(ReplacePaymentDraftCommand command) =>
        new(
            command.VoucherDate,
            command.PostingDate,
            command.CashBankAccountId,
            command.PrimaryPartyId,
            command.CounterpartyName,
            command.ReferenceNo,
            command.PaymentMethod,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static ReceiptVoucherDraftDefinition Definition(VoucherSnapshot voucher) =>
        new(
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            voucher.PaymentMethod,
            voucher.Description,
            voucher.Lines.Select(line => new VoucherLineDefinition(
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo)).ToArray());

    private static PaymentVoucherDraftDefinition PaymentDefinition(VoucherSnapshot voucher) =>
        new(
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            voucher.PaymentMethod,
            voucher.Description,
            voucher.Lines.Select(line => new VoucherLineDefinition(
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo)).ToArray());

    private static VoucherLineDefinition LineDefinition(VoucherLineCommand line) =>
        new(
            line.LineNo,
            line.AccountId,
            line.PartyId,
            line.Amount,
            line.Description,
            line.ReferenceNo);

    private static VoucherDraftMutation Mutation(ReceiptVoucherDraftDefinition definition) =>
        new(
            VoucherType.Receipt,
            definition.VoucherDate,
            definition.PostingDate,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            NormalizeOptional(definition.CounterpartyName),
            NormalizeOptional(definition.ReferenceNo),
            definition.PaymentMethod,
            definition.Description.Trim(),
            ReceiptVoucherRules.CalculateAmount(definition.Lines),
            definition.Lines
                .OrderBy(line => line.LineNo)
                .Select(line => new VoucherLineMutation(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    NormalizeOptional(line.Description),
                    NormalizeOptional(line.ReferenceNo)))
                .ToArray());

    private static VoucherDraftMutation Mutation(PaymentVoucherDraftDefinition definition) =>
        new(
            VoucherType.Payment,
            definition.VoucherDate,
            definition.PostingDate,
            definition.CashBankAccountId,
            definition.PrimaryPartyId,
            NormalizeOptional(definition.CounterpartyName),
            NormalizeOptional(definition.ReferenceNo),
            definition.PaymentMethod,
            definition.Description.Trim(),
            PaymentVoucherRules.CalculateAmount(definition.Lines),
            definition.Lines
                .OrderBy(line => line.LineNo)
                .Select(line => new VoucherLineMutation(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    NormalizeOptional(line.Description),
                    NormalizeOptional(line.ReferenceNo)))
                .ToArray());

    private static VoucherResult<VoucherSnapshot> MapStoreWrite(VoucherStoreWriteResult result) =>
        result.Status switch
        {
            VoucherStoreWriteStatus.Success when result.Voucher is not null => Success(result.Voucher),
            VoucherStoreWriteStatus.NotFound => NotFound(),
            VoucherStoreWriteStatus.ConcurrencyConflict => ConcurrencyConflict(),
            VoucherStoreWriteStatus.LifecycleConflict =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Only a Draft Receipt may be changed.")),
            VoucherStoreWriteStatus.TypeMismatch =>
                Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Receipt.")),
            _ => throw new InvalidOperationException("Unknown Voucher store result.")
        };

    private static VoucherResult<VoucherSnapshot> MapPaymentStoreWrite(VoucherStoreWriteResult result) =>
        result.Status switch
        {
            VoucherStoreWriteStatus.Success when result.Voucher is not null => Success(result.Voucher),
            VoucherStoreWriteStatus.NotFound => NotFound(),
            VoucherStoreWriteStatus.ConcurrencyConflict => ConcurrencyConflict(),
            VoucherStoreWriteStatus.LifecycleConflict =>
                Conflict(Issue(VoucherIssueCodes.VoucherAlreadyPosted, "Only a Draft Payment may be changed.")),
            VoucherStoreWriteStatus.TypeMismatch =>
                Conflict(Issue(VoucherIssueCodes.VoucherTypeMismatch, "The Voucher is not a Payment.")),
            _ => throw new InvalidOperationException("Unknown Voucher store result.")
        };

    private static VoucherResult<VoucherPostOutcomeSnapshot> MapPostStoreResult(
        VoucherPostStoreResult result) =>
        result.Status switch
        {
            VoucherPostStoreStatus.Success when result.Outcome is not null =>
                new VoucherResult<VoucherPostOutcomeSnapshot>(
                    VoucherOperationStatus.Success,
                    result.Outcome,
                    []),
            VoucherPostStoreStatus.NotFound => NotFoundPost(),
            VoucherPostStoreStatus.ConcurrencyConflict => ConcurrencyConflictPost(),
            VoucherPostStoreStatus.LifecycleConflict =>
                ConflictPost(Issue(
                    VoucherIssueCodes.VoucherAlreadyPosted,
                    "Only a Draft Receipt may be posted.")),
            VoucherPostStoreStatus.TypeMismatch =>
                ConflictPost(Issue(
                    VoucherIssueCodes.VoucherTypeMismatch,
                    "The Voucher is not a Receipt.")),
            VoucherPostStoreStatus.ValidationFailed =>
                InvalidPost(result.Issues),
            VoucherPostStoreStatus.PeriodLocked =>
                new VoucherResult<VoucherPostOutcomeSnapshot>(
                    VoucherOperationStatus.PeriodLocked,
                    null,
                    result.Issues),
            VoucherPostStoreStatus.CommandConflict =>
                ConflictPost(
                    result.Issues.Count > 0
                        ? result.Issues[0]
                        : Issue(
                            VoucherIssueCodes.CommandInProgress,
                            "The Receipt posting command cannot be resolved.")),
            _ => throw new InvalidOperationException("Unknown Voucher post store result.")
        };

    private static VoucherResult<VoucherPostOutcomeSnapshot> MapPaymentPostStoreResult(
        VoucherPostStoreResult result) =>
        result.Status switch
        {
            VoucherPostStoreStatus.Success when result.Outcome is not null =>
                new VoucherResult<VoucherPostOutcomeSnapshot>(
                    VoucherOperationStatus.Success,
                    result.Outcome,
                    []),
            VoucherPostStoreStatus.NotFound => NotFoundPost(),
            VoucherPostStoreStatus.ConcurrencyConflict => ConcurrencyConflictPost(),
            VoucherPostStoreStatus.LifecycleConflict =>
                ConflictPost(Issue(
                    VoucherIssueCodes.VoucherAlreadyPosted,
                    "Only a Draft Payment may be posted.")),
            VoucherPostStoreStatus.TypeMismatch =>
                ConflictPost(Issue(
                    VoucherIssueCodes.VoucherTypeMismatch,
                    "The Voucher is not a Payment.")),
            VoucherPostStoreStatus.ValidationFailed =>
                InvalidPost(result.Issues),
            VoucherPostStoreStatus.PeriodLocked =>
                new VoucherResult<VoucherPostOutcomeSnapshot>(
                    VoucherOperationStatus.PeriodLocked,
                    null,
                    result.Issues),
            VoucherPostStoreStatus.CommandConflict =>
                ConflictPost(
                    result.Issues.Count > 0
                        ? result.Issues[0]
                        : Issue(
                            VoucherIssueCodes.CommandInProgress,
                            "The Payment posting command cannot be resolved.")),
            _ => throw new InvalidOperationException("Unknown Voucher post store result.")
        };

    private static bool HasPermission(VoucherActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static VoucherIssue Issue(string code, string message, int? lineNo = null) =>
        new(code, message, lineNo);

    private static VoucherResult<VoucherSnapshot> Success(VoucherSnapshot voucher) =>
        new(VoucherOperationStatus.Success, voucher, []);

    private static VoucherResult<VoucherSnapshot> Forbidden() =>
        new(VoucherOperationStatus.Forbidden, null, []);

    private static VoucherResult<VoucherSnapshot> NotFound() =>
        new(VoucherOperationStatus.NotFound, null, []);

    private static VoucherResult<VoucherSnapshot> Invalid(IReadOnlyList<VoucherIssue> issues) =>
        new(VoucherOperationStatus.ValidationFailed, null, issues);

    private static VoucherResult<VoucherSnapshot> ConcurrencyConflict() =>
        new(
            VoucherOperationStatus.ConcurrencyConflict,
            null,
            [Issue(VoucherIssueCodes.ConcurrencyConflict, "Voucher rowversion is stale.")]);

    private static VoucherResult<VoucherSnapshot> Conflict(VoucherIssue issue) =>
        new(VoucherOperationStatus.Conflict, null, [issue]);

    private static VoucherResult<VoucherPostOutcomeSnapshot> ForbiddenPost() =>
        new(VoucherOperationStatus.Forbidden, null, []);

    private static VoucherResult<VoucherPostOutcomeSnapshot> NotFoundPost() =>
        new(VoucherOperationStatus.NotFound, null, []);

    private static VoucherResult<VoucherPostOutcomeSnapshot> InvalidPost(
        IReadOnlyList<VoucherIssue> issues) =>
        new(VoucherOperationStatus.ValidationFailed, null, issues);

    private static VoucherResult<VoucherPostOutcomeSnapshot> ConcurrencyConflictPost() =>
        new(
            VoucherOperationStatus.ConcurrencyConflict,
            null,
            [Issue(VoucherIssueCodes.ConcurrencyConflict, "Voucher rowversion is stale.")]);

    private static VoucherResult<VoucherPostOutcomeSnapshot> ConflictPost(VoucherIssue issue) =>
        new(VoucherOperationStatus.Conflict, null, [issue]);
}
