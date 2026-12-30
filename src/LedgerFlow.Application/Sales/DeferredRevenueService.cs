using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Application.Sales;

public static class DeferredRevenueIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string CustomerInvalid = "SALES_CUSTOMER_INVALID";
    public const string AccountInvalid = "DEFERRED_REVENUE_ACCOUNT_INVALID";
    public const string DuplicateContractNo = "DEFERRED_REVENUE_DUPLICATE_CONTRACT_NO";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string PeriodLocked = "ACCOUNTING_PERIOD_LOCKED";
    public const string CommandConflict = "COMMAND_ID_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
}

public enum DeferredRevenueOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    Duplicate = 3,
    LifecycleConflict = 4,
    PeriodLocked = 5,
    CommandConflict = 6,
    ConcurrencyConflict = 7
}

public sealed record DeferredRevenueIssue(string Code, string Message);

public sealed record DeferredRevenueResult<T>(
    DeferredRevenueOperationStatus Status,
    T? Value,
    IReadOnlyList<DeferredRevenueIssue> Issues);

public sealed record DeferredRevenueMilestoneCommand(
    DateOnly RecognitionDate,
    decimal Amount);

public sealed record CreateDeferredRevenueContractCommand(
    Guid CommandId,
    string ContractNo,
    long CustomerPartyId,
    long? CustomerDocumentId,
    long DeferredRevenueAccountId,
    long RevenueAccountId,
    DeferredRevenueRecognitionMethod RecognitionMethod,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalAmount,
    IReadOnlyList<DeferredRevenueMilestoneCommand>? Milestones = null,
    string? Notes = null,
    byte CurrencyScale = JournalRules.CurrencyScale);

public sealed record RecognizeDeferredRevenueLineCommand(
    Guid CommandId,
    long ContractId,
    long LineId,
    DateOnly? PostingDate = null,
    byte[]? ExpectedRowVersion = null);

public sealed record CancelDeferredRevenueContractCommand(
    long ContractId,
    string? Reason = null,
    byte[]? ExpectedRowVersion = null);

public sealed record DeferredRevenueScheduleLineDetail(
    long Id,
    long DeferredRevenueContractId,
    int SequenceNo,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    DateOnly RecognitionDate,
    decimal Amount,
    DeferredRevenueScheduleLineStatus Status,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    long? RecognizedByUserId,
    DateTimeOffset? RecognizedAtUtc,
    byte[] RowVersion);

public sealed record DeferredRevenueContractDetail(
    long Id,
    string ContractNo,
    long CustomerPartyId,
    long? CustomerDocumentId,
    long DeferredRevenueAccountId,
    long RevenueAccountId,
    DeferredRevenueRecognitionMethod RecognitionMethod,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalAmount,
    decimal RecognizedAmount,
    DeferredRevenueContractStatus Status,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? CancelledByUserId,
    DateTimeOffset? CancelledAtUtc,
    IReadOnlyList<DeferredRevenueScheduleLineDetail> Lines,
    byte[] RowVersion)
{
    public decimal UnrecognizedAmount => TotalAmount - RecognizedAmount;
}

public interface IDeferredRevenueStore
{
    Task<IReadOnlyList<DeferredRevenueContractDetail>> ListContractsAsync(
        long companyId,
        long? customerPartyId,
        DeferredRevenueContractStatus? status,
        CancellationToken cancellationToken);

