using System.Globalization;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Application.Journals;

public static class JournalIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string AccountInactive = "ACCOUNT_INACTIVE";
    public const string AccountNotPosting = "ACCOUNT_NOT_POSTING";
    public const string AccountPartyRequired = "ACCOUNT_PARTY_REQUIRED";
    public const string AccountInvalidControlType = "ACCOUNT_INVALID_CONTROL_TYPE";
    public const string PartyInvalidRole = "PARTY_INVALID_ROLE";
    public const string PartyInactive = "PARTY_INACTIVE";
    public const string PeriodNotFound = "PERIOD_NOT_FOUND";
    public const string PeriodLocked = "PERIOD_LOCKED";
    public const string PostingDateOutsidePeriod = "POSTING_DATE_OUTSIDE_PERIOD";
    public const string JournalUnbalanced = "JOURNAL_UNBALANCED";
    public const string JournalTooFewLines = "JOURNAL_TOO_FEW_LINES";
    public const string JournalInvalidLineSide = "JOURNAL_INVALID_LINE_SIDE";
    public const string JournalAlreadyPosted = "JOURNAL_ALREADY_POSTED";
    public const string JournalAlreadyReversed = "JOURNAL_ALREADY_REVERSED";
    public const string JournalNotPosted = "JOURNAL_NOT_POSTED";
    public const string JournalReversalSourceInvalid = "JOURNAL_REVERSAL_SOURCE_INVALID";
    public const string VoucherLinkedJournalRequiresVoucherReversal = "VOUCHER_LINKED_JOURNAL_REQUIRES_VOUCHER_REVERSAL";
    public const string JournalTreasuryLinked = "JOURNAL_TREASURY_LINKED";
    public const string JournalInventoryLinked = "JOURNAL_INVENTORY_LINKED";
    public const string InventoryControlDirectPostingBlocked = "JOURNAL_INVENTORY_CONTROL_DIRECT_POSTING_BLOCKED";
    public const string JournalFixedAssetLinked = "JOURNAL_FIXED_ASSET_LINKED";
    public const string FixedAssetControlDirectPostingBlocked = "JOURNAL_FIXED_ASSET_CONTROL_DIRECT_POSTING_BLOCKED";
    public const string YearEndCloseReversalRequired = "YEAR_END_CLOSE_REVERSAL_REQUIRED";
    public const string JournalPayrollLinked = "JOURNAL_PAYROLL_LINKED";
    public const string JournalBankReconciled = "JOURNAL_BANK_RECONCILED";
    public const string ReversalReasonRequired = "REVERSAL_REASON_REQUIRED";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "COMMAND_IN_PROGRESS";
    public const string DimensionInvalid = "DIMENSION_INVALID";
    public const string WorkflowApprovalRequired = "WORKFLOW_APPROVAL_REQUIRED";
    public const string WorkflowApprovalPending = "WORKFLOW_APPROVAL_PENDING";
    public const string WorkflowApprovalStale = "WORKFLOW_APPROVAL_STALE";
    public const string WorkflowApprovalRejected = "WORKFLOW_APPROVAL_REJECTED";
}

public sealed record JournalActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record JournalLineCommand(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignment? Dimensions = null);

public sealed record CreateJournalDraftCommand(
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<JournalLineCommand> Lines);

public sealed record ReplaceJournalDraftCommand(
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<JournalLineCommand> Lines,
    byte[] RowVersion);

public sealed record JournalLineSnapshot(
    long Id,
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignment? Dimensions = null);

public sealed record JournalSnapshot(
    long Id,
    long CompanyId,
    string? JournalNo,
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    long FiscalYearId,
    long AccountingPeriodId,
    string? ReferenceNo,
    string Description,
    JournalStatus Status,
    decimal TotalDebit,
    decimal TotalCredit,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? PostedByUserId,
    DateTime? PostedAtUtc,
    long? ReversalOfJournalEntryId,
    string? ReversalReason,
    byte[] RowVersion,
    IReadOnlyList<JournalLineSnapshot> Lines);

public sealed record JournalPostOutcomeSnapshot(
    long JournalEntryId,
    string JournalNo,
    JournalStatus Status,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    long PostedByUserId,
    DateTime PostedAtUtc,
    byte[] RowVersion);

public sealed record ReverseJournalCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason);

public sealed record JournalReversalOutcomeSnapshot(
    long OriginalJournalEntryId,
    long ReversalJournalEntryId,
    string JournalNo,
    JournalStatus Status,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string Reason,
    long PostedByUserId,
    DateTime PostedAtUtc,
    byte[] RowVersion);

public sealed record JournalLineMutation(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignment? Dimensions = null);

