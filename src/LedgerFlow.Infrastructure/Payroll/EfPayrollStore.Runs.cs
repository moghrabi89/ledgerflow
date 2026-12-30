using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Payroll;

public sealed partial class EfPayrollStore
{
    public async Task<IReadOnlyList<PayrollRunSummarySnapshot>> ListRunsAsync(
        long companyId,
        long? fiscalYearId,
        PayrollRunStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.PayrollRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(r => r.FiscalYearId == fiscalYearId.Value);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(r => r.Status == statusByte);
        }

        var rows = await query
            .OrderByDescending(r => r.PayDate)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapRunSummary).ToArray();
    }

    public async Task<PayrollRunDetailSnapshot?> GetRunAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await LoadRunDetailAsync(context, companyId, payrollRunId, cancellationToken);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
        PayrollActor actor,
        CreateAndCalculatePayrollRunCommand command,
        long ruleVersionId,
        long activationId,
        IReadOnlyList<PayrollLineCalculationResult> calculatedLines,
        PayrollRunTotals totals,
        CancellationToken cancellationToken)
    {
        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHash = ComputeRequestHash(
            JsonSerializer.Serialize(new
            {
                commandType = CommandTypeCreateRun,
                actor.CompanyId,
                command.FiscalYearId,
                command.AccountingPeriodId,
                runKind = (byte)command.RunKind,
                payDate = command.PayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ruleVersionId,
                activationId,
                command.Accounts,
                totals.EmployeeCount,
                totals.TotalGrossSalary,
                totals.TotalNetPay,
                notes = normalizedNotes
            }, PayloadJsonOptions));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypeCreateRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var existingRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return existingRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(existingRun);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == actor.CompanyId && fy.Id == command.FiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {command.AccountingPeriodId}
                   AND [FiscalYearId] = {command.FiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null || period is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "Fiscal year or accounting period was not found."));
        }

        if (command.PayDate < fiscalYear.StartDate ||
            command.PayDate > fiscalYear.EndDate ||
            command.PayDate < period.StartDate ||
            command.PayDate > period.EndDate)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "PayDate does not fall within the selected accounting period."));
        }

        if (fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            period.Status != (byte)AccountingPeriodStatus.Open)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PeriodLocked<PayrollRunDetailSnapshot>(
                "The selected accounting period is locked or closed.");
        }

        var accountIssues = await ValidateRunAccountsAsync(context, actor.CompanyId, command.Accounts, cancellationToken);
        if (accountIssues.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new PayrollResult<PayrollRunDetailSnapshot>(
                PayrollOperationStatus.ValidationFailed,
                null,
                accountIssues);
        }

        var runKindByte = (byte)command.RunKind;
        var reversedByte = (byte)PayrollRunStatus.Reversed;
        var cancelledByte = (byte)PayrollRunStatus.Cancelled;
        var activeRunExists = await context.PayrollRuns
            .AsNoTracking()
            .AnyAsync(
                r =>
                    r.CompanyId == actor.CompanyId &&
                    r.AccountingPeriodId == command.AccountingPeriodId &&
                    r.RunKind == runKindByte &&
                    r.Status != reversedByte &&
                    r.Status != cancelledByte,
                cancellationToken);
        if (activeRunExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"An active {command.RunKind} payroll run already exists for accounting period {command.AccountingPeriodId}.");
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var runNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            actor.CompanyId,
            command.FiscalYearId,
            FinancialDocumentType.PayrollRun,
            "PAY",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var run = new PayrollRun
        {
            CompanyId = actor.CompanyId,
            RunNo = runNo,
            FiscalYearId = command.FiscalYearId,
            AccountingPeriodId = command.AccountingPeriodId,
            RunKind = runKindByte,
            Status = (byte)PayrollRunStatus.Calculated,
            PayDate = command.PayDate,
            CurrencyCode = company.BaseCurrencyCode,
            RuleVersionId = ruleVersionId,
            ActivationId = activationId,
            EmployerSscExpenseAccountId = command.Accounts.EmployerSscExpenseAccountId,
            NetPayrollPayableAccountId = command.Accounts.NetPayrollPayableAccountId,
            SscPayableAccountId = command.Accounts.SscPayableAccountId,
            IncomeTaxPayableAccountId = command.Accounts.IncomeTaxPayableAccountId,
            OtherDeductionsPayableAccountId = command.Accounts.OtherDeductionsPayableAccountId,
            EmployeeCount = totals.EmployeeCount,
            TotalGrossSalary = totals.TotalGrossSalary,
            TotalEmployeeSsc = totals.TotalEmployeeSsc,
            TotalEmployerSsc = totals.TotalEmployerSsc,
            TotalIncomeTax = totals.TotalIncomeTax,
            TotalOtherDeductions = totals.TotalOtherDeductions,
            TotalNetPay = totals.TotalNetPay,
            Notes = normalizedNotes,
            CommandId = command.CommandId,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            CalculatedByUserId = actor.UserId,
            CalculatedAtUtc = actor.OccurredAtUtc
        };

        context.PayrollRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);

        var lineEntities = calculatedLines
            .Select(line => new PayrollRunLine
            {
                CompanyId = actor.CompanyId,
                PayrollRunId = run.Id,
                EmployeeId = line.EmployeeId,
                ExpenseAccountId = line.ExpenseAccountId,
                BranchId = line.Dimensions?.BranchId,
                DepartmentId = line.Dimensions?.DepartmentId,
                CostCenterId = line.Dimensions?.CostCenterId,
                ProjectId = line.Dimensions?.ProjectId,
                ProfitCenterId = line.Dimensions?.ProfitCenterId,
                BaseSalary = line.BaseSalary,
                HousingAllowance = line.HousingAllowance,
                TransportAllowance = line.TransportAllowance,
                OtherFixedAllowance = line.OtherFixedAllowance,
                GrossSalary = line.GrossSalary,
                InsurableSalary = line.InsurableSalary,
                EmployeeSscAmount = line.EmployeeSscAmount,
                EmployerSscAmount = line.EmployerSscAmount,
                AnnualizedTaxableIncome = line.AnnualizedTaxableIncome,
                IncomeTaxAmount = line.IncomeTaxAmount,
                OtherDeductionsAmount = line.OtherDeductionsAmount,
                NetPay = line.NetPay
            })
            .ToArray();

        context.PayrollRunLines.AddRange(lineEntities);

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeCreateRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        // PDPL-compliant redacted audit payload: run totals & counts only (never individual employee salaries).
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_CALCULATED",
            TargetTypePayrollRun,
            run.Id,
            reason: null,
            before: null,
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Calculated.ToString(),
                run.FiscalYearId,
                run.AccountingPeriodId,
                run.RuleVersionId,
                run.ActivationId,
                run.EmployeeCount,
                run.TotalGrossSalary,
                run.TotalEmployeeSsc,
                run.TotalEmployerSsc,
                run.TotalIncomeTax,
                run.TotalOtherDeductions,
                run.TotalNetPay
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
        PayrollActor actor,
        long payrollRunId,
        PostPayrollRunCommand command,
        long? resolvedWorkflowApprovalId,
        CancellationToken cancellationToken)
    {
        var requestHash = ComputeRequestHash(
            $"{CommandTypePostRun}|{actor.CompanyId}|{payrollRunId}|{Convert.ToBase64String(command.ExpectedRowVersion)}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypePostRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var replayRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return replayRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(replayRun);
        }

        var run = await context.PayrollRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[PayrollRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {payrollRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        if (!run.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRunDetailSnapshot>();
        }

        var currentStatus = (PayrollRunStatus)run.Status;
        if (currentStatus is not PayrollRunStatus.Calculated and not PayrollRunStatus.Approved)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"Payroll run '{run.RunNo}' is in status '{currentStatus}' and cannot be posted.");
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == actor.CompanyId && fy.Id == run.FiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {run.AccountingPeriodId}
                   AND [FiscalYearId] = {run.FiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null ||
            period is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            period.Status != (byte)AccountingPeriodStatus.Open)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PeriodLocked<PayrollRunDetailSnapshot>(
                "Cannot post payroll run because the accounting period is locked or closed.");
        }

        var runLines = await context.PayrollRunLines
            .AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && l.PayrollRunId == run.Id)
            .OrderBy(l => l.Id)
            .ToArrayAsync(cancellationToken);

        if (runLines.Length == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.NoActiveEmployees, "Payroll run has no calculated lines to post."));
        }

        var empCodesById = await context.PayrollEmployees
            .AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId && runLines.Select(l => l.EmployeeId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.EmployeeCode, cancellationToken);

        var calcResults = runLines
            .Select(l => new PayrollLineCalculationResult(
                EmployeeId: l.EmployeeId,
                EmployeeCode: empCodesById.GetValueOrDefault(l.EmployeeId, l.EmployeeId.ToString(CultureInfo.InvariantCulture)),
                ExpenseAccountId: l.ExpenseAccountId,
                Dimensions: ToDimensionAssignment(l.BranchId, l.DepartmentId, l.CostCenterId, l.ProjectId, l.ProfitCenterId),
                BaseSalary: l.BaseSalary,
                HousingAllowance: l.HousingAllowance,
                TransportAllowance: l.TransportAllowance,
                OtherFixedAllowance: l.OtherFixedAllowance,
                GrossSalary: l.GrossSalary,
                InsurableSalary: l.InsurableSalary,
                EmployeeSscAmount: l.EmployeeSscAmount,
                EmployerSscAmount: l.EmployerSscAmount,
                AnnualizedTaxableIncome: l.AnnualizedTaxableIncome,
                IncomeTaxAmount: l.IncomeTaxAmount,
                OtherDeductionsAmount: l.OtherDeductionsAmount,
                NetPay: l.NetPay))
            .ToArray();

        var accountMap = new PayrollJournalAccountMap(
            run.EmployerSscExpenseAccountId,
            run.NetPayrollPayableAccountId,
            run.SscPayableAccountId,
            run.IncomeTaxPayableAccountId,
            run.OtherDeductionsPayableAccountId);

        JournalLineDefinition[] journalLineDefs;
        try
        {
            journalLineDefs = PayrollRules.BuildBalancedJournalLines(calcResults, accountMap, run.RunNo);
        }
        catch (PayrollDomainException ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(ex.ErrorCode, ex.Message));
        }

        var totals = JournalRules.CalculateTotals(journalLineDefs);
        var occurredUtc = actor.OccurredAtUtc.UtcDateTime;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        // 3-step Draft -> Lines -> Posted sequence required by TR_JournalEntryLine_ImmutablePosted.
        var journal = new JournalEntry
        {
            CompanyId = actor.CompanyId,
            JournalNo = run.RunNo,
            JournalType = (byte)JournalType.PayrollRun,
            DocumentDate = run.PayDate,
            PostingDate = run.PayDate,
            FiscalYearId = run.FiscalYearId,
            AccountingPeriodId = run.AccountingPeriodId,
            ReferenceNo = run.RunNo,
            Description = $"Payroll run {run.RunNo} ({run.EmployeeCount} employees)",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = journalLineDefs
            .Select(line => new JournalEntryLine
            {
                CompanyId = actor.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                PartyId = null,
                BranchId = line.Dimensions?.BranchId,
                DepartmentId = line.Dimensions?.DepartmentId,
                CostCenterId = line.Dimensions?.CostCenterId,
                ProjectId = line.Dimensions?.ProjectId,
                ProfitCenterId = line.Dimensions?.ProfitCenterId,
                SourceVoucherLineId = null,
                Debit = line.Debit,
                Credit = line.Credit,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredUtc
            })
            .ToArray();
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = totals.Debit;
        journal.TotalCredit = totals.Credit;
        journal.PostedByUserId = actor.UserId;
        journal.PostedAtUtc = occurredUtc;

        run.Status = (byte)PayrollRunStatus.Posted;
        run.JournalEntryId = journal.Id;
        run.WorkflowApprovalId = resolvedWorkflowApprovalId;
        run.PostedByUserId = actor.UserId;
        run.PostedAtUtc = actor.OccurredAtUtc;

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypePostRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        // PDPL-compliant redacted audit payload: surrogate IDs, run number, status, and aggregate totals only.
        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_POSTED",
            TargetTypePayrollRun,
            run.Id,
            reason: null,
            before: new
            {
                run.Id,
                run.RunNo,
                Status = currentStatus.ToString()
            },
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Posted.ToString(),
                JournalEntryId = journal.Id,
                run.WorkflowApprovalId,
                run.EmployeeCount,
                TotalDebit = totals.Debit,
                TotalCredit = totals.Credit
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
        PayrollActor actor,
        long payrollRunId,
        ReversePayrollRunCommand command,
        CancellationToken cancellationToken)
    {
        var normalizedReason = command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseRun}|{actor.CompanyId}|{payrollRunId}|{command.ReversalPostingDate:yyyy-MM-dd}|{normalizedReason}|{Convert.ToBase64String(command.ExpectedRowVersion)}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            var replayCheck = ValidateIdempotentReplay<PayrollRunDetailSnapshot>(
                existingCommand,
                CommandTypeReverseRun,
                requestHash);
            if (replayCheck is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayCheck;
            }

            var replayRun = await LoadRunDetailAsync(
                context,
                actor.CompanyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return replayRun is null
                ? NotFound<PayrollRunDetailSnapshot>()
                : Success(replayRun);
        }

        var run = await context.PayrollRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[PayrollRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {payrollRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<PayrollRunDetailSnapshot>();
        }

        if (!run.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<PayrollRunDetailSnapshot>();
        }

        if (run.Status != (byte)PayrollRunStatus.Posted ||
            !run.JournalEntryId.HasValue ||
            run.ReversalJournalEntryId.HasValue)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<PayrollRunDetailSnapshot>(
                PayrollIssueCodes.Conflict,
                $"Payroll run '{run.RunNo}' cannot be reversed from status '{(PayrollRunStatus)run.Status}'.");
        }

        var reversalPeriod = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p =>
                p.CompanyId == actor.CompanyId &&
                p.StartDate <= command.ReversalPostingDate &&
                p.EndDate >= command.ReversalPostingDate)
            .SingleOrDefaultAsync(cancellationToken);
        if (reversalPeriod is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<PayrollRunDetailSnapshot>(
                new PayrollIssue(PayrollIssueCodes.ValidationFailed, "No accounting period covers the requested reversal posting date."));
        }

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context: context,
            companyId: actor.CompanyId,
            journalId: run.JournalEntryId.Value,
            userId: actor.UserId,
            occurredAtUtc: actor.OccurredAtUtc.UtcDateTime,
            postingDate: command.ReversalPostingDate,
            fiscalYearId: reversalPeriod.FiscalYearId,
            accountingPeriodId: reversalPeriod.Id,
            reason: normalizedReason,
            faultInjector: _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.PayrollRun,
            requiredSourceJournalNo: run.RunNo,
            requiredSourceAmount: null,
            rejectPayrollLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
            reversalResult.Write is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            var issue = reversalResult.Issue is not null
                ? new PayrollIssue(reversalResult.Issue.Code, reversalResult.Issue.Message)
                : new PayrollIssue(PayrollIssueCodes.Conflict, "Failed to reverse payroll journal entry.");

            return reversalResult.Status switch
            {
                FinancialReversalPersistenceStatus.PeriodLocked =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.PeriodLocked, null, [issue]),
                FinancialReversalPersistenceStatus.NotFound =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.NotFound, null, [issue]),
                FinancialReversalPersistenceStatus.ValidationFailed =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.ValidationFailed, null, [issue]),
                _ =>
                    new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.Conflict, null, [issue])
            };
        }

        run.Status = (byte)PayrollRunStatus.Reversed;
        run.ReversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
        run.ReversalReason = normalizedReason;
        run.ReversedByUserId = actor.UserId;
        run.ReversedAtUtc = actor.OccurredAtUtc;

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeReverseRun,
            TargetTypePayrollRun,
            run.Id,
            requestHash,
            actor.UserId,
            actor.OccurredAtUtc);

        AddAuditEvent(
            context,
            actor,
            "PAYROLL_RUN_REVERSED",
            TargetTypePayrollRun,
            run.Id,
            reason: normalizedReason,
            before: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Posted.ToString(),
                run.JournalEntryId
            },
            after: new
            {
                run.Id,
                run.RunNo,
                Status = PayrollRunStatus.Reversed.ToString(),
                run.JournalEntryId,
                run.ReversalJournalEntryId
            },
            requestHash);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var detail = await LoadRunDetailAsync(context, actor.CompanyId, run.Id, cancellationToken);
        return detail is null
            ? NotFound<PayrollRunDetailSnapshot>()
            : Success(detail);
    }

    public async Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var run = await context.PayrollRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == payrollRunId,
                cancellationToken);
        if (run is null)
        {
            return NotFound<PayrollLiabilityReconciliationSnapshot>();
        }

        var liabilityBucketsSpec = new (string Name, long AccountId, decimal Amount)[]
        {
            ("NetPayrollPayable", run.NetPayrollPayableAccountId, PayrollRules.RoundCurrency(run.TotalNetPay)),
            ("SscPayable", run.SscPayableAccountId, PayrollRules.RoundCurrency(run.TotalEmployeeSsc + run.TotalEmployerSsc)),
            ("IncomeTaxPayable", run.IncomeTaxPayableAccountId, PayrollRules.RoundCurrency(run.TotalIncomeTax)),
            ("OtherDeductionsPayable", run.OtherDeductionsPayableAccountId, PayrollRules.RoundCurrency(run.TotalOtherDeductions))
        };

        var glCreditsByAccount = new Dictionary<long, decimal>();
        if (run.JournalEntryId.HasValue)
        {
            var liabilityAccountIds = liabilityBucketsSpec.Select(b => b.AccountId).Distinct().ToArray();
            var glLines = await context.JournalEntryLines
                .AsNoTracking()
                .Where(l =>
                    l.CompanyId == companyId &&
                    l.JournalEntryId == run.JournalEntryId.Value &&
                    liabilityAccountIds.Contains(l.AccountId))
                .ToArrayAsync(cancellationToken);

            foreach (var group in glLines.GroupBy(l => l.AccountId))
            {
                glCreditsByAccount[group.Key] = PayrollRules.RoundCurrency(group.Sum(l => l.Credit - l.Debit));
            }
        }

        // Group subledger totals by account in case two buckets share a payable account, while also reporting each bucket.
        var remainingGlByAccount = new Dictionary<long, decimal>(glCreditsByAccount);
        var buckets = new List<PayrollLiabilityBucketSnapshot>(liabilityBucketsSpec.Length);

        foreach (var spec in liabilityBucketsSpec)
        {
            var availableGl = remainingGlByAccount.GetValueOrDefault(spec.AccountId, 0m);
            var matchedGl = spec.Amount > 0m ? Math.Min(spec.Amount, availableGl) : 0m;
            if (remainingGlByAccount.ContainsKey(spec.AccountId))
            {
                remainingGlByAccount[spec.AccountId] = PayrollRules.RoundCurrency(availableGl - matchedGl);
            }

            var diff = PayrollRules.RoundCurrency(spec.Amount - matchedGl);
            buckets.Add(new PayrollLiabilityBucketSnapshot(
                spec.Name,
                spec.AccountId,
                spec.Amount,
                matchedGl,
                diff));
        }

        var totalSubledger = PayrollRules.RoundCurrency(liabilityBucketsSpec.Sum(b => b.Amount));
        var totalPostedGl = PayrollRules.RoundCurrency(glCreditsByAccount.Values.Sum());
        var totalDiff = PayrollRules.RoundCurrency(totalSubledger - totalPostedGl);
        var isReconciled = run.JournalEntryId.HasValue &&
            totalDiff == 0m &&
            buckets.All(b => b.Difference == 0m);

        var snapshot = new PayrollLiabilityReconciliationSnapshot(
            PayrollRunId: run.Id,
            RunNo: run.RunNo,
            Status: (PayrollRunStatus)run.Status,
            JournalEntryId: run.JournalEntryId,
            TotalSubledgerLiability: totalSubledger,
            TotalPostedGlCredit: totalPostedGl,
            TotalDifference: totalDiff,
            IsReconciled: isReconciled,
            Buckets: buckets);

        return Success(snapshot);
    }

    public async Task<PayrollPayslipSnapshot?> GetPayslipAsync(
        long companyId,
        long payrollRunId,
        long employeeId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var data = await (
            from run in context.PayrollRuns.AsNoTracking()
            join line in context.PayrollRunLines.AsNoTracking()
                on new { run.CompanyId, PayrollRunId = run.Id }
                equals new { line.CompanyId, line.PayrollRunId }
            join emp in context.PayrollEmployees.AsNoTracking()
                on new { line.CompanyId, Id = line.EmployeeId }
                equals new { emp.CompanyId, emp.Id }
            where
                run.CompanyId == companyId &&
                run.Id == payrollRunId &&
                line.EmployeeId == employeeId
            select new { run, line, emp })
            .SingleOrDefaultAsync(cancellationToken);

        if (data is null)
        {
            return null;
        }

        return new PayrollPayslipSnapshot(
            PayrollRunId: data.run.Id,
            RunNo: data.run.RunNo,
            PayDate: data.run.PayDate,
            CurrencyCode: data.run.CurrencyCode,
            RunStatus: (PayrollRunStatus)data.run.Status,
            EmployeeId: data.emp.Id,
            EmployeeCode: data.emp.EmployeeCode,
            EmployeeFullNameEn: data.emp.FullNameEn,
            EmployeeFullNameAr: data.emp.FullNameAr,
            NationalIdMasked: data.emp.NationalIdMasked,
            IbanMasked: data.emp.IbanMasked,
            BankName: data.emp.BankName,
            BaseSalary: data.line.BaseSalary,
            HousingAllowance: data.line.HousingAllowance,
            TransportAllowance: data.line.TransportAllowance,
            OtherFixedAllowance: data.line.OtherFixedAllowance,
            GrossSalary: data.line.GrossSalary,
            InsurableSalary: data.line.InsurableSalary,
            EmployeeSscAmount: data.line.EmployeeSscAmount,
            EmployerSscAmount: data.line.EmployerSscAmount,
            AnnualizedTaxableIncome: data.line.AnnualizedTaxableIncome,
            IncomeTaxAmount: data.line.IncomeTaxAmount,
            OtherDeductionsAmount: data.line.OtherDeductionsAmount,
            NetPay: data.line.NetPay);
    }

    private static async Task<PayrollRunDetailSnapshot?> LoadRunDetailAsync(
        LedgerFlowDbContext context,
        long companyId,
        long payrollRunId,
        CancellationToken cancellationToken)
    {
        var run = await context.PayrollRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == payrollRunId,
                cancellationToken);
        if (run is null)
        {
            return null;
        }

        var lines = await (
            from line in context.PayrollRunLines.AsNoTracking()
            join emp in context.PayrollEmployees.AsNoTracking()
                on new { line.CompanyId, Id = line.EmployeeId }
                equals new { emp.CompanyId, emp.Id }
            where line.CompanyId == companyId && line.PayrollRunId == run.Id
            orderby emp.EmployeeCode, line.Id
            select new PayrollRunLineSnapshot(
                line.Id,
                line.PayrollRunId,
                line.EmployeeId,
                emp.EmployeeCode,
                emp.FullNameEn,
                emp.FullNameAr,
                line.ExpenseAccountId,
                ToDimensionAssignment(line.BranchId, line.DepartmentId, line.CostCenterId, line.ProjectId, line.ProfitCenterId),
                line.BaseSalary,
                line.HousingAllowance,
                line.TransportAllowance,
                line.OtherFixedAllowance,
                line.GrossSalary,
                line.InsurableSalary,
                line.EmployeeSscAmount,
                line.EmployerSscAmount,
                line.AnnualizedTaxableIncome,
                line.IncomeTaxAmount,
                line.OtherDeductionsAmount,
                line.NetPay))
            .ToArrayAsync(cancellationToken);

        return new PayrollRunDetailSnapshot(MapRunSummary(run), lines);
    }
}
