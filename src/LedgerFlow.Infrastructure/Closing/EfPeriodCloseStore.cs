using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Taxes;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Closing;

public sealed partial class EfPeriodCloseStore : IPeriodCloseStore
{
    public const string ResourceNotFoundErrorCode = "CLOSE_RESOURCE_NOT_FOUND";
    public const string CommandIdReuseMismatchErrorCode = "CLOSE_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "CLOSE_COMMAND_IN_PROGRESS";
    public const string ConcurrencyConflictErrorCode = "CLOSE_CONCURRENCY_CONFLICT";
    public const string YearEndReversalFailedErrorCode = "CLOSE_YEAR_END_REVERSAL_FAILED";

    private const string CommandTypeSoftClose = "SoftClosePeriod";
    private const string CommandTypeHardClose = "HardClosePeriod";
    private const string CommandTypeReopenPeriod = "ReopenPeriod";
    private const string CommandTypeExecuteYearEndClose = "ExecuteYearEndClose";
    private const string CommandTypeReverseYearEndClose = "ReverseYearEndClose";

    private const string TargetTypePeriodCloseRun = "PeriodCloseRun";
    private const string TargetTypeYearEndCloseRun = "YearEndCloseRun";

    private const string ReceiptVoucherTypeCode = "R";
    private const string PaymentVoucherTypeCode = "P";

    private static readonly JsonSerializerOptions EvidenceJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfPeriodCloseStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfPeriodCloseStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    private EfPeriodCloseStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    public async Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
        long companyId,
        EvaluatePeriodCloseChecklistQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Company {companyId} was not found.");

        var period = await context.AccountingPeriods
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == query.AccountingPeriodId,
                cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting period {query.AccountingPeriodId} was not found.");

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == period.FiscalYearId,
                cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {period.FiscalYearId} was not found.");