public sealed record JournalDraftMutation(
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    long FiscalYearId,
    long AccountingPeriodId,
    string? ReferenceNo,
    string Description,
    decimal TotalDebit,
    decimal TotalCredit,
    IReadOnlyList<JournalLineMutation> Lines);

public enum JournalStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    LifecycleConflict = 3
}

public sealed record JournalStoreWriteResult(
    JournalStoreWriteStatus Status,
    JournalSnapshot? Journal);

public enum JournalPostStoreStatus
{
    Success = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    LifecycleConflict = 3,
    ValidationFailed = 4,
    PeriodLocked = 5,
    CommandConflict = 6
}

public sealed record JournalPostStoreResult(
    JournalPostStoreStatus Status,
    JournalPostOutcomeSnapshot? Outcome,
    IReadOnlyList<JournalIssue> Issues);

public enum JournalReverseStoreStatus
{
    Success = 0,
    NotFound = 1,
    LifecycleConflict = 2,
    ValidationFailed = 3,
    PeriodLocked = 4,
    CommandConflict = 5
}

public sealed record JournalReverseStoreResult(
    JournalReverseStoreStatus Status,
    JournalReversalOutcomeSnapshot? Outcome,
    IReadOnlyList<JournalIssue> Issues);

public interface IJournalStore
{
    Task<JournalSnapshot?> GetAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken);

    Task<JournalStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        CancellationToken cancellationToken);

    Task<JournalStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<JournalStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<JournalPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<JournalPostStoreResult> PostDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<JournalReverseStoreResult?> ResolveReverseCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken);

    Task<JournalReverseStoreResult> ReversePostedAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken);
}

public enum JournalOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    ConcurrencyConflict = 4,
    Conflict = 5,
    PeriodLocked = 6
}

public sealed record JournalIssue(
    string Code,
    string Message,
    int? LineNo = null);

public sealed record JournalResult<T>(
    JournalOperationStatus Status,
    T? Value,
    IReadOnlyList<JournalIssue> Issues);

