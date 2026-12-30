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

public sealed class EfPeriodCloseStore : IPeriodCloseStore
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

    public async Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
        long companyId,
        ExecuteYearEndCloseCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHash = ComputeRequestHash(
            $"{CommandTypeExecuteYearEndClose}|{companyId}|{command.FiscalYearId}|{command.RetainedEarningsAccountId}|{normalizedNotes ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeExecuteYearEndClose, requestHash);
            return await LoadYearEndCloseRunOrThrowAsync(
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

        var fiscalYear = await LockFiscalYearAsync(context, companyId, command.FiscalYearId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {command.FiscalYearId} was not found.");

        var periods = await context.AccountingPeriods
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

        var isYearClosed = fiscalYear.ClosedAtUtc.HasValue || fiscalYear.Status != (byte)FiscalYearStatus.Open;
        var periodSnapshots = periods
            .Select(p => new PeriodSequenceSnapshot(
                p.Id,
                p.PeriodNo,
                (AccountingPeriodStatus)p.Status,
                isYearClosed,
                hasActiveYearEndClose))
            .ToArray();

        PeriodCloseRules.ValidateYearEndCloseEligibility(periodSnapshots);

        var retainedEarningsAccount = await context.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == command.RetainedEarningsAccountId,
                cancellationToken)
            ?? throw new PeriodCloseDomainException(
                PeriodCloseRules.InvalidRetainedEarningsAccountErrorCode,
                $"Retained earnings account {command.RetainedEarningsAccountId} was not found.");

        var retainedEarningsSpec = new RetainedEarningsAccountSpec(
            retainedEarningsAccount.Id,
            retainedEarningsAccount.Code,
            retainedEarningsAccount.NameEn,
            (AccountClass)retainedEarningsAccount.AccountClass,
            retainedEarningsAccount.IsPostingAccount,
            retainedEarningsAccount.IsActive);

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var revenueClass = (byte)AccountClass.Revenue;
        var expenseClass = (byte)AccountClass.Expense;

        var pnlRows = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId }
                equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate >= fiscalYear.StartDate &&
                  entry.PostingDate <= fiscalYear.EndDate &&
                  (account.AccountClass == revenueClass || account.AccountClass == expenseClass)
            group line by new { account.Id, account.Code, account.NameEn, account.AccountClass } into g
            select new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.NameEn,
                g.Key.AccountClass,
                NetDebit = g.Sum(x => x.Debit),
                NetCredit = g.Sum(x => x.Credit)
            })
            .ToArrayAsync(cancellationToken);

        var pnlBalances = pnlRows
            .Select(r => new ProfitAndLossAccountBalance(
                r.Id,
                r.Code,
                r.NameEn,
                (AccountClass)r.AccountClass,
                r.NetDebit,
                r.NetCredit))
            .ToArray();

        var closingPlan = PeriodCloseRules.BuildYearEndClosingJournalPlan(
            pnlBalances,
            retainedEarningsSpec,
            company.CurrencyScale);

        var lastPeriod = periods[^1];
        long? closingJournalEntryId = null;
        string? closingJournalNo = null;

        if (closingPlan.HasClosingJournal)
        {
            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.BeforeSequenceAllocation,
                cancellationToken);

            closingJournalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                context,
                companyId,
                fiscalYear.Id,
                FinancialDocumentType.YearEndClose,
                PeriodCloseRules.YearEndClosingDocumentPrefix,
                cancellationToken);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
                cancellationToken);

            var closingJournal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = closingJournalNo,
                JournalType = (byte)JournalType.YearEndClose,
                DocumentDate = fiscalYear.EndDate,
                PostingDate = fiscalYear.EndDate,
                FiscalYearId = fiscalYear.Id,
                AccountingPeriodId = lastPeriod.Id,
                ReferenceNo = fiscalYear.Code,
                Description = normalizedNotes ?? $"Year-end closing journal for {fiscalYear.Code}",
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc.UtcDateTime,
                PostedByUserId = null,
                PostedAtUtc = null
            };
            context.JournalEntries.Add(closingJournal);
            await context.SaveChangesAsync(cancellationToken);

            var journalLines = closingPlan.Lines
                .Select(line => new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = closingJournal.Id,
                    LineNo = line.LineNo,
                    AccountId = line.AccountId,
                    Debit = line.Debit,
                    Credit = line.Credit,
                    Description = line.Description,
                    ReferenceNo = fiscalYear.Code,
                    CreatedAtUtc = occurredAtUtc.UtcDateTime
                })
                .ToArray();
            context.JournalEntryLines.AddRange(journalLines);
            await context.SaveChangesAsync(cancellationToken);

            closingJournal.Status = (byte)JournalStatus.Posted;
            closingJournal.TotalDebit = closingPlan.TotalDebit;
            closingJournal.TotalCredit = closingPlan.TotalCredit;
            closingJournal.PostedByUserId = userId;
            closingJournal.PostedAtUtc = occurredAtUtc.UtcDateTime;
            await context.SaveChangesAsync(cancellationToken);

            closingJournalEntryId = closingJournal.Id;
        }

        var assetClass = (byte)AccountClass.Asset;
        var liabilityClass = (byte)AccountClass.Liability;
        var equityClass = (byte)AccountClass.Equity;

        var bsRows = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId }
                equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  entry.Status == postedStatus &&
                  entry.PostingDate <= fiscalYear.EndDate &&
                  (account.AccountClass == assetClass ||
                   account.AccountClass == liabilityClass ||
                   account.AccountClass == equityClass)
            group line by new { account.Id, account.Code, account.NameEn, account.AccountClass } into g
            select new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.NameEn,
                g.Key.AccountClass,
                ClosingDebit = g.Sum(x => x.Debit),
                ClosingCredit = g.Sum(x => x.Credit)
            })
            .ToArrayAsync(cancellationToken);

        var bsBalances = bsRows
            .Select(r => new BalanceSheetAccountBalance(
                r.Id,
                r.Code,
                r.NameEn,
                (AccountClass)r.AccountClass,
                r.ClosingDebit,
                r.ClosingCredit))
            .ToArray();

        var nextFiscalYearId = await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fy.StartDate > fiscalYear.EndDate)
            .OrderBy(fy => fy.StartDate)
            .Select(fy => (long?)fy.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? (fiscalYear.Id + 1L);

        var snapshotPlan = PeriodCloseRules.BuildOpeningBalanceSnapshot(
            fiscalYear.Id,
            nextFiscalYearId,
            bsBalances,
            company.CurrencyScale);

        var run = new YearEndCloseRunRecord
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYear.Id,
            RetainedEarningsAccountId = retainedEarningsAccount.Id,
            ClosingJournalEntryId = closingJournalEntryId,
            ReversalJournalEntryId = null,
            Status = (byte)YearEndCloseStatus.Completed,
            NetIncome = closingPlan.NetIncome,
            TotalDebit = closingPlan.TotalDebit,
            TotalCredit = closingPlan.TotalCredit,
            SnapshotSha256 = snapshotPlan.ContentSha256,
            CommandId = command.CommandId,
            ClosedByUserId = userId,
            ClosedAtUtc = occurredAtUtc
        };
        context.YearEndCloseRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);

        var snapshotRecords = snapshotPlan.Lines
            .Select(line => new FiscalYearOpeningBalanceSnapshotRecord
            {
                CompanyId = companyId,
                YearEndCloseRunId = run.Id,
                FiscalYearId = fiscalYear.Id,
                AccountId = line.AccountId,
                AccountCode = line.AccountCode,
                AccountName = line.AccountName,
                AccountClass = (byte)line.AccountClass,
                OpeningDebit = line.OpeningDebit,
                OpeningCredit = line.OpeningCredit,
                CreatedAtUtc = occurredAtUtc
            })
            .ToArray();
        if (snapshotRecords.Length > 0)
        {
            context.FiscalYearOpeningBalanceSnapshots.AddRange(snapshotRecords);
        }

        var snapshotPayload = JsonSerializer.Serialize(new
        {
            fiscalYearId = fiscalYear.Id,
            fiscalYearCode = fiscalYear.Code,
            nextFiscalYearId,
            accountCount = snapshotPlan.AccountCount,
            totalOpeningDebit = snapshotPlan.TotalOpeningDebit,
            totalOpeningCredit = snapshotPlan.TotalOpeningCredit,
            contentSha256 = snapshotPlan.ContentSha256
        }, EvidenceJsonOptions);

        context.PeriodCloseAuditEvidences.Add(new PeriodCloseAuditEvidenceRecord
        {
            CompanyId = companyId,
            PeriodCloseRunId = null,
            YearEndCloseRunId = run.Id,
            EvidenceType = (byte)CloseEvidenceType.OpeningBalanceSnapshot,
            Summary = $"Opening balance snapshot captured for {fiscalYear.Code} ({snapshotPlan.AccountCount} accounts).",
            ContentSha256 = snapshotPlan.ContentSha256,
            PayloadJson = snapshotPayload,
            CapturedByUserId = userId,
            CapturedAtUtc = occurredAtUtc
        });

        if (closingPlan.HasClosingJournal)
        {
            var journalPayload = JsonSerializer.Serialize(new
            {
                fiscalYearId = fiscalYear.Id,
                closingJournalEntryId,
                closingJournalNo,
                retainedEarningsAccountId = retainedEarningsAccount.Id,
                netIncome = closingPlan.NetIncome,
                totalDebit = closingPlan.TotalDebit,
                totalCredit = closingPlan.TotalCredit,
                lineCount = closingPlan.Lines.Count
            }, EvidenceJsonOptions);

            context.PeriodCloseAuditEvidences.Add(new PeriodCloseAuditEvidenceRecord
            {
                CompanyId = companyId,
                PeriodCloseRunId = null,
                YearEndCloseRunId = run.Id,
                EvidenceType = (byte)CloseEvidenceType.YearEndClosingJournal,
                Summary = $"Year-end closing journal {closingJournalNo} posted for {fiscalYear.Code}.",
                ContentSha256 = ComputeSha256Hex(journalPayload),
                PayloadJson = journalPayload,
                CapturedByUserId = userId,
                CapturedAtUtc = occurredAtUtc
            });
        }

        fiscalYear.Status = (byte)FiscalYearStatus.Closed;
        fiscalYear.ClosedAtUtc = occurredAtUtc.UtcDateTime;
        fiscalYear.ClosedByUserId = userId;

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = command.CommandId,
            CommandType = CommandTypeExecuteYearEndClose,
            TargetEntityType = TargetTypeYearEndCloseRun,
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
            EventType = "YEAR_END_CLOSE_EXECUTED",
            EntityType = TargetTypeYearEndCloseRun,
            EntityId = run.Id,
            DocumentNo = closingJournalNo,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = command.CommandId,
            Reason = normalizedNotes,
            AfterJson = snapshotPayload,
            PayloadHash = requestHash
        });

        await SaveWithConcurrencyGuardAsync(context, "FiscalYear", cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadYearEndCloseRunOrThrowAsync(context, companyId, run.Id, cancellationToken);
    }

    public async Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
        long companyId,
        ReverseYearEndCloseCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = command.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedReason) ||
            normalizedReason.Length > PeriodCloseRules.MaximumReopenReasonLength)
        {
            throw new PeriodCloseDomainException(
                PeriodCloseRules.ReopenReasonRequiredErrorCode,
                $"Year-end close reversal reason is required and must not exceed {PeriodCloseRules.MaximumReopenReasonLength} characters.");
        }

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseYearEndClose}|{companyId}|{command.YearEndCloseRunId}|{normalizedReason}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeReverseYearEndClose, requestHash);
            return await LoadYearEndCloseRunOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var run = await context.YearEndCloseRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[YearEndCloseRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {command.YearEndCloseRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Year-end close run {command.YearEndCloseRunId} was not found.");

        if (run.Status != (byte)YearEndCloseStatus.Completed)
        {
            throw new PeriodCloseDomainException(
                PeriodCloseRules.InvalidTransitionErrorCode,
                "Only a Completed year-end close run can be reversed.");
        }

        var fiscalYear = await LockFiscalYearAsync(context, companyId, run.FiscalYearId, cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {run.FiscalYearId} was not found.");

        long? reversalJournalEntryId = null;
        string? reversalJournalNo = null;

        if (run.ClosingJournalEntryId.HasValue)
        {
            var closingJournal = await context.JournalEntries
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    j => j.CompanyId == companyId && j.Id == run.ClosingJournalEntryId.Value,
                    cancellationToken)
                ?? throw new PeriodCloseDomainException(
                    YearEndReversalFailedErrorCode,
                    $"Closing journal entry {run.ClosingJournalEntryId.Value} was not found.");

            var reversalResult = await FinancialReversalPersistence.CreateAsync(
                context: context,
                companyId: companyId,
                journalId: closingJournal.Id,
                userId: userId,
                occurredAtUtc: occurredAtUtc.UtcDateTime,
                postingDate: closingJournal.PostingDate,
                fiscalYearId: closingJournal.FiscalYearId,
                accountingPeriodId: closingJournal.AccountingPeriodId,
                reason: normalizedReason,
                faultInjector: _faultInjector,
                rejectVoucherLinkedSource: true,
                rejectFxRevaluationLinkedSource: true,
                requiredSourceType: JournalType.YearEndClose,
                requiredSourceJournalNo: closingJournal.JournalNo,
                requiredSourceAmount: null,
                rejectTreasuryLinkedSource: true,
                rejectInventoryLinkedSource: true,
                rejectFixedAssetLinkedSource: true,
                rejectYearEndCloseLinkedSource: false,
                cancellationToken: cancellationToken);

            if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
                reversalResult.Write is null)
            {
                throw new PeriodCloseDomainException(
                    YearEndReversalFailedErrorCode,
                    reversalResult.Issue?.Message ?? "Failed to reverse the year-end closing journal.");
            }

            reversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
            reversalJournalNo = reversalResult.Write.ReversalJournal.JournalNo;
        }

        run.Status = (byte)YearEndCloseStatus.Reversed;
        run.ReversalJournalEntryId = reversalJournalEntryId;
        run.ReversedByUserId = userId;
        run.ReversedAtUtc = occurredAtUtc;
        run.ReversalReason = normalizedReason;

        fiscalYear.Status = (byte)FiscalYearStatus.Open;
        fiscalYear.ClosedAtUtc = null;
        fiscalYear.ClosedByUserId = null;

        var reversalPayload = JsonSerializer.Serialize(new
        {
            yearEndCloseRunId = run.Id,
            fiscalYearId = fiscalYear.Id,
            closingJournalEntryId = run.ClosingJournalEntryId,
            reversalJournalEntryId,
            reversalJournalNo,
            reason = normalizedReason,
            reversedByUserId = userId,
            reversedAtUtc = occurredAtUtc
        }, EvidenceJsonOptions);

        context.PeriodCloseAuditEvidences.Add(new PeriodCloseAuditEvidenceRecord
        {
            CompanyId = companyId,
            PeriodCloseRunId = null,
            YearEndCloseRunId = run.Id,
            EvidenceType = (byte)CloseEvidenceType.ReopenAuthorization,
            Summary = $"Year-end close run {run.Id} for {fiscalYear.Code} reversed.",
            ContentSha256 = ComputeSha256Hex(reversalPayload),
            PayloadJson = reversalPayload,
            CapturedByUserId = userId,
            CapturedAtUtc = occurredAtUtc
        });

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = command.CommandId,
            CommandType = CommandTypeReverseYearEndClose,
            TargetEntityType = TargetTypeYearEndCloseRun,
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
            EventType = "YEAR_END_CLOSE_REVERSED",
            EntityType = TargetTypeYearEndCloseRun,
            EntityId = run.Id,
            DocumentNo = reversalJournalNo,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = command.CommandId,
            Reason = normalizedReason,
            AfterJson = reversalPayload,
            PayloadHash = requestHash
        });

        await SaveWithConcurrencyGuardAsync(context, "YearEndCloseRun", cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadYearEndCloseRunOrThrowAsync(context, companyId, run.Id, cancellationToken);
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

    private static async Task<IReadOnlyList<CloseReconciliationCheckInput>> CollectReconciliationChecksAsync(
        LedgerFlowDbContext context,
        long companyId,
        AccountingPeriod period,
        byte currencyScale,
        IReadOnlyList<ManualChecklistItemInput>? manualChecklistItems,
        CancellationToken cancellationToken)
    {
        var checks = new List<CloseReconciliationCheckInput>(12)
        {
            await EvaluateTrialBalanceAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateAccountsReceivableAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateAccountsPayableAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateBankReconciliationAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateInventoryAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateFixedAssetsAsync(context, companyId, period.EndDate, currencyScale, cancellationToken),
            await EvaluateTaxReconciliationAsync(context, companyId, period.StartDate, period.EndDate, currencyScale, cancellationToken),
            await EvaluateEInvoicingAsync(context, companyId, period.EndDate, cancellationToken),
            await EvaluatePendingWorkflowsAsync(context, companyId, period.EndDate, cancellationToken),
            await EvaluatePayrollAsync(context, companyId, period.Id, currencyScale, cancellationToken)
        };

        if (manualChecklistItems is { Count: > 0 })
        {
            foreach (var manual in manualChecklistItems)
            {
                ArgumentNullException.ThrowIfNull(manual);
                checks.Add(new CloseReconciliationCheckInput(
                    Category: CloseChecklistCategory.ManualChecklist,
                    Code: manual.Code,
                    Name: manual.Name,
                    IsMandatoryBlocker: manual.IsMandatoryBlocker,
                    VarianceAmount: 0m,
                    OpenExceptionCount: 0,
                    IsCompleted: manual.IsCompleted,
                    Summary: string.IsNullOrWhiteSpace(manual.Summary)
                        ? (manual.IsCompleted ? "Manual checklist item completed." : "Manual checklist item pending.")
                        : manual.Summary.Trim()));
            }
        }

        return checks;
    }

    private static async Task<CloseReconciliationCheckInput> EvaluatePayrollAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountingPeriodId,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var runs = await context.PayrollRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.AccountingPeriodId == accountingPeriodId)
            .Select(r => new
            {
                r.Id,
                r.RunNo,
                r.Status,
                r.JournalEntryId,
                r.TotalGrossSalary,
                r.TotalEmployerSsc,
                r.TotalNetPay,
                r.TotalEmployeeSsc,
                r.TotalIncomeTax,
                r.TotalOtherDeductions
            })
            .ToArrayAsync(cancellationToken);

        var unpostedCount = runs.Count(r => r.Status is
            (byte)PayrollRunStatus.Draft or
            (byte)PayrollRunStatus.Calculated or
            (byte)PayrollRunStatus.PendingApproval or
            (byte)PayrollRunStatus.Approved);

        var postedRuns = runs
            .Where(r => r.Status == (byte)PayrollRunStatus.Posted)
            .ToArray();

        var journalIds = postedRuns
            .Where(r => r.JournalEntryId.HasValue)
            .Select(r => r.JournalEntryId!.Value)
            .Distinct()
            .ToArray();

        var journalsById = journalIds.Length == 0
            ? new Dictionary<long, (byte Status, decimal TotalDebit, decimal TotalCredit)>()
            : await context.JournalEntries
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId && journalIds.Contains(j.Id))
                .ToDictionaryAsync(
                    j => j.Id,
                    j => (j.Status, j.TotalDebit, j.TotalCredit),
                    cancellationToken);

        decimal totalVariance = 0m;
        var reconciliationMismatchCount = 0;

        foreach (var run in postedRuns)
        {
            var expectedDebit = run.TotalGrossSalary + run.TotalEmployerSsc;
            var expectedCredit = run.TotalNetPay + run.TotalEmployeeSsc + run.TotalEmployerSsc + run.TotalIncomeTax + run.TotalOtherDeductions;
            var internalDiff = Math.Abs(expectedDebit - expectedCredit);

            if (!run.JournalEntryId.HasValue ||
                !journalsById.TryGetValue(run.JournalEntryId.Value, out var journal) ||
                journal.Status != (byte)JournalStatus.Posted)
            {
                reconciliationMismatchCount++;
                totalVariance += expectedDebit + internalDiff;
                continue;
            }

            var glDiff = Math.Abs(expectedDebit - journal.TotalDebit) + Math.Abs(expectedCredit - journal.TotalCredit);
            if (internalDiff > 0m || glDiff > 0m)
            {
                reconciliationMismatchCount++;
                totalVariance += internalDiff + glDiff;
            }
        }

        var roundedVariance = CurrencyRules.RoundMonetary(totalVariance, currencyScale);
        var openExceptions = unpostedCount + reconciliationMismatchCount;
        var summary = openExceptions == 0 && roundedVariance == 0m
            ? $"Payroll reconciliation passed ({postedRuns.Length} posted run(s), 0 unposted runs, 0.000 GL variance)."
            : $"Payroll reconciliation blocked: {unpostedCount} unposted run(s), {reconciliationMismatchCount} GL mismatch(es), variance {roundedVariance}.";

        return new CloseReconciliationCheckInput(
            Category: CloseChecklistCategory.PayrollReconciliation,
            Code: "PAYROLL_RECON",
            Name: "Payroll Posting and GL Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: roundedVariance,
            OpenExceptionCount: openExceptions,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateTrialBalanceAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var totals = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate <= asOfDate
            group line by 1 into g
            select new
            {
                TotalDebit = g.Sum(x => x.Debit),
                TotalCredit = g.Sum(x => x.Credit)
            })
            .SingleOrDefaultAsync(cancellationToken);

        var totalDebit = totals?.TotalDebit ?? 0m;
        var totalCredit = totals?.TotalCredit ?? 0m;
        var variance = CurrencyRules.RoundMonetary(Math.Abs(totalDebit - totalCredit), currencyScale);

        var unbalancedJournalCount = await context.JournalEntries
            .AsNoTracking()
            .CountAsync(
                e => e.CompanyId == companyId &&
                     (e.Status == postedStatus || e.Status == reversedStatus) &&
                     e.PostingDate <= asOfDate &&
                     e.TotalDebit != e.TotalCredit,
                cancellationToken);

        var summary = variance == 0m && unbalancedJournalCount == 0
            ? $"Trial balance is balanced through {asOfDate:yyyy-MM-dd} (Debit={totalDebit}, Credit={totalCredit})."
            : $"Trial balance variance of {variance} with {unbalancedJournalCount} unbalanced posted journal(s) through {asOfDate:yyyy-MM-dd}.";

        return new CloseReconciliationCheckInput(
            Category: CloseChecklistCategory.TrialBalance,
            Code: "TB_BALANCE",
            Name: "Trial Balance Integrity",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: unbalancedJournalCount,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateAccountsReceivableAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var receivableAccountIds = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId &&
                        a.ControlAccountType == (byte)ControlAccountType.AccountsReceivable)
            .Select(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var nextDayUtc = asOfDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var reversedJournalIds = await context.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId &&
                        e.ReversalOfJournalEntryId != null &&
                        e.PostingDate <= asOfDate &&
                        (e.Status == postedStatus || e.Status == reversedStatus))
            .Select(e => e.ReversalOfJournalEntryId!.Value)
            .ToArrayAsync(cancellationToken);
        var reversed = reversedJournalIds.ToHashSet();

        var documents = (await (
            from document in context.CustomerDocuments.AsNoTracking()
            join journal in context.JournalEntries.AsNoTracking()
                on new { document.CompanyId, Id = document.JournalEntryId!.Value }
                equals new { journal.CompanyId, journal.Id }
            where document.CompanyId == companyId &&
                  document.Settlement == (byte)CustomerDocumentSettlement.Credit &&
                  document.JournalEntryId != null &&
                  journal.PostingDate <= asOfDate
            select new
            {
                document.Id,
                document.CustomerPartyId,
                document.Kind,
                document.GrossAmount,
                JournalEntryId = document.JournalEntryId!.Value
            })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        if (receivableAccountIds.Length == 0 && documents.Length == 0)
        {
            return new CloseReconciliationCheckInput(
                CloseChecklistCategory.AccountsReceivable,
                "AR_RECON",
                "Accounts Receivable Control Reconciliation",
                IsMandatoryBlocker: true,
                VarianceAmount: 0m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "No accounts receivable activity recorded for this period.");
        }

        var receipts = (await (
            from voucher in context.Vouchers.AsNoTracking()
            join line in context.VoucherLines.AsNoTracking()
                on new { voucher.CompanyId, VoucherId = voucher.Id }
                equals new { line.CompanyId, line.VoucherId }
            where voucher.CompanyId == companyId &&
                  voucher.VoucherType == ReceiptVoucherTypeCode &&
                  voucher.JournalEntryId != null &&
                  voucher.PostingDate <= asOfDate &&
                  line.PartyId != null &&
                  receivableAccountIds.Contains(line.AccountId)
            select new
            {
                VoucherId = voucher.Id,
                CustomerPartyId = line.PartyId!.Value,
                line.Amount,
                JournalEntryId = voucher.JournalEntryId!.Value
            })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var allocations = await context.CustomerSettlementAllocations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId &&
                        a.AllocationDate <= asOfDate &&
                        (a.Status == (byte)CustomerAllocationStatus.Active ||
                         (a.ReleasedAtUtc != null && a.ReleasedAtUtc >= nextDayUtc)))
            .ToArrayAsync(cancellationToken);

        var glBalance = receivableAccountIds.Length == 0
            ? 0m
            : await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      receivableAccountIds.Contains(line.AccountId) &&
                      line.PartyId != null &&
                      entry.PostingDate <= asOfDate &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus)
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;

        var allocatedToDoc = allocations
            .GroupBy(a => a.TargetCustomerDocumentId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var allocatedFromVoucher = allocations
            .Where(a => a.ReceiptVoucherId.HasValue)
            .GroupBy(a => (a.ReceiptVoucherId!.Value, a.CustomerPartyId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var allocatedFromCredit = allocations
            .Where(a => a.SourceCustomerDocumentId.HasValue)
            .GroupBy(a => a.SourceCustomerDocumentId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var openTargets = documents
            .Where(d => CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)d.Kind))
            .Sum(d => d.GrossAmount - allocatedToDoc.GetValueOrDefault(d.Id));
        var unappliedReceipts = receipts
            .GroupBy(r => (r.VoucherId, r.CustomerPartyId))
            .Sum(g => g.Sum(x => x.Amount) - allocatedFromVoucher.GetValueOrDefault(g.Key));
        var unappliedCredits = documents
            .Where(d => !CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)d.Kind))
            .Sum(d => d.GrossAmount - allocatedFromCredit.GetValueOrDefault(d.Id));

        var subledgerNet = openTargets - unappliedReceipts - unappliedCredits;
        var variance = CurrencyRules.RoundMonetary(Math.Abs(glBalance - subledgerNet), currencyScale);

        var summary = variance == 0m
            ? $"AR subledger ({subledgerNet}) reconciles to GL control ({glBalance})."
            : $"AR subledger ({subledgerNet}) differs from GL control ({glBalance}) by {variance}.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.AccountsReceivable,
            "AR_RECON",
            "Accounts Receivable Control Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: variance == 0m ? 0 : 1,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateAccountsPayableAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var payableAccountIds = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId &&
                        a.ControlAccountType == (byte)ControlAccountType.AccountsPayable)
            .Select(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;

        var reversedJournalIds = await context.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId &&
                        e.ReversalOfJournalEntryId != null &&
                        e.PostingDate <= asOfDate &&
                        (e.Status == postedStatus || e.Status == reversedStatus))
            .Select(e => e.ReversalOfJournalEntryId!.Value)
            .ToArrayAsync(cancellationToken);
        var reversed = reversedJournalIds.ToHashSet();

        var documents = (await (
            from document in context.SupplierDocuments.AsNoTracking()
            join journal in context.JournalEntries.AsNoTracking()
                on new { document.CompanyId, Id = document.JournalEntryId!.Value }
                equals new { journal.CompanyId, journal.Id }
            where document.CompanyId == companyId &&
                  document.Settlement == (byte)PurchaseSettlementTerms.Credit &&
                  document.JournalEntryId != null &&
                  journal.PostingDate <= asOfDate
            select new
            {
                document.Id,
                document.SupplierPartyId,
                document.Kind,
                document.GrossAmount,
                JournalEntryId = document.JournalEntryId!.Value
            })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        if (payableAccountIds.Length == 0 && documents.Length == 0)
        {
            return new CloseReconciliationCheckInput(
                CloseChecklistCategory.AccountsPayable,
                "AP_RECON",
                "Accounts Payable Control Reconciliation",
                IsMandatoryBlocker: true,
                VarianceAmount: 0m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "No accounts payable activity recorded for this period.");
        }

        var payments = (await (
            from voucher in context.Vouchers.AsNoTracking()
            join line in context.VoucherLines.AsNoTracking()
                on new { voucher.CompanyId, VoucherId = voucher.Id }
                equals new { line.CompanyId, line.VoucherId }
            where voucher.CompanyId == companyId &&
                  voucher.VoucherType == PaymentVoucherTypeCode &&
                  voucher.JournalEntryId != null &&
                  voucher.PostingDate <= asOfDate &&
                  line.PartyId != null &&
                  payableAccountIds.Contains(line.AccountId)
            select new
            {
                VoucherId = voucher.Id,
                SupplierPartyId = line.PartyId!.Value,
                line.Amount,
                JournalEntryId = voucher.JournalEntryId!.Value
            })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var allocations = await context.SupplierSettlementAllocations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId &&
                        a.AllocationDate <= asOfDate &&
                        (a.Status == (byte)SupplierAllocationStatus.Active || a.ReleasedOn > asOfDate))
            .ToArrayAsync(cancellationToken);

        var glBalance = payableAccountIds.Length == 0
            ? 0m
            : await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      payableAccountIds.Contains(line.AccountId) &&
                      line.PartyId != null &&
                      entry.PostingDate <= asOfDate &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus)
                select (decimal?)(line.Credit - line.Debit))
                .SumAsync(cancellationToken) ?? 0m;

        var allocatedToDoc = allocations
            .GroupBy(a => a.SupplierDocumentId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var allocatedFromVoucher = allocations
            .Where(a => a.PaymentVoucherId.HasValue)
            .GroupBy(a => (a.PaymentVoucherId!.Value, a.SupplierPartyId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var allocatedFromCredit = allocations
            .Where(a => a.CreditSupplierDocumentId.HasValue)
            .GroupBy(a => a.CreditSupplierDocumentId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var openTargets = documents
            .Where(d => SupplierSettlementRules.IsSettlementTarget((SupplierDocumentKind)d.Kind))
            .Sum(d => d.GrossAmount - allocatedToDoc.GetValueOrDefault(d.Id));
        var unappliedPayments = payments
            .GroupBy(p => (p.VoucherId, p.SupplierPartyId))
            .Sum(g => g.Sum(x => x.Amount) - allocatedFromVoucher.GetValueOrDefault(g.Key));
        var unappliedCredits = documents
            .Where(d => d.Kind == (byte)SupplierDocumentKind.CreditNote)
            .Sum(d => d.GrossAmount - allocatedFromCredit.GetValueOrDefault(d.Id));

        var subledgerNet = openTargets - unappliedPayments - unappliedCredits;
        var variance = CurrencyRules.RoundMonetary(Math.Abs(glBalance - subledgerNet), currencyScale);

        var summary = variance == 0m
            ? $"AP subledger ({subledgerNet}) reconciles to GL control ({glBalance})."
            : $"AP subledger ({subledgerNet}) differs from GL control ({glBalance}) by {variance}.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.AccountsPayable,
            "AP_RECON",
            "Accounts Payable Control Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: variance == 0m ? 0 : 1,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateBankReconciliationAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var reversedStatus = (int)BankReconciliationStatus.Reversed;
        var inProgressStatus = (int)BankReconciliationStatus.InProgress;

        var issues = await context.BankReconciliations
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.StatementDate <= asOfDate &&
                        r.Status != reversedStatus &&
                        (r.Status == inProgressStatus || r.Difference != 0m))
            .Select(r => new { r.Id, r.Status, r.Difference })
            .ToArrayAsync(cancellationToken);

        var openExceptions = issues.Length;
        var variance = CurrencyRules.RoundMonetary(
            issues.Sum(i => Math.Abs(i.Difference)),
            currencyScale);

        var summary = openExceptions == 0 && variance == 0m
            ? "All bank reconciliations through period end are finalized and balanced."
            : $"{openExceptions} bank reconciliation(s) are unfinalized or out of balance (total variance {variance}).";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.BankingAndTreasury,
            "BANK_RECON",
            "Bank & Treasury Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: openExceptions,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateInventoryAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var inventoryAssetAccountIds = await context.InventoryItems
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.InventoryAssetAccountId.HasValue)
            .Select(i => i.InventoryAssetAccountId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var postedInvStatus = (int)InventoryDocumentStatus.Posted;
        var reversedInvStatus = (int)InventoryDocumentStatus.Reversed;
        var ledgerEntries = await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId &&
                e.MovementDate <= asOfDate &&
                (e.Status == postedInvStatus || e.Status == reversedInvStatus))
            .Select(e => new { e.MovementType, e.TotalCostBase })
            .ToArrayAsync(cancellationToken);

        var subledgerValuation = CurrencyRules.RoundMonetary(
            ledgerEntries.Sum(e => IsInboundStockMovement((StockMovementType)e.MovementType)
                ? e.TotalCostBase
                : -e.TotalCostBase),
            currencyScale);

        if (inventoryAssetAccountIds.Length == 0 && subledgerValuation == 0m)
        {
            return new CloseReconciliationCheckInput(
                CloseChecklistCategory.Inventory,
                "INVENTORY_RECON",
                "Inventory Valuation to GL Reconciliation",
                IsMandatoryBlocker: true,
                VarianceAmount: 0m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "No inventory valuation activity recorded for this period.");
        }

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var glInventoryBalance = inventoryAssetAccountIds.Length == 0
            ? 0m
            : await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      inventoryAssetAccountIds.Contains(line.AccountId) &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;

        var variance = CurrencyRules.RoundMonetary(
            Math.Abs(glInventoryBalance - subledgerValuation),
            currencyScale);

        var summary = variance == 0m
            ? $"Inventory subledger valuation ({subledgerValuation}) reconciles to GL ({glInventoryBalance})."
            : $"Inventory subledger valuation ({subledgerValuation}) differs from GL ({glInventoryBalance}) by {variance}.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.Inventory,
            "INVENTORY_RECON",
            "Inventory Valuation to GL Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: variance == 0m ? 0 : 1,
            IsCompleted: true,
            Summary: summary);
    }

    private static bool IsInboundStockMovement(StockMovementType movementType) =>
        movementType is StockMovementType.Receipt
            or StockMovementType.TransferIn
            or StockMovementType.AdjustmentIncrease
            or StockMovementType.SalesReturn;

    private static async Task<CloseReconciliationCheckInput> EvaluateFixedAssetsAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var categoryAccounts = await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new { c.AssetCostAccountId, c.AccumulatedDepreciationAccountId })
            .ToArrayAsync(cancellationToken);

        var draftAssetStatus = (byte)FixedAssetStatus.Draft;
        var reversedAssetStatus = (byte)FixedAssetStatus.Reversed;
        var candidateAssets = await context.FixedAssets
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId &&
                        a.AcquisitionDate <= asOfDate &&
                        a.Status != draftAssetStatus)
            .Select(a => new
            {
                a.Id,
                a.AcquisitionCostBase,
                a.Status,
                a.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedDisposalStatus = (byte)FixedAssetDisposalStatus.Posted;
        var reversedDisposalStatus = (byte)FixedAssetDisposalStatus.Reversed;
        var candidateDisposals = await context.FixedAssetDisposals
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId &&
                        d.DisposalDate <= asOfDate &&
                        (d.Status == postedDisposalStatus || d.Status == reversedDisposalStatus))
            .Select(d => new
            {
                d.FixedAssetId,
                d.Status,
                d.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedRunStatus = (byte)DepreciationRunStatus.Posted;
        var reversedRunStatus = (byte)DepreciationRunStatus.Reversed;
        var candidateDeprLines = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join run in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { line.CompanyId, Id = line.DepreciationRunId }
                equals new { run.CompanyId, run.Id }
            where line.CompanyId == companyId &&
                  run.RunDate <= asOfDate &&
                  (run.Status == postedRunStatus || run.Status == reversedRunStatus)
            select new
            {
                line.FixedAssetId,
                line.DepreciationAmountBase,
                RunStatus = run.Status,
                run.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var reversedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Reversed;
        var candidateImpairments = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId &&
                        i.ImpairmentDate <= asOfDate &&
                        (i.Status == postedImpairmentStatus || i.Status == reversedImpairmentStatus))
            .Select(i => new
            {
                i.FixedAssetId,
                i.ImpairmentAmountBase,
                i.Status,
                i.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var reversalJournalIds = candidateAssets
            .Where(a => a.Status == reversedAssetStatus && a.ReversalJournalEntryId.HasValue)
            .Select(a => a.ReversalJournalEntryId!.Value)
            .Concat(candidateDisposals
                .Where(d => d.Status == reversedDisposalStatus && d.ReversalJournalEntryId.HasValue)
                .Select(d => d.ReversalJournalEntryId!.Value))
            .Concat(candidateDeprLines
                .Where(l => l.RunStatus == reversedRunStatus && l.ReversalJournalEntryId.HasValue)
                .Select(l => l.ReversalJournalEntryId!.Value))
            .Concat(candidateImpairments
                .Where(i => i.Status == reversedImpairmentStatus && i.ReversalJournalEntryId.HasValue)
                .Select(i => i.ReversalJournalEntryId!.Value))
            .Distinct()
            .ToArray();

        var reversalPostingDates = reversalJournalIds.Length == 0
            ? new Dictionary<long, DateOnly>()
            : await context.JournalEntries
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId && reversalJournalIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.PostingDate, cancellationToken);

        bool IsReversedOnOrBeforeAsOf(long? reversalJournalEntryId) =>
            !reversalJournalEntryId.HasValue ||
            (reversalPostingDates.TryGetValue(reversalJournalEntryId.Value, out var revDate) && revDate <= asOfDate);

        var disposedAssetIds = candidateDisposals
            .Where(d => d.Status == postedDisposalStatus || !IsReversedOnOrBeforeAsOf(d.ReversalJournalEntryId))
            .Select(d => d.FixedAssetId)
            .ToHashSet();

        var activeAssets = candidateAssets
            .Where(a =>
                (a.Status != reversedAssetStatus || !IsReversedOnOrBeforeAsOf(a.ReversalJournalEntryId)) &&
                !disposedAssetIds.Contains(a.Id))
            .ToArray();

        var activeAssetIds = activeAssets.Select(a => a.Id).ToHashSet();
        var subledgerCost = CurrencyRules.RoundMonetary(
            activeAssets.Sum(a => a.AcquisitionCostBase),
            currencyScale);

        var deprTotal = candidateDeprLines
            .Where(l =>
                activeAssetIds.Contains(l.FixedAssetId) &&
                (l.RunStatus == postedRunStatus || !IsReversedOnOrBeforeAsOf(l.ReversalJournalEntryId)))
            .Sum(l => l.DepreciationAmountBase);

        var impairmentTotal = candidateImpairments
            .Where(i =>
                activeAssetIds.Contains(i.FixedAssetId) &&
                (i.Status == postedImpairmentStatus || !IsReversedOnOrBeforeAsOf(i.ReversalJournalEntryId)))
            .Sum(i => i.ImpairmentAmountBase);

        var subledgerAccumDepr = CurrencyRules.RoundMonetary(deprTotal + impairmentTotal, currencyScale);

        if (categoryAccounts.Length == 0 && subledgerCost == 0m && subledgerAccumDepr == 0m)
        {
            return new CloseReconciliationCheckInput(
                CloseChecklistCategory.FixedAssets,
                "FIXED_ASSETS_RECON",
                "Fixed Assets Register to GL Reconciliation",
                IsMandatoryBlocker: true,
                VarianceAmount: 0m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "No fixed asset activity recorded for this period.");
        }

        var costAccountIds = categoryAccounts
            .Select(c => c.AssetCostAccountId)
            .Distinct()
            .ToArray();
        var accumDeprAccountIds = categoryAccounts
            .Select(c => c.AccumulatedDepreciationAccountId)
            .Distinct()
            .ToArray();

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var glCost = costAccountIds.Length == 0
            ? 0m
            : await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      costAccountIds.Contains(line.AccountId) &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;

        var glAccumDepr = accumDeprAccountIds.Length == 0
            ? 0m
            : await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      accumDeprAccountIds.Contains(line.AccountId) &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Credit - line.Debit))
                .SumAsync(cancellationToken) ?? 0m;

        var proof = AssetDisposalAndImpairmentCalculator.EvaluateGlReconciliation(
            subledgerCost,
            subledgerAccumDepr,
            glCost,
            glAccumDepr,
            currencyScale);

        var variance = CurrencyRules.RoundMonetary(
            Math.Abs(proof.CostDifference) + Math.Abs(proof.AccumulatedDepreciationDifference),
            currencyScale);

        var summary = proof.IsReconciled
            ? $"Fixed asset register cost ({subledgerCost}) and accumulated depreciation ({subledgerAccumDepr}) reconcile to GL."
            : $"Fixed asset register differs from GL (Cost diff={proof.CostDifference}, AccumDepr diff={proof.AccumulatedDepreciationDifference}).";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.FixedAssets,
            "FIXED_ASSETS_RECON",
            "Fixed Assets Register to GL Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: proof.IsReconciled ? 0 : 1,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateTaxReconciliationAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly periodStartDate,
        DateOnly periodEndDate,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var report = await TaxCompliancePersistence.ReconcileAsync(
            context,
            companyId,
            periodStartDate,
            periodEndDate,
            cancellationToken);

        var variance = CurrencyRules.RoundMonetary(
            report.Accounts.Sum(a => Math.Abs(a.Difference)),
            currencyScale);
        var unbalancedCount = report.Accounts.Count(a => !a.IsBalanced);

        var summary = report.IsBalanced
            ? "Tax subledger reconciles to tax GL accounts for the period."
            : $"{unbalancedCount} tax account(s) have reconciliation variance totaling {variance}.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.Tax,
            "TAX_RECON",
            "Tax Subledger to GL Reconciliation",
            IsMandatoryBlocker: true,
            VarianceAmount: variance,
            OpenExceptionCount: unbalancedCount,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluateEInvoicingAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)CustomerDocumentStatus.Posted;
        var submissions = await (
            from submission in context.EInvoiceSubmissions.AsNoTracking()
            join document in context.CustomerDocuments.AsNoTracking()
                on new { submission.CompanyId, Id = submission.CustomerDocumentId }
                equals new { document.CompanyId, document.Id }
            where submission.CompanyId == companyId &&
                  document.Status == postedStatus &&
                  document.DocumentDate <= asOfDate
            select new
            {
                submission.Id,
                submission.CustomerDocumentId,
                submission.Status
            })
            .ToArrayAsync(cancellationToken);

        var unresolvedCount = submissions
            .GroupBy(s => s.CustomerDocumentId)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .Count(latest =>
                latest.Status == (int)EInvoiceSubmissionStatus.Rejected ||
                latest.Status == (int)EInvoiceSubmissionStatus.ManualReview ||
                latest.Status == (int)EInvoiceSubmissionStatus.Pending ||
                latest.Status == (int)EInvoiceSubmissionStatus.Retry);

        var summary = unresolvedCount == 0
            ? "No unresolved critical e-invoicing exceptions through period end."
            : $"{unresolvedCount} posted customer document(s) have unresolved Rejected, ManualReview, Pending, or Retry e-invoice submissions.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.EInvoicing,
            "EINVOICE_EXCEPTIONS",
            "E-Invoicing Critical Exceptions",
            IsMandatoryBlocker: true,
            VarianceAmount: 0m,
            OpenExceptionCount: unresolvedCount,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<CloseReconciliationCheckInput> EvaluatePendingWorkflowsAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        var periodEndUtc = asOfDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var pendingCount = await context.WorkflowInstances
            .AsNoTracking()
            .CountAsync(
                w => w.CompanyId == companyId &&
                     w.State == (byte)WorkflowState.Submitted &&
                     w.SubmittedAtUtc < periodEndUtc,
                cancellationToken);

        var summary = pendingCount == 0
            ? "No pending approval workflows through period end."
            : $"{pendingCount} approval workflow(s) remain pending decision through period end.";

        return new CloseReconciliationCheckInput(
            CloseChecklistCategory.PendingWorkflows,
            "PENDING_WORKFLOWS",
            "Pending Approval Workflows",
            IsMandatoryBlocker: false,
            VarianceAmount: 0m,
            OpenExceptionCount: pendingCount,
            IsCompleted: true,
            Summary: summary);
    }

    private static async Task<AccountingPeriod?> LockAccountingPeriodAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountingPeriodId,
        CancellationToken cancellationToken) =>
        await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {accountingPeriodId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<FiscalYear?> LockFiscalYearAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken) =>
        await context.FiscalYears
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FiscalYear] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {fiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<PeriodCloseRunSummary> LoadPeriodCloseRunOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long periodCloseRunId,
        CancellationToken cancellationToken)
    {
        var record = await context.PeriodCloseRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == periodCloseRunId,
                cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Period close run {periodCloseRunId} was not found.");

        var mapped = await MapPeriodCloseRunSummariesAsync(context, companyId, [record], cancellationToken);
        return mapped[0];
    }

    private static async Task<IReadOnlyList<PeriodCloseRunSummary>> MapPeriodCloseRunSummariesAsync(
        LedgerFlowDbContext context,
        long companyId,
        PeriodCloseRunRecord[] records,
        CancellationToken cancellationToken)
    {
        if (records.Length == 0)
        {
            return [];
        }

        var runIds = records.Select(r => r.Id).ToArray();
        var items = await context.PeriodCloseChecklistItems
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && runIds.Contains(i.PeriodCloseRunId))
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Code)
            .ToArrayAsync(cancellationToken);

        var itemsByRun = items
            .GroupBy(i => i.PeriodCloseRunId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<PeriodCloseChecklistItemView>)g
                    .Select(i => new PeriodCloseChecklistItemView(
                        (CloseChecklistCategory)i.Category,
                        i.Code,
                        i.Name,
                        i.IsMandatoryBlocker,
                        i.VarianceAmount,
                        i.OpenExceptionCount,
                        i.IsCompleted,
                        (CloseChecklistItemStatus)i.Status,
                        i.Summary))
                    .ToArray());

        return records.Select(r => new PeriodCloseRunSummary(
            Id: r.Id,
            CompanyId: r.CompanyId,
            FiscalYearId: r.FiscalYearId,
            AccountingPeriodId: r.AccountingPeriodId,
            Mode: (PeriodCloseMode)r.Mode,
            Status: (PeriodCloseRunStatus)r.Status,
            CommandId: r.CommandId,
            BlockingCount: r.BlockingCount,
            WarningCount: r.WarningCount,
            InitiatedByUserId: r.InitiatedByUserId,
            InitiatedAtUtc: r.InitiatedAtUtc,
            CompletedByUserId: r.CompletedByUserId,
            CompletedAtUtc: r.CompletedAtUtc,
            ReopenedByUserId: r.ReopenedByUserId,
            ReopenedAtUtc: r.ReopenedAtUtc,
            ReopenReason: r.ReopenReason,
            ReopenWorkflowRequestId: r.ReopenWorkflowRequestId,
            Notes: r.Notes,
            RowVersion: EncodeRowVersion(r.RowVersion),
            Items: itemsByRun.GetValueOrDefault(r.Id, []))).ToArray();
    }

    private static async Task<YearEndCloseRunSummary> LoadYearEndCloseRunOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        var run = await context.YearEndCloseRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == yearEndCloseRunId,
                cancellationToken)
            ?? throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Year-end close run {yearEndCloseRunId} was not found.");

        var mapped = await MapYearEndCloseRunSummariesAsync(context, companyId, [run], cancellationToken);
        return mapped[0];
    }

    private static async Task<IReadOnlyList<YearEndCloseRunSummary>> LoadYearEndCloseRunSummariesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        var query = context.YearEndCloseRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(r => r.FiscalYearId == fiscalYearId.Value);
        }

        var runs = await query
            .OrderByDescending(r => r.ClosedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return await MapYearEndCloseRunSummariesAsync(context, companyId, runs, cancellationToken);
    }

    private static async Task<IReadOnlyList<YearEndCloseRunSummary>> MapYearEndCloseRunSummariesAsync(
        LedgerFlowDbContext context,
        long companyId,
        YearEndCloseRunRecord[] runs,
        CancellationToken cancellationToken)
    {
        if (runs.Length == 0)
        {
            return [];
        }

        var runIds = runs.Select(r => r.Id).ToArray();
        var journalIds = runs
            .SelectMany(r => new[] { r.ClosingJournalEntryId, r.ReversalJournalEntryId })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        var journalNumbers = journalIds.Length == 0
            ? new Dictionary<long, string?>()
            : await context.JournalEntries
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId && journalIds.Contains(j.Id))
                .ToDictionaryAsync(j => j.Id, j => j.JournalNo, cancellationToken);

        var snapshotCounts = await context.FiscalYearOpeningBalanceSnapshots
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && runIds.Contains(s.YearEndCloseRunId))
            .GroupBy(s => s.YearEndCloseRunId)
            .Select(g => new { RunId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RunId, x => x.Count, cancellationToken);

        return runs.Select(r => new YearEndCloseRunSummary(
            Id: r.Id,
            CompanyId: r.CompanyId,
            FiscalYearId: r.FiscalYearId,
            RetainedEarningsAccountId: r.RetainedEarningsAccountId,
            ClosingJournalEntryId: r.ClosingJournalEntryId,
            ClosingJournalNo: r.ClosingJournalEntryId.HasValue
                ? journalNumbers.GetValueOrDefault(r.ClosingJournalEntryId.Value)
                : null,
            ReversalJournalEntryId: r.ReversalJournalEntryId,
            ReversalJournalNo: r.ReversalJournalEntryId.HasValue
                ? journalNumbers.GetValueOrDefault(r.ReversalJournalEntryId.Value)
                : null,
            Status: (YearEndCloseStatus)r.Status,
            NetIncome: r.NetIncome,
            TotalDebit: r.TotalDebit,
            TotalCredit: r.TotalCredit,
            SnapshotSha256: r.SnapshotSha256,
            CommandId: r.CommandId,
            ClosedByUserId: r.ClosedByUserId,
            ClosedAtUtc: r.ClosedAtUtc,
            ReversedByUserId: r.ReversedByUserId,
            ReversedAtUtc: r.ReversedAtUtc,
            ReversalReason: r.ReversalReason,
            OpeningBalanceAccountCount: snapshotCounts.GetValueOrDefault(r.Id, 0),
            RowVersion: EncodeRowVersion(r.RowVersion))).ToArray();
    }

    private static PeriodCloseChecklistItemView MapChecklistItemView(CloseChecklistEvaluatedItem item) =>
        new(
            item.Category,
            item.Code,
            item.Name,
            item.IsMandatoryBlocker,
            item.VarianceAmount,
            item.OpenExceptionCount,
            item.IsCompleted,
            item.Status,
            item.Summary);

    private static string SerializeManualChecklistCanonical(IReadOnlyList<ManualChecklistItemInput>? items)
    {
        if (items is null || items.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(
            ';',
            items
                .OrderBy(i => i.Code, StringComparer.Ordinal)
                .Select(i => $"{i.Code.Trim()}|{i.Name.Trim()}|{i.IsMandatoryBlocker}|{i.IsCompleted}|{i.Summary?.Trim() ?? string.Empty}"));
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static string ComputeSha256Hex(string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

    private static void EnsureIdempotentCommandMatch(
        CommandExecution existing,
        string expectedCommandType,
        byte[] requestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new PeriodCloseDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new PeriodCloseDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static async Task SaveWithConcurrencyGuardAsync(
        LedgerFlowDbContext context,
        string entityName,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new PeriodCloseDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.",
                ex);
        }
    }
}