    Task<DeferredRevenueContractDetail?> GetContractAsync(
        long companyId,
        long contractId,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CreateContractAsync(
        SalesActor actor,
        CreateDeferredRevenueContractCommand command,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> RecognizeLineAsync(
        SalesActor actor,
        RecognizeDeferredRevenueLineCommand command,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CancelContractAsync(
        SalesActor actor,
        CancelDeferredRevenueContractCommand command,
        CancellationToken cancellationToken);
}

public interface IDeferredRevenueService
{
    Task<IReadOnlyList<DeferredRevenueContractDetail>> ListContractsAsync(
        long companyId,
        long? customerPartyId,
        DeferredRevenueContractStatus? status,
        CancellationToken cancellationToken);

    Task<DeferredRevenueContractDetail?> GetContractAsync(
        long companyId,
        long contractId,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CreateContractAsync(
        SalesActor actor,
        CreateDeferredRevenueContractCommand command,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> RecognizeLineAsync(
        SalesActor actor,
        RecognizeDeferredRevenueLineCommand command,
        CancellationToken cancellationToken);

    Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CancelContractAsync(
        SalesActor actor,
        CancelDeferredRevenueContractCommand command,
        CancellationToken cancellationToken);
}

public sealed class DeferredRevenueService(IDeferredRevenueStore store) : IDeferredRevenueService
{
    public const int MaximumContractNoLength = 64;
    public const int MaximumNotesLength = 1000;

    private readonly IDeferredRevenueStore _store = store ?? throw new ArgumentNullException(nameof(store));

    public Task<IReadOnlyList<DeferredRevenueContractDetail>> ListContractsAsync(
        long companyId,
        long? customerPartyId,
        DeferredRevenueContractStatus? status,
        CancellationToken cancellationToken) =>
        _store.ListContractsAsync(companyId, customerPartyId, status, cancellationToken);

    public Task<DeferredRevenueContractDetail?> GetContractAsync(
        long companyId,
        long contractId,
        CancellationToken cancellationToken) =>
        _store.GetContractAsync(companyId, contractId, cancellationToken);

    public Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CreateContractAsync(
        SalesActor actor,
        CreateDeferredRevenueContractCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<DeferredRevenueIssue>();

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Validation("CommandId is required."));
        }

        var contractNo = command.ContractNo?.Trim();
        if (string.IsNullOrEmpty(contractNo) || contractNo.Length > MaximumContractNoLength)
        {
            issues.Add(Validation($"Contract number is required and must not exceed {MaximumContractNoLength} characters."));
        }

        if (command.CustomerPartyId <= 0)
        {
            issues.Add(Validation("A customer Party is required."));
        }

        if (command.CustomerDocumentId is <= 0)
        {
            issues.Add(Validation("CustomerDocumentId must be positive when supplied."));
        }

        if (command.DeferredRevenueAccountId <= 0)
        {
            issues.Add(Validation("A deferred revenue liability account is required."));
        }

        if (command.RevenueAccountId <= 0)
        {
            issues.Add(Validation("A revenue account is required."));
        }

        if (command.DeferredRevenueAccountId > 0 &&
            command.DeferredRevenueAccountId == command.RevenueAccountId)
        {
            issues.Add(Validation("Deferred revenue account and revenue account must be distinct."));
        }

        if (command.Notes is not null && command.Notes.Trim().Length > MaximumNotesLength)
        {
            issues.Add(Validation($"Notes must not exceed {MaximumNotesLength} characters."));
        }

        try
        {
            var milestones = command.Milestones?
                .Select(static item => (item.RecognitionDate, item.Amount))
                .ToArray();

            _ = DeferredRevenueScheduleEngine.BuildSchedule(
                new DeferredRevenueScheduleRequest(
                    command.TotalAmount,
                    command.StartDate,
                    command.EndDate,
                    command.RecognitionMethod,
                    command.CurrencyScale,
                    milestones));
        }
        catch (ArgumentException exception)
        {
            issues.Add(Validation(exception.Message));
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<DeferredRevenueContractDetail>(issues))
            : _store.CreateContractAsync(actor, command, cancellationToken);
    }

    public Task<DeferredRevenueResult<DeferredRevenueContractDetail>> RecognizeLineAsync(
        SalesActor actor,
        RecognizeDeferredRevenueLineCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<DeferredRevenueIssue>();

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Validation("CommandId is required."));
        }

        if (command.ContractId <= 0)
        {
            issues.Add(Validation("A valid deferred revenue contract identifier is required."));
        }

        if (command.LineId <= 0)
        {
            issues.Add(Validation("A valid deferred revenue schedule line identifier is required."));
        }

        if (command.ExpectedRowVersion is { Length: not 8 })
        {
            issues.Add(new DeferredRevenueIssue(
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "The expected rowversion must be 8 bytes."));
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<DeferredRevenueContractDetail>(issues))
            : _store.RecognizeLineAsync(actor, command, cancellationToken);
    }

    public async Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CancelContractAsync(
        SalesActor actor,
        CancelDeferredRevenueContractCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<DeferredRevenueIssue>();

        if (command.ContractId <= 0)
        {
            issues.Add(Validation("A valid deferred revenue contract identifier is required."));
        }

        if (command.Reason is not null && command.Reason.Trim().Length > MaximumNotesLength)
        {
            issues.Add(Validation($"Cancellation reason must not exceed {MaximumNotesLength} characters."));
        }

        if (command.ExpectedRowVersion is { Length: not 8 })
        {
            issues.Add(new DeferredRevenueIssue(
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "The expected rowversion must be 8 bytes."));
        }

        if (issues.Count > 0)
        {
            return Invalid<DeferredRevenueContractDetail>(issues);
        }

        var contract = await _store.GetContractAsync(actor.CompanyId, command.ContractId, cancellationToken);
        if (contract is null)
        {
            return new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.NotFound,
                null,
                [new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.ResourceNotFound,
                    "The deferred revenue contract was not found.")]);
        }

        if (contract.Status != DeferredRevenueContractStatus.Active)
        {
            return new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                null,
                [new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.LifecycleConflict,
                    $"Deferred revenue contract cannot be cancelled from status {contract.Status}.")]);
        }

        try
        {
            _ = DeferredRevenueScheduleEngine.ValidateCancellation(
                contract.TotalAmount,
                contract.RecognizedAmount);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentOutOfRangeException)
        {
            return new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                null,
                [new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.LifecycleConflict,
                    exception.Message)]);
        }

        return await _store.CancelContractAsync(actor, command, cancellationToken);
    }

    private static DeferredRevenueIssue Validation(string message) =>
        new(DeferredRevenueIssueCodes.ValidationFailed, message);

    private static DeferredRevenueResult<T> Invalid<T>(IReadOnlyList<DeferredRevenueIssue> issues) =>
        new(DeferredRevenueOperationStatus.ValidationFailed, default, issues);
}