public sealed record JournalPostingPreparation(
    long FiscalYearId,
    long AccountingPeriodId,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed class JournalService(
    IJournalStore journalStore,
    IAccountStore accountStore,
    IPartyStore partyStore,
    FiscalPeriodService fiscalPeriodService,
    WorkflowService workflowService,
    WorkflowApprovalGate workflowApprovalGate,
    OrganizationalDimensionService? dimensionService = null)
{
    public const string ManualJournalPolicyKey = "manual-journal";
    public const string ManualJournalSubjectType = "ManualJournal";
    public async Task<JournalResult<JournalSnapshot>> GetAsync(
        JournalActor actor,
        long journalId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.JournalView))
        {
            return Forbidden<JournalSnapshot>();
        }

        var journal = await journalStore.GetAsync(actor.CompanyId, journalId, cancellationToken);
        return journal is null
            ? NotFound<JournalSnapshot>()
            : Success(journal);
    }

    public async Task<JournalResult<JournalSnapshot>> CreateDraftAsync(
        JournalActor actor,
        CreateJournalDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        if (!HasPermission(actor, PermissionKeys.JournalCreate))
        {
            return Forbidden<JournalSnapshot>();
        }

        var definition = Definition(command);
        var issues = ValidateManualDraft(definition);
        if (issues.Count > 0)
        {
            return Invalid<JournalSnapshot>(issues);
        }

        var period = await fiscalPeriodService.ResolveDraftPeriodAsync(
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        var periodFailure = MapPeriodFailure<JournalSnapshot>(period);
        if (periodFailure is not null)
        {
            return periodFailure;
        }

        var resolvedPeriod = period.Value
            ?? throw new InvalidOperationException("Successful draft-period resolution did not return a period.");
        var result = await journalStore.CreateDraftAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition, resolvedPeriod),
            cancellationToken);

        return MapStoreWrite(result);
    }

    public async Task<JournalResult<JournalSnapshot>> ReplaceDraftAsync(
        JournalActor actor,
        long journalId,
        ReplaceJournalDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);
        ArgumentNullException.ThrowIfNull(command.RowVersion);

        if (!HasPermission(actor, PermissionKeys.JournalEditDraft))
        {
            return Forbidden<JournalSnapshot>();
        }

        if (command.RowVersion.Length != 8)
        {
            return Invalid<JournalSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await journalStore.GetAsync(actor.CompanyId, journalId, cancellationToken);
        if (existing is null)
        {
            return NotFound<JournalSnapshot>();
        }

        var lifecycle = ValidateMutableDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(command.RowVersion))
        {
            return ConcurrencyConflict<JournalSnapshot>();
        }

        var definition = Definition(command);
        var issues = ValidateManualDraft(definition);
        if (issues.Count > 0)
        {
            return Invalid<JournalSnapshot>(issues);
        }

        var period = await fiscalPeriodService.ResolveDraftPeriodAsync(
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        var periodFailure = MapPeriodFailure<JournalSnapshot>(period);
        if (periodFailure is not null)
        {
            return periodFailure;
        }

        var resolvedPeriod = period.Value
            ?? throw new InvalidOperationException("Successful draft-period resolution did not return a period.");
        var result = await journalStore.ReplaceDraftAsync(
            actor.CompanyId,
            journalId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            Mutation(definition, resolvedPeriod),
            command.RowVersion,
            cancellationToken);

        return MapStoreWrite(result);
    }

    public async Task<JournalResult<JournalSnapshot>> DiscardDraftAsync(
        JournalActor actor,
        long journalId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.JournalEditDraft))
        {
            return Forbidden<JournalSnapshot>();
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid<JournalSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var existing = await journalStore.GetAsync(actor.CompanyId, journalId, cancellationToken);
        if (existing is null)
        {
            return NotFound<JournalSnapshot>();
        }

        var lifecycle = ValidateMutableDraft(existing);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflict<JournalSnapshot>();
        }

        var result = await journalStore.DiscardDraftAsync(
            actor.CompanyId,
            journalId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken);

        return result.Status switch
        {
            JournalStoreWriteStatus.Success =>
                new JournalResult<JournalSnapshot>(JournalOperationStatus.Success, null, []),
            JournalStoreWriteStatus.NotFound =>
                NotFound<JournalSnapshot>(),
            JournalStoreWriteStatus.ConcurrencyConflict =>
                ConcurrencyConflict<JournalSnapshot>(),
            JournalStoreWriteStatus.LifecycleConflict =>
                Conflict<JournalSnapshot>(
                    Issue(JournalIssueCodes.JournalAlreadyPosted, "Only a Draft Journal may be discarded.")),
            _ => throw new InvalidOperationException("Unknown journal store result.")
        };
    }

    public async Task<JournalResult<WorkflowSnapshot>> SubmitForApprovalAsync(
        JournalActor actor,
        long journalId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.JournalPost) ||
            !HasPermission(actor, PermissionKeys.WorkflowSubmit))
        {
            return Forbidden<WorkflowSnapshot>();
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid<WorkflowSnapshot>(
                [Issue(
                    JournalIssueCodes.ValidationFailed,
                    "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var preparation = await ValidateForPostingAsync(
            actor,
            journalId,
            expectedRowVersion,
            cancellationToken);
        if (preparation.Status != JournalOperationStatus.Success)
        {
            return new JournalResult<WorkflowSnapshot>(
                preparation.Status,
                null,
                preparation.Issues);
        }

        var journal = await journalStore.GetAsync(
            actor.CompanyId,
            journalId,
            cancellationToken);
        if (journal is null)
        {
            return NotFound<WorkflowSnapshot>();
        }

        var binding = ApprovalBinding(journal);
        var workflow = await workflowService.SubmitAsync(
            ToWorkflowActor(actor),
            new SubmitWorkflowCommand(
                ManualJournalPolicyKey,
                ManualJournalSubjectType,
                journal.Id,
                journal.TotalDebit,
                binding.PayloadVersion,
                binding.PayloadHash),
            cancellationToken);

        return workflow.Status switch
        {
            WorkflowOperationStatus.Success when workflow.Workflow is not null =>
                Success(workflow.Workflow),
            WorkflowOperationStatus.Forbidden =>
                Forbidden<WorkflowSnapshot>(),
            WorkflowOperationStatus.NotFound =>
                NotFound<WorkflowSnapshot>(),
            WorkflowOperationStatus.ValidationFailed =>
                Invalid<WorkflowSnapshot>(
                    workflow.Errors.Select(error =>
                        Issue(JournalIssueCodes.ValidationFailed, error)).ToArray()),
            WorkflowOperationStatus.Conflict or
            WorkflowOperationStatus.ConcurrencyConflict or
            WorkflowOperationStatus.StalePayload or
            WorkflowOperationStatus.InvalidState =>
                Conflict<WorkflowSnapshot>(
                    Issue(
                        JournalIssueCodes.WorkflowApprovalRequired,
                        string.Join(" ", workflow.Errors))),
            _ => throw new InvalidOperationException("Unknown workflow submission result.")
        };
    }

    public async Task<JournalResult<JournalPostOutcomeSnapshot>> PostAsync(
        JournalActor actor,
        long journalId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.JournalPost))
        {
            return Forbidden<JournalPostOutcomeSnapshot>();
        }

        if (commandId == Guid.Empty)
        {
            return Invalid<JournalPostOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "CommandId is required.")]);
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid<JournalPostOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var resolvedCommand = await journalStore.ResolvePostCommandAsync(
            actor.CompanyId,
            journalId,
            commandId,
            expectedRowVersion,
            cancellationToken);
        if (resolvedCommand is not null)
        {
            return MapPostResult(resolvedCommand);
        }

        var workflowRequired = await workflowApprovalGate.IsPolicyRequiredAsync(
            actor.CompanyId,
            ManualJournalPolicyKey,
            actor.OccurredAtUtc,
            cancellationToken);
        if (workflowRequired)
        {
            var currentJournal = await journalStore.GetAsync(
                actor.CompanyId,
                journalId,
                cancellationToken);
            if (currentJournal is null)
            {
                return NotFound<JournalPostOutcomeSnapshot>();
            }

            var gate = await workflowApprovalGate.CheckAsync(
                actor.CompanyId,
                ManualJournalPolicyKey,
                ManualJournalSubjectType,
                currentJournal.Id,
                ApprovalBinding(currentJournal),
                cancellationToken,
                requiredAmount: Math.Max(currentJournal.TotalDebit, currentJournal.TotalCredit));

            if (gate.Status != WorkflowApprovalGateStatus.Approved)
            {
                return Conflict<JournalPostOutcomeSnapshot>(
                    ApprovalIssue(gate));
            }
        }

        var preparation = await ValidateForPostingAsync(
            actor,
            journalId,
            expectedRowVersion,
            cancellationToken);

        if (preparation.Status != JournalOperationStatus.Success)
        {
            var completedDuringPreparation = await journalStore.ResolvePostCommandAsync(
                actor.CompanyId,
                journalId,
                commandId,
                expectedRowVersion,
                cancellationToken);
            if (completedDuringPreparation is not null)
            {
                return MapPostResult(completedDuringPreparation);
            }

            return new JournalResult<JournalPostOutcomeSnapshot>(
                preparation.Status,
                null,
                preparation.Issues);
        }

        var result = await journalStore.PostDraftAsync(
            actor.CompanyId,
            journalId,
            actor.UserId,
            commandId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            expectedRowVersion,
            cancellationToken);

        return MapPostResult(result);
    }

    public async Task<JournalResult<JournalReversalOutcomeSnapshot>> ReverseAsync(
        JournalActor actor,
        long journalId,
        ReverseJournalCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.JournalPost))
        {
            return Forbidden<JournalReversalOutcomeSnapshot>();
        }

        if (command.CommandId == Guid.Empty)
        {
            return Invalid<JournalReversalOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "CommandId is required.")]);
        }

        var reason = NormalizeOptional(command.Reason);
        if (reason is null)
        {
            return Invalid<JournalReversalOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ReversalReasonRequired, "Reversal reason is required.")]);
        }

        if (reason.Length > 500)
        {
            return Invalid<JournalReversalOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "Reversal reason must not exceed 500 characters.")]);
        }

        if (command.PostingDate == default)
        {
            return Invalid<JournalReversalOutcomeSnapshot>(
                [Issue(JournalIssueCodes.ValidationFailed, "Reversal posting date is required.")]);
        }

        var resolvedCommand = await journalStore.ResolveReverseCommandAsync(
            actor.CompanyId,
            journalId,
            command.CommandId,
            command.PostingDate,
            reason,
            cancellationToken);
        if (resolvedCommand is not null)
        {
            return MapReverseResult(resolvedCommand);
        }

        var original = await journalStore.GetAsync(actor.CompanyId, journalId, cancellationToken);
        if (original is null)
        {
            return NotFound<JournalReversalOutcomeSnapshot>();
        }

        if (original.Status != JournalStatus.Posted)
        {
            return Conflict<JournalReversalOutcomeSnapshot>(
                Issue(JournalIssueCodes.JournalNotPosted, "Only a Posted Journal may be reversed."));
        }

        if (original.JournalType == JournalType.Reversal)
        {
            return Conflict<JournalReversalOutcomeSnapshot>(
                Issue(
                    JournalIssueCodes.JournalReversalSourceInvalid,
                    "A reversal Journal cannot be reversed again in V1."));
        }

        if (original.JournalType == JournalType.YearEndClose)
        {
            return Conflict<JournalReversalOutcomeSnapshot>(
                Issue(
                    JournalIssueCodes.YearEndCloseReversalRequired,
                    "Year-end closing journals must be reversed through the governed Year-End Close reversal workflow."));
        }

        if (original.JournalType == JournalType.PayrollRun)
        {
            return Conflict<JournalReversalOutcomeSnapshot>(
                Issue(
                    JournalIssueCodes.JournalPayrollLinked,
                    "Payroll-generated journals must be reversed through the governed Payroll reversal workflow."));
        }

        var period = await fiscalPeriodService.ResolvePostingPeriodAsync(
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        var periodFailure = MapPeriodFailure<JournalReversalOutcomeSnapshot>(period);
        if (periodFailure is not null)
        {
            return periodFailure;
        }

        var resolvedPeriod = period.Value
            ?? throw new InvalidOperationException("Successful reversal-period resolution did not return a period.");

        var result = await journalStore.ReversePostedAsync(
            actor.CompanyId,
            journalId,
            actor.UserId,
            command.CommandId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            command.PostingDate,
            resolvedPeriod.FiscalYearId,
            resolvedPeriod.Id,
            reason,
            cancellationToken);

        return MapReverseResult(result);
    }

    public async Task<JournalResult<JournalPostingPreparation>> ValidateForPostingAsync(
        JournalActor actor,
        long journalId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, PermissionKeys.JournalPost))
        {
            return Forbidden<JournalPostingPreparation>();
        }

        if (expectedRowVersion.Length != 8)
        {
            return Invalid<JournalPostingPreparation>(
                [Issue(JournalIssueCodes.ValidationFailed, "RowVersion must be an 8-byte SQL Server rowversion token.")]);
        }

        var journal = await journalStore.GetAsync(actor.CompanyId, journalId, cancellationToken);
        if (journal is null)
        {
            return NotFound<JournalPostingPreparation>();
        }

        var lifecycle = ValidatePostingLifecycle(journal);
        if (lifecycle is not null)
        {
            return lifecycle;
        }

        if (!journal.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ConcurrencyConflict<JournalPostingPreparation>();
        }

        var definition = Definition(journal);
        var issues = ValidatePostingRules(definition);
        if (issues.Count > 0)
        {
            return Invalid<JournalPostingPreparation>(issues);
        }

        var period = await fiscalPeriodService.ResolvePostingPeriodAsync(
            actor.CompanyId,
            journal.PostingDate,
            cancellationToken);
        var periodFailure = MapPeriodFailure<JournalPostingPreparation>(period);
        if (periodFailure is not null)
        {
            return periodFailure;
        }

        var resolvedPeriod = period.Value
            ?? throw new InvalidOperationException("Successful posting-period resolution did not return a period.");

        if (journal.FiscalYearId != resolvedPeriod.FiscalYearId ||
            journal.AccountingPeriodId != resolvedPeriod.Id)
        {
            return Conflict<JournalPostingPreparation>(
                Issue(
                    JournalIssueCodes.PostingDateOutsidePeriod,
                    "Stored Journal fiscal-period identity does not match its posting date."));
        }

        issues = await ValidateAccountsAndPartiesAsync(
            actor.CompanyId,
            journal.PostingDate,
            journal.Lines,
            cancellationToken);
        if (issues.Count > 0)
        {
            return Invalid<JournalPostingPreparation>(issues);
        }

        var totals = JournalRules.CalculateTotals(definition.Lines);
        return Success(new JournalPostingPreparation(
            resolvedPeriod.FiscalYearId,
            resolvedPeriod.Id,
            totals.Debit,
            totals.Credit));
    }

    private async Task<List<JournalIssue>> ValidateAccountsAndPartiesAsync(
        long companyId,
        DateOnly effectiveDate,
        IReadOnlyList<JournalLineSnapshot> lines,
        CancellationToken cancellationToken)
    {
        var issues = new List<JournalIssue>();
        var accounts = new Dictionary<long, AccountSnapshot>();
        var parties = new Dictionary<long, PartySnapshot>();

        foreach (var accountId in lines.Select(line => line.AccountId).Distinct())
        {
            var account = await accountStore.GetAsync(companyId, accountId, cancellationToken);
            if (account is not null)
            {
                accounts.Add(accountId, account);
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
                parties.Add(partyId, party);
            }
        }

        foreach (var line in lines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account))
            {
                issues.Add(Issue(
                    JournalIssueCodes.ResourceNotFound,
                    "Journal line Account was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!account.IsActive)
            {
                issues.Add(Issue(
                    JournalIssueCodes.AccountInactive,
                    "Journal line Account is inactive.",
                    line.LineNo));
            }

            if (!account.IsPostingAccount)
            {
                issues.Add(Issue(
                    JournalIssueCodes.AccountNotPosting,
                    "Journal line Account is not a posting account.",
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
                    JournalIssueCodes.AccountInvalidControlType,
                    "Journal line Account has inconsistent Party/control-account configuration.",
                    line.LineNo));
            }

            if (partyRequired && line.PartyId is null)
            {
                issues.Add(Issue(
                    JournalIssueCodes.AccountPartyRequired,
                    "Journal line Account requires a Party.",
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
                    JournalIssueCodes.ResourceNotFound,
                    "Journal line Party was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!party.IsActive)
            {
                issues.Add(Issue(
                    JournalIssueCodes.PartyInactive,
                    "Journal line Party is inactive.",
                    line.LineNo));
            }

            if (!IsPartyRoleAllowed(requiredRole, party.PartyType))
            {
                issues.Add(Issue(
                    JournalIssueCodes.PartyInvalidRole,
                    "Journal line Party role is incompatible with the Account requirement.",
                    line.LineNo));
            }
        }

        if (dimensionService is not null)
        {
            foreach (var line in lines)
            {
                var dimensionErrors = await dimensionService.ValidateAssignmentAsync(
                    companyId,
                    line.AccountId,
                    FinancialDocumentType.ManualJournal,
                    effectiveDate,
                    line.Dimensions ?? new DimensionAssignment(null, null, null, null, null),
                    cancellationToken);
                issues.AddRange(dimensionErrors.Select(error =>
                    Issue(JournalIssueCodes.DimensionInvalid, error, line.LineNo)));
            }
        }

        return issues;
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

    private static List<JournalIssue> ValidateManualDraft(
        JournalDraftDefinition definition)
    {
        var issues = JournalRules.ValidateDraft(definition)
            .Select(message => Issue(JournalIssueCodes.ValidationFailed, message))
            .ToList();

        if (definition.JournalType != JournalType.General)
        {
            issues.Add(Issue(
                JournalIssueCodes.ValidationFailed,
                "Manual Journal drafts must use JournalType General."));
        }

        return issues;
    }

    private static List<JournalIssue> ValidatePostingRules(
        JournalDraftDefinition definition)
    {
        var issues = new List<JournalIssue>();
        var draftErrors = JournalRules.ValidateDraft(definition);

        foreach (var error in draftErrors)
        {
            var code = error.Contains("exactly one positive", StringComparison.Ordinal) ||
                       error.Contains("negative debit or credit", StringComparison.Ordinal)
                ? JournalIssueCodes.JournalInvalidLineSide
                : JournalIssueCodes.ValidationFailed;
            issues.Add(Issue(code, error));
        }

        if (definition.JournalType != JournalType.General)
        {
            issues.Add(Issue(
                JournalIssueCodes.ValidationFailed,
                "Manual Journal posting requires JournalType General."));
        }

        if (definition.Lines.Count < 2)
        {
            issues.Add(Issue(
                JournalIssueCodes.JournalTooFewLines,
                "A posted Journal Entry must contain at least two lines."));
        }

        var totals = JournalRules.CalculateTotals(definition.Lines);
        if (!totals.IsBalanced)
        {
            issues.Add(Issue(
                JournalIssueCodes.JournalUnbalanced,
                "Journal Entry is unbalanced."));
        }

        return issues;
    }

    private static JournalDraftDefinition Definition(CreateJournalDraftCommand command) =>
        new(
            command.JournalType,
            command.DocumentDate,
            command.PostingDate,
            command.ReferenceNo,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static JournalDraftDefinition Definition(ReplaceJournalDraftCommand command) =>
        new(
            command.JournalType,
            command.DocumentDate,
            command.PostingDate,
            command.ReferenceNo,
            command.Description,
            command.Lines.Select(LineDefinition).ToArray());

    private static JournalDraftDefinition Definition(JournalSnapshot journal) =>
        new(
            journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.ReferenceNo,
            journal.Description,
            journal.Lines
                .Select(line => new JournalLineDefinition(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo,
                    line.Dimensions))
                .ToArray());

    private static JournalLineDefinition LineDefinition(JournalLineCommand line) =>
        new(
            line.LineNo,
            line.AccountId,
            line.PartyId,
            line.Debit,
            line.Credit,
            line.Description,
            line.ReferenceNo,
            line.Dimensions);

    private static JournalDraftMutation Mutation(
        JournalDraftDefinition definition,
        AccountingPeriodSnapshot period)
    {
        var totals = JournalRules.CalculateTotals(definition.Lines);
        return new JournalDraftMutation(
            definition.JournalType,
            definition.DocumentDate,
            definition.PostingDate,
            period.FiscalYearId,
            period.Id,
            NormalizeOptional(definition.ReferenceNo),
            definition.Description.Trim(),
            totals.Debit,
            totals.Credit,
            definition.Lines
                .OrderBy(line => line.LineNo)
                .Select(line => new JournalLineMutation(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    NormalizeOptional(line.Description),
                    NormalizeOptional(line.ReferenceNo),
                    line.Dimensions))
                .ToArray());
    }

    private static JournalResult<T>? MapPeriodFailure<T>(
        FiscalPeriodReadResult<AccountingPeriodSnapshot> period) =>
        period.Status switch
        {
            FiscalPeriodOperationStatus.Success => null,
            FiscalPeriodOperationStatus.NotFound =>
                new JournalResult<T>(
                    JournalOperationStatus.ValidationFailed,
                    default,
                    [Issue(JournalIssueCodes.PeriodNotFound, "Posting date does not belong to an accounting period.")]),
            FiscalPeriodOperationStatus.PeriodLocked =>
                new JournalResult<T>(
                    JournalOperationStatus.PeriodLocked,
                    default,
                    [Issue(JournalIssueCodes.PeriodLocked, "Posting period is locked.")]),
            FiscalPeriodOperationStatus.Conflict =>
                new JournalResult<T>(
                    JournalOperationStatus.Conflict,
                    default,
                    [Issue(JournalIssueCodes.PostingDateOutsidePeriod, "Posting date cannot resolve to one eligible fiscal period.")]),
            _ => throw new InvalidOperationException("Unknown fiscal-period resolution status.")
        };

    private static JournalResult<JournalSnapshot> MapStoreWrite(
        JournalStoreWriteResult result) =>
        result.Status switch
        {
            JournalStoreWriteStatus.Success when result.Journal is not null =>
                Success(result.Journal),
            JournalStoreWriteStatus.NotFound =>
                NotFound<JournalSnapshot>(),
            JournalStoreWriteStatus.ConcurrencyConflict =>
                ConcurrencyConflict<JournalSnapshot>(),
            JournalStoreWriteStatus.LifecycleConflict =>
                Conflict<JournalSnapshot>(
                    Issue(JournalIssueCodes.JournalAlreadyPosted, "Journal is no longer an editable Draft.")),
            _ => throw new InvalidOperationException("Unknown journal store result.")
        };

    private static JournalResult<JournalPostOutcomeSnapshot> MapPostResult(
        JournalPostStoreResult result) =>
        result.Status switch
        {
            JournalPostStoreStatus.Success when result.Outcome is not null =>
                Success(result.Outcome),
            JournalPostStoreStatus.NotFound =>
                NotFound<JournalPostOutcomeSnapshot>(),
            JournalPostStoreStatus.ConcurrencyConflict =>
                new JournalResult<JournalPostOutcomeSnapshot>(
                    JournalOperationStatus.ConcurrencyConflict,
                    null,
                    result.Issues),
            JournalPostStoreStatus.LifecycleConflict =>
                new JournalResult<JournalPostOutcomeSnapshot>(
                    JournalOperationStatus.Conflict,
                    null,
                    result.Issues),
            JournalPostStoreStatus.ValidationFailed =>
                new JournalResult<JournalPostOutcomeSnapshot>(
                    JournalOperationStatus.ValidationFailed,
                    null,
                    result.Issues),
            JournalPostStoreStatus.PeriodLocked =>
                new JournalResult<JournalPostOutcomeSnapshot>(
                    JournalOperationStatus.PeriodLocked,
                    null,
                    result.Issues),
            JournalPostStoreStatus.CommandConflict =>
                new JournalResult<JournalPostOutcomeSnapshot>(
                    JournalOperationStatus.Conflict,
                    null,
                    result.Issues),
            _ => throw new InvalidOperationException("Unknown journal posting store result.")
        };

    private static JournalResult<JournalReversalOutcomeSnapshot> MapReverseResult(
        JournalReverseStoreResult result) =>
        result.Status switch
        {
            JournalReverseStoreStatus.Success when result.Outcome is not null =>
                Success(result.Outcome),
            JournalReverseStoreStatus.NotFound =>
                NotFound<JournalReversalOutcomeSnapshot>(),
            JournalReverseStoreStatus.LifecycleConflict =>
                new JournalResult<JournalReversalOutcomeSnapshot>(
                    JournalOperationStatus.Conflict,
                    null,
                    result.Issues),
            JournalReverseStoreStatus.ValidationFailed =>
                new JournalResult<JournalReversalOutcomeSnapshot>(
                    JournalOperationStatus.ValidationFailed,
                    null,
                    result.Issues),
            JournalReverseStoreStatus.PeriodLocked =>
                new JournalResult<JournalReversalOutcomeSnapshot>(
                    JournalOperationStatus.PeriodLocked,
                    null,
                    result.Issues),
            JournalReverseStoreStatus.CommandConflict =>
                new JournalResult<JournalReversalOutcomeSnapshot>(
                    JournalOperationStatus.Conflict,
                    null,
                    result.Issues),
            _ => throw new InvalidOperationException("Unknown Journal reversal store result.")
        };

    private static JournalResult<JournalSnapshot>? ValidateMutableDraft(JournalSnapshot journal) =>
        journal.Status switch
        {
            JournalStatus.Draft => null,
            JournalStatus.Posted =>
                Conflict<JournalSnapshot>(
                    Issue(JournalIssueCodes.JournalAlreadyPosted, "Posted Journal payload is immutable.")),
            JournalStatus.Reversed =>
                Conflict<JournalSnapshot>(
                    Issue(JournalIssueCodes.JournalAlreadyReversed, "Reversed Journal payload is immutable.")),
            _ => throw new InvalidOperationException("Unknown Journal status.")
        };

    private static JournalResult<JournalPostingPreparation>? ValidatePostingLifecycle(JournalSnapshot journal) =>
        journal.Status switch
        {
            JournalStatus.Draft => null,
            JournalStatus.Posted =>
                Conflict<JournalPostingPreparation>(
                    Issue(JournalIssueCodes.JournalAlreadyPosted, "Journal is already Posted.")),
            JournalStatus.Reversed =>
                Conflict<JournalPostingPreparation>(
                    Issue(JournalIssueCodes.JournalAlreadyReversed, "Journal is already Reversed.")),
            _ => throw new InvalidOperationException("Unknown Journal status.")
        };

    private static WorkflowPayloadBinding ApprovalBinding(JournalSnapshot journal)
    {
        var parts = new List<string?>
        {
            journal.JournalType.ToString(),
            journal.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            journal.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            journal.ReferenceNo,
            journal.Description,
            journal.TotalDebit.ToString("0.####", CultureInfo.InvariantCulture),
            journal.TotalCredit.ToString("0.####", CultureInfo.InvariantCulture)
        };

        foreach (var line in journal.Lines.OrderBy(line => line.LineNo))
        {
            parts.Add(line.LineNo.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.AccountId.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.PartyId?.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.Debit.ToString("0.####", CultureInfo.InvariantCulture));
            parts.Add(line.Credit.ToString("0.####", CultureInfo.InvariantCulture));
            parts.Add(line.Description);
            parts.Add(line.ReferenceNo);
            parts.Add(line.Dimensions?.CostCenterId?.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.Dimensions?.DepartmentId?.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.Dimensions?.BranchId?.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.Dimensions?.ProjectId?.ToString(CultureInfo.InvariantCulture));
            parts.Add(line.Dimensions?.ProfitCenterId?.ToString(CultureInfo.InvariantCulture));
        }

        return WorkflowPayloadBindingFactory.Create(journal.RowVersion, parts);
    }

    private static JournalIssue ApprovalIssue(WorkflowApprovalGateResult gate) =>
        gate.Status switch
        {
            WorkflowApprovalGateStatus.Missing =>
                Issue(
                    JournalIssueCodes.WorkflowApprovalRequired,
                    gate.Message ?? "Workflow approval is required before posting."),
            WorkflowApprovalGateStatus.Pending =>
                Issue(
                    JournalIssueCodes.WorkflowApprovalPending,
                    gate.Message ?? "Workflow approval is pending."),
            WorkflowApprovalGateStatus.Stale =>
                Issue(
                    JournalIssueCodes.WorkflowApprovalStale,
                    gate.Message ?? "Workflow approval is stale."),
            WorkflowApprovalGateStatus.Rejected or
            WorkflowApprovalGateStatus.Returned =>
                Issue(
                    JournalIssueCodes.WorkflowApprovalRejected,
                    gate.Message ?? "Workflow approval did not authorize posting."),
            _ => Issue(
                JournalIssueCodes.WorkflowApprovalRequired,
                gate.Message ?? "Workflow approval is required before posting.")
        };

    private static WorkflowActor ToWorkflowActor(JournalActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static bool HasPermission(JournalActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static JournalIssue Issue(
        string code,
        string message,
        int? lineNo = null) =>
        new(code, message, lineNo);

    private static JournalResult<T> Success<T>(T value) =>
        new(JournalOperationStatus.Success, value, []);

    private static JournalResult<T> Forbidden<T>() =>
        new(JournalOperationStatus.Forbidden, default, []);

    private static JournalResult<T> NotFound<T>() =>
        new(JournalOperationStatus.NotFound, default, []);

    private static JournalResult<T> Invalid<T>(IReadOnlyList<JournalIssue> issues) =>
        new(JournalOperationStatus.ValidationFailed, default, issues);

    private static JournalResult<T> ConcurrencyConflict<T>() =>
        new(
            JournalOperationStatus.ConcurrencyConflict,
            default,
            [Issue(JournalIssueCodes.ConcurrencyConflict, "Journal rowversion is stale.")]);

    private static JournalResult<T> Conflict<T>(JournalIssue issue) =>
        new(JournalOperationStatus.Conflict, default, [issue]);
}