        var allowSoftClose = await context.CompanySettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => (bool?)s.AllowSoftClose)
            .SingleOrDefaultAsync(cancellationToken) ?? false;

        var checks = await CollectReconciliationChecksAsync(
            context,
            companyId,
            period,
            company.CurrencyScale,
            query.ManualChecklistItems,
            cancellationToken);

        var evaluation = PeriodCloseRules.EvaluateChecklist(checks, company.CurrencyScale);

        return new PeriodCloseChecklistResult(
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            FiscalYearStatus: (FiscalYearStatus)fiscalYear.Status,
            IsFiscalYearClosed: fiscalYear.ClosedAtUtc.HasValue || fiscalYear.Status != (byte)FiscalYearStatus.Open,
            AccountingPeriodId: period.Id,
            PeriodNumber: period.PeriodNo,
            PeriodName: period.Name,
            PeriodStartDate: period.StartDate,
            PeriodEndDate: period.EndDate,
            PeriodStatus: (AccountingPeriodStatus)period.Status,
            AllowSoftClose: allowSoftClose,
            CanSoftClose: evaluation.CanSoftClose,
            CanHardClose: evaluation.CanHardClose,
            BlockingCount: evaluation.BlockingCount,
            WarningCount: evaluation.WarningCount,
            Items: evaluation.Items.Select(MapChecklistItemView).ToArray());
    }

    public async Task<ClosingWorkspaceSummary?> GetWorkspaceSummaryAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == fiscalYearId,
                cancellationToken);
        if (fiscalYear is null)
        {
            return null;
        }

        var allowSoftClose = await context.CompanySettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => (bool?)s.AllowSoftClose)
            .SingleOrDefaultAsync(cancellationToken) ?? false;

        var periods = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYearId)
            .OrderBy(p => p.PeriodNo)
            .ToArrayAsync(cancellationToken);

        var closeRunRecords = await context.PeriodCloseRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.FiscalYearId == fiscalYearId)
            .OrderByDescending(r => r.InitiatedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        var closeRuns = await MapPeriodCloseRunSummariesAsync(context, companyId, closeRunRecords, cancellationToken);
        var latestByPeriod = closeRuns
            .GroupBy(r => r.AccountingPeriodId)
            .ToDictionary(g => g.Key, g => g.First());

        var yearEndRuns = await LoadYearEndCloseRunSummariesAsync(
            context,
            companyId,
            fiscalYearId,
            cancellationToken);
        var activeYearEnd = yearEndRuns.FirstOrDefault(r => r.Status == YearEndCloseStatus.Completed);

        var periodItems = periods.Select(p =>
        {
            latestByPeriod.TryGetValue(p.Id, out var latest);
            return new ClosingPeriodOverviewItem(
                PeriodId: p.Id,
                PeriodNumber: p.PeriodNo,
                PeriodName: p.Name,
                StartDate: p.StartDate,
                EndDate: p.EndDate,
                Status: (AccountingPeriodStatus)p.Status,
                LockedAtUtc: p.LockedAtUtc,
                LockedByUserId: p.LockedByUserId,
                LockReason: p.LockReason,
                LatestCloseRunId: latest?.Id,
                LatestCloseMode: latest?.Mode,
                LatestCloseStatus: latest?.Status,
                RowVersion: EncodeRowVersion(p.RowVersion));
        }).ToArray();

        return new ClosingWorkspaceSummary(
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            StartDate: fiscalYear.StartDate,
            EndDate: fiscalYear.EndDate,
            FiscalYearStatus: (FiscalYearStatus)fiscalYear.Status,
            ClosedAtUtc: fiscalYear.ClosedAtUtc,
            ClosedByUserId: fiscalYear.ClosedByUserId,
            AllowSoftClose: allowSoftClose,
            HasActiveYearEndClose: activeYearEnd is not null,
            ActiveYearEndClose: activeYearEnd,
            Periods: periodItems,
            RecentCloseRuns: closeRuns.Take(25).ToArray(),
            YearEndCloseRuns: yearEndRuns);
    }

    public async Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
        long companyId,
        long? fiscalYearId,
        long? accountingPeriodId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.PeriodCloseRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(r => r.FiscalYearId == fiscalYearId.Value);
        }

        if (accountingPeriodId.HasValue)
        {
            query = query.Where(r => r.AccountingPeriodId == accountingPeriodId.Value);
        }

        var records = await query
            .OrderByDescending(r => r.InitiatedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return await MapPeriodCloseRunSummariesAsync(context, companyId, records, cancellationToken);
    }

    public async Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
        long companyId,
        long periodCloseRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.PeriodCloseRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == periodCloseRunId,
                cancellationToken);
        if (record is null)
        {
            return null;
        }

        var mapped = await MapPeriodCloseRunSummariesAsync(context, companyId, [record], cancellationToken);
        return mapped[0];
    }

    public async Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
        long companyId,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await LoadYearEndCloseRunSummariesAsync(context, companyId, fiscalYearId, cancellationToken);
    }

    public async Task<OpeningBalanceSnapshotView?> GetOpeningBalanceSnapshotAsync(
        long companyId,
        long yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var run = await context.YearEndCloseRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == yearEndCloseRunId,
                cancellationToken);
        if (run is null)
        {
            return null;
        }

        var rows = await context.FiscalYearOpeningBalanceSnapshots
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.YearEndCloseRunId == yearEndCloseRunId)
            .OrderBy(s => s.AccountCode)
            .ThenBy(s => s.AccountId)
            .ToArrayAsync(cancellationToken);

        var lines = rows.Select(s => new OpeningBalanceSnapshotLineView(
            s.Id,
            s.AccountId,
            s.AccountCode,
            s.AccountName,
            (AccountClass)s.AccountClass,
            s.OpeningDebit,
            s.OpeningCredit)).ToArray();

        return new OpeningBalanceSnapshotView(
            YearEndCloseRunId: run.Id,
            FiscalYearId: run.FiscalYearId,
            SnapshotSha256: run.SnapshotSha256,
            TotalOpeningDebit: lines.Sum(l => l.OpeningDebit),
            TotalOpeningCredit: lines.Sum(l => l.OpeningCredit),
            AccountCount: lines.Length,
            Lines: lines);
    }

    public async Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
        long companyId,
        long? periodCloseRunId,
        long? yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.PeriodCloseAuditEvidences
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId);

        if (periodCloseRunId.HasValue)
        {
            query = query.Where(e => e.PeriodCloseRunId == periodCloseRunId.Value);
        }

        if (yearEndCloseRunId.HasValue)
        {
            query = query.Where(e => e.YearEndCloseRunId == yearEndCloseRunId.Value);
        }

        var rows = await query
            .OrderByDescending(e => e.CapturedAtUtc)
            .ThenByDescending(e => e.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(e => new PeriodCloseEvidenceView(
            e.Id,
            e.PeriodCloseRunId,
            e.YearEndCloseRunId,
            (CloseEvidenceType)e.EvidenceType,
            e.Summary,
            e.ContentSha256,
            e.PayloadJson,
            e.CapturedByUserId,
            e.CapturedAtUtc)).ToArray();
    }

    public async Task<PeriodReopenContext?> GetPeriodReopenContextAsync(
        long companyId,
        long accountingPeriodId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var period = await context.AccountingPeriods
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == accountingPeriodId,
                cancellationToken);

        return period is null
            ? null
            : new PeriodReopenContext(
                period.FiscalYearId,
                period.Id,
                period.PeriodNo,
                (AccountingPeriodStatus)period.Status,
                period.RowVersion.ToArray());
    }

    public Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
        long companyId,
        SoftClosePeriodCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return ExecutePeriodCloseAsync(
            companyId,
            command.AccountingPeriodId,
            command.CommandId,
            PeriodCloseMode.SoftClose,
            CommandTypeSoftClose,
            command.Notes,
            command.ManualChecklistItems,
            userId,
            occurredAtUtc,
            clientMachine,
            cancellationToken);
    }

    public Task<PeriodCloseRunSummary> HardClosePeriodAsync(
        long companyId,
        HardClosePeriodCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return ExecutePeriodCloseAsync(
            companyId,
            command.AccountingPeriodId,
            command.CommandId,
            PeriodCloseMode.HardClose,
            CommandTypeHardClose,
            command.Notes,
            command.ManualChecklistItems,
            userId,
            occurredAtUtc,
            clientMachine,
            cancellationToken);
    }

    public async Task<PeriodCloseRunSummary> ReopenPeriodAsync(
        long companyId,
        ReopenPeriodCommand command,
        bool hasApprovedReopenWorkflow,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        byte[]? expectedRowVersion = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = command.Reason?.Trim() ?? string.Empty;
        var requestHash = ComputeRequestHash(
            $"{CommandTypeReopenPeriod}|{companyId}|{command.AccountingPeriodId}|{normalizedReason}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeReopenPeriod, requestHash);
            return await LoadPeriodCloseRunOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var period = await LockAccountingPeriodAsync(context, companyId, command.AccountingPeriodId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting period {command.AccountingPeriodId} was not found.");

        if (expectedRowVersion is { Length: > 0 } && !period.RowVersion.SequenceEqual(expectedRowVersion))
        {
            throw new PeriodCloseDomainException(
                ConcurrencyConflictErrorCode,
                $"Accounting period {period.Id} was modified after reopen workflow verification; re-verify or re-approve the reopen workflow.");
        }

        var fiscalYear = await LockFiscalYearAsync(context, companyId, period.FiscalYearId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {period.FiscalYearId} was not found.");

        var allPeriods = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYear.Id)
            .OrderBy(p => p.PeriodNo)
            .ToArrayAsync(cancellationToken);

        var hasActiveYearEndClose = await context.YearEndCloseRuns
            .AsNoTracking()
            .AnyAsync(
                r => r.CompanyId == companyId &&
                     r.FiscalYearId == fiscalYear.Id &&
                     r.Status == (byte)YearEndCloseStatus.Completed,
                cancellationToken);

        var workflowApproved = hasApprovedReopenWorkflow;
        var effectiveWorkflowId = resolvedWorkflowRequestId;

        var isYearClosed = fiscalYear.ClosedAtUtc.HasValue || fiscalYear.Status != (byte)FiscalYearStatus.Open;
        var sequenceSnapshots = allPeriods
            .Select(p => new PeriodSequenceSnapshot(
                p.Id,
                p.PeriodNo,
                (AccountingPeriodStatus)p.Status,
                isYearClosed,
                hasActiveYearEndClose))
            .ToArray();

        PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
            TargetPeriodId: period.Id,
            ReopenReason: normalizedReason,
            HasApprovedReopenWorkflow: workflowApproved,
            FiscalYearPeriods: sequenceSnapshots));

        var priorStatus = (AccountingPeriodStatus)period.Status;
        period.Status = (byte)AccountingPeriodStatus.Open;
        period.LockedAtUtc = null;
        period.LockedByUserId = null;
        period.LockReason = null;

        var run = await context.PeriodCloseRuns
            .Where(r =>
                r.CompanyId == companyId &&
                r.AccountingPeriodId == period.Id &&
                r.Status == (byte)PeriodCloseRunStatus.Completed)
            .OrderByDescending(r => r.InitiatedAtUtc)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (run is not null)
        {
            run.Status = (byte)PeriodCloseRunStatus.Reopened;
            run.ReopenedByUserId = userId;
            run.ReopenedAtUtc = occurredAtUtc;
            run.ReopenReason = normalizedReason;
            run.ReopenWorkflowRequestId = effectiveWorkflowId;
        }
        else
        {
            run = new PeriodCloseRunRecord
            {
                CompanyId = companyId,
                FiscalYearId = fiscalYear.Id,
                AccountingPeriodId = period.Id,
                Mode = priorStatus == AccountingPeriodStatus.SoftClosed
                    ? (byte)PeriodCloseMode.SoftClose
                    : (byte)PeriodCloseMode.HardClose,
                Status = (byte)PeriodCloseRunStatus.Reopened,
                CommandId = command.CommandId,
                BlockingCount = 0,
                WarningCount = 0,
                InitiatedByUserId = userId,
                InitiatedAtUtc = occurredAtUtc,
                ReopenedByUserId = userId,
                ReopenedAtUtc = occurredAtUtc,
                ReopenReason = normalizedReason,
                ReopenWorkflowRequestId = effectiveWorkflowId,
                Notes = "Reopened period without prior close run record."
            };
            context.PeriodCloseRuns.Add(run);
        }

        await SaveWithConcurrencyGuardAsync(context, "AccountingPeriod", cancellationToken);

        var evidencePayload = JsonSerializer.Serialize(new
        {
            periodId = period.Id,
            periodNumber = period.PeriodNo,
            priorStatus = priorStatus.ToString(),
            newStatus = AccountingPeriodStatus.Open.ToString(),
            reason = normalizedReason,
            workflowRequestId = effectiveWorkflowId,
            reopenedByUserId = userId,
            reopenedAtUtc = occurredAtUtc
        }, EvidenceJsonOptions);

        context.PeriodCloseAuditEvidences.Add(new PeriodCloseAuditEvidenceRecord
        {
            CompanyId = companyId,
            PeriodCloseRunId = run.Id,
            YearEndCloseRunId = null,
            EvidenceType = (byte)CloseEvidenceType.ReopenAuthorization,
            Summary = $"Period {period.PeriodNo} reopened from {priorStatus} to Open.",
            ContentSha256 = ComputeSha256Hex(evidencePayload),
            PayloadJson = evidencePayload,
            CapturedByUserId = userId,
            CapturedAtUtc = occurredAtUtc
        });

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = command.CommandId,
            CommandType = CommandTypeReopenPeriod,
            TargetEntityType = TargetTypePeriodCloseRun,
            TargetEntityId = run.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "PERIOD_REOPENED",
            EntityType = "AccountingPeriod",
            EntityId = period.Id,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = command.CommandId,
            Reason = normalizedReason,
            BeforeJson = JsonSerializer.Serialize(new { status = priorStatus.ToString() }, EvidenceJsonOptions),
            AfterJson = evidencePayload,
            PayloadHash = requestHash
        });

        await SaveWithConcurrencyGuardAsync(context, "PeriodCloseRun", cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPeriodCloseRunOrThrowAsync(context, companyId, run.Id, cancellationToken);
    }

    private async Task<PeriodCloseRunSummary> ExecutePeriodCloseAsync(
        long companyId,
        long accountingPeriodId,
        Guid commandId,
        PeriodCloseMode mode,
        string commandType,
        string? notes,
        IReadOnlyList<ManualChecklistItemInput>? manualChecklistItems,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        var normalizedNotes = NormalizeOptional(notes);
        var manualCanonical = SerializeManualChecklistCanonical(manualChecklistItems);
        var requestHash = ComputeRequestHash(
            $"{commandType}|{companyId}|{accountingPeriodId}|{(byte)mode}|{normalizedNotes ?? string.Empty}|{manualCanonical}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, commandType, requestHash);
            return await LoadPeriodCloseRunOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Company {companyId} was not found.");

        var period = await LockAccountingPeriodAsync(context, companyId, accountingPeriodId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting period {accountingPeriodId} was not found.");

        var fiscalYear = await LockFiscalYearAsync(context, companyId, period.FiscalYearId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {period.FiscalYearId} was not found.");

        var allowSoftClose = await context.CompanySettings
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .Select(s => (bool?)s.AllowSoftClose)
            .SingleOrDefaultAsync(cancellationToken) ?? false;

        var allPeriods = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYear.Id)
            .OrderBy(p => p.PeriodNo)
            .ToArrayAsync(cancellationToken);

        var hasActiveYearEndClose = await context.YearEndCloseRuns
            .AsNoTracking()
            .AnyAsync(
                r => r.CompanyId == companyId &&
                     r.FiscalYearId == fiscalYear.Id &&
                     r.Status == (byte)YearEndCloseStatus.Completed,
                cancellationToken);

        var checks = await CollectReconciliationChecksAsync(
            context,
            companyId,
            period,
            company.CurrencyScale,
            manualChecklistItems,
            cancellationToken);

        var evaluation = PeriodCloseRules.EvaluateChecklist(checks, company.CurrencyScale);

        var isYearClosed = fiscalYear.ClosedAtUtc.HasValue || fiscalYear.Status != (byte)FiscalYearStatus.Open;
        var sequenceSnapshots = allPeriods
            .Select(p => new PeriodSequenceSnapshot(
                p.Id,
                p.PeriodNo,
                (AccountingPeriodStatus)p.Status,
                isYearClosed,
                hasActiveYearEndClose))
            .ToArray();

        PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
            TargetPeriodId: period.Id,
            TargetMode: mode,
            AllowSoftClose: allowSoftClose,
            ChecklistEvaluation: evaluation,
            FiscalYearPeriods: sequenceSnapshots));

        var priorStatus = (AccountingPeriodStatus)period.Status;
        if (mode == PeriodCloseMode.SoftClose)
        {
            period.Status = (byte)AccountingPeriodStatus.SoftClosed;
        }
        else
        {
            period.Status = (byte)AccountingPeriodStatus.Locked;
            period.LockedAtUtc = occurredAtUtc.UtcDateTime;
            period.LockedByUserId = userId;
            period.LockReason = normalizedNotes ?? $"Period {period.PeriodNo} hard-closed";
        }

        var run = new PeriodCloseRunRecord
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYear.Id,
            AccountingPeriodId = period.Id,
            Mode = (byte)mode,
            Status = (byte)PeriodCloseRunStatus.Completed,
            CommandId = commandId,
            BlockingCount = evaluation.BlockingCount,
            WarningCount = evaluation.WarningCount,
            InitiatedByUserId = userId,
            InitiatedAtUtc = occurredAtUtc,
            CompletedByUserId = userId,
            CompletedAtUtc = occurredAtUtc,
            Notes = normalizedNotes
        };
        context.PeriodCloseRuns.Add(run);
        await SaveWithConcurrencyGuardAsync(context, "AccountingPeriod", cancellationToken);

        var itemRecords = evaluation.Items
            .Select(item => new PeriodCloseChecklistItemRecord
            {
                CompanyId = companyId,
                PeriodCloseRunId = run.Id,
                Category = (byte)item.Category,
                Code = item.Code,
                Name = item.Name,
                IsMandatoryBlocker = item.IsMandatoryBlocker,
                Status = (byte)item.Status,
                VarianceAmount = item.VarianceAmount,
                OpenExceptionCount = item.OpenExceptionCount,
                IsCompleted = item.IsCompleted,
                Summary = item.Summary,
                EvaluatedAtUtc = occurredAtUtc
            })
            .ToArray();
        context.PeriodCloseChecklistItems.AddRange(itemRecords);

        var checklistPayload = JsonSerializer.Serialize(new
        {
            periodId = period.Id,
            periodNumber = period.PeriodNo,
            mode = mode.ToString(),
            canSoftClose = evaluation.CanSoftClose,
            canHardClose = evaluation.CanHardClose,
            blockingCount = evaluation.BlockingCount,
            warningCount = evaluation.WarningCount,
            itemCount = evaluation.Items.Count
        }, EvidenceJsonOptions);

        var reconciliationPayload = JsonSerializer.Serialize(
            evaluation.Items.Select(item => new
            {
                category = item.Category.ToString(),
                code = item.Code,
                status = item.Status.ToString(),
                varianceAmount = item.VarianceAmount,
                openExceptionCount = item.OpenExceptionCount,
                isCompleted = item.IsCompleted,
                summary = item.Summary
            }).ToArray(),
            EvidenceJsonOptions);

        context.PeriodCloseAuditEvidences.AddRange(
            new PeriodCloseAuditEvidenceRecord
            {
                CompanyId = companyId,
                PeriodCloseRunId = run.Id,
                YearEndCloseRunId = null,
                EvidenceType = (byte)CloseEvidenceType.ChecklistSummary,
                Summary = $"Period {period.PeriodNo} {mode} checklist summary.",
                ContentSha256 = ComputeSha256Hex(checklistPayload),
                PayloadJson = checklistPayload,
                CapturedByUserId = userId,
                CapturedAtUtc = occurredAtUtc
            },
            new PeriodCloseAuditEvidenceRecord
            {
                CompanyId = companyId,
                PeriodCloseRunId = run.Id,
                YearEndCloseRunId = null,
                EvidenceType = (byte)CloseEvidenceType.ReconciliationSnapshot,
                Summary = $"Period {period.PeriodNo} cross-module reconciliation snapshot.",
                ContentSha256 = ComputeSha256Hex(reconciliationPayload),
                PayloadJson = reconciliationPayload,
                CapturedByUserId = userId,
                CapturedAtUtc = occurredAtUtc
            });

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = TargetTypePeriodCloseRun,
            TargetEntityId = run.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = mode == PeriodCloseMode.SoftClose ? "PERIOD_SOFT_CLOSED" : "PERIOD_HARD_CLOSED",
            EntityType = TargetTypePeriodCloseRun,
            EntityId = run.Id,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = commandId,
            Reason = normalizedNotes,
            BeforeJson = JsonSerializer.Serialize(new { status = priorStatus.ToString() }, EvidenceJsonOptions),
            AfterJson = checklistPayload,
            PayloadHash = requestHash
        });

        await SaveWithConcurrencyGuardAsync(context, "PeriodCloseRun", cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPeriodCloseRunOrThrowAsync(context, companyId, run.Id, cancellationToken);
    }
}
