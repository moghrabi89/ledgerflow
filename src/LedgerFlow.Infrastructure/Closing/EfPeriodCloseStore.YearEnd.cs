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

public sealed partial class EfPeriodCloseStore
{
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
