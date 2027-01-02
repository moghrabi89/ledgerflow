using System.Globalization;
using LedgerFlow.Application.Journals;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FinancialCommands;

internal enum FinancialReversalPersistenceStatus
{
    Success = 0,
    NotFound = 1,
    LifecycleConflict = 2,
    ValidationFailed = 3,
    PeriodLocked = 4
}

internal sealed record FinancialReversalPersistenceIssue(
    string Code,
    string Message);

internal sealed record FinancialReversalWrite(
    JournalEntry OriginalJournal,
    JournalEntry ReversalJournal,
    JournalEntryLine[] ReversalLines,
    decimal TotalDebit,
    decimal TotalCredit);

internal sealed record FinancialReversalPersistenceResult(
    FinancialReversalPersistenceStatus Status,
    FinancialReversalWrite? Write,
    FinancialReversalPersistenceIssue? Issue);

internal static class FinancialReversalPersistence
{
    public static async Task<FinancialReversalPersistenceResult> CreateAsync(
        LedgerFlowDbContext context,
        long companyId,
        long journalId,
        long userId,
        DateTime occurredAtUtc,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        IFinancialTransactionFaultInjector faultInjector,
        bool rejectVoucherLinkedSource,
        bool rejectFxRevaluationLinkedSource,
        JournalType? requiredSourceType,
        string? requiredSourceJournalNo,
        decimal? requiredSourceAmount,
        bool rejectTreasuryLinkedSource = true,
        bool rejectInventoryLinkedSource = true,
        bool rejectFixedAssetLinkedSource = true,
        bool rejectYearEndCloseLinkedSource = true,
        bool rejectPayrollLinkedSource = true,
        bool rejectWithholdingAndCorporateTaxLinkedSource = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(faultInjector);

        var original = await context.JournalEntries
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[JournalEntry] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {journalId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (original is null)
        {
            return Failure(
                FinancialReversalPersistenceStatus.NotFound,
                JournalIssueCodes.ResourceNotFound,
                "The Journal was not found in the authenticated company.");
        }

        if ((JournalStatus)original.Status != JournalStatus.Posted)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalNotPosted,
                "Only a Posted Journal may be reversed.");
        }

        if ((JournalType)original.JournalType == JournalType.Reversal ||
            original.ReversalOfJournalEntryId is not null)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "A reversal Journal cannot be reversed again in V1.");
        }

        if (rejectVoucherLinkedSource &&
            await context.Vouchers
                .AsNoTracking()
                .AnyAsync(
                    voucher =>
                        voucher.CompanyId == companyId &&
                        voucher.JournalEntryId == journalId,
                    cancellationToken))
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.VoucherLinkedJournalRequiresVoucherReversal,
                "A Voucher-generated Journal must be reversed through its Voucher workflow.");
        }

        if (rejectFxRevaluationLinkedSource &&
            await context.FxRevaluationRuns
                .AsNoTracking()
                .AnyAsync(
                    run =>
                        run.CompanyId == companyId &&
                        run.JournalEntryId == journalId,
                    cancellationToken))
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "An FX revaluation Journal must be reversed through its FX revaluation workflow.");
        }

        if ((JournalType)original.JournalType == JournalType.TaxDocument &&
            requiredSourceType != JournalType.TaxDocument)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "A tax document Journal must be reversed through its tax document workflow.");
        }

        if (rejectTreasuryLinkedSource &&
            original.JournalType is (byte)JournalType.TreasuryTransfer
                or (byte)JournalType.TreasuryAdjustment
                or (byte)JournalType.ChequeClearing)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalTreasuryLinked,
                "Treasury-generated journals must be reversed through their owning Treasury workflow.");
        }

        if (rejectInventoryLinkedSource &&
            original.JournalType is (byte)JournalType.InventoryReceipt
                or (byte)JournalType.InventoryIssue
                or (byte)JournalType.InventoryTransfer
                or (byte)JournalType.InventoryAdjustment)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalInventoryLinked,
                "Inventory-generated journals must be reversed through their owning Inventory workflow.");
        }

        if (rejectFixedAssetLinkedSource &&
            original.JournalType is (byte)JournalType.FixedAssetCapitalization
                or (byte)JournalType.FixedAssetDepreciation
                or (byte)JournalType.FixedAssetDisposal
                or (byte)JournalType.FixedAssetAdjustment)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalFixedAssetLinked,
                "Fixed asset-generated journals must be reversed through their owning Fixed Assets workflow.");
        }

        if (rejectYearEndCloseLinkedSource &&
            original.JournalType == (byte)JournalType.YearEndClose)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.YearEndCloseReversalRequired,
                "Year-end closing journals must be reversed through the governed Year-End Close reversal workflow.");
        }

        if (rejectPayrollLinkedSource &&
            original.JournalType == (byte)JournalType.PayrollRun)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalPayrollLinked,
                "Payroll-generated journals must be reversed through the governed Payroll reversal workflow.");
        }

        if (rejectWithholdingAndCorporateTaxLinkedSource &&
            await context.WithholdingTaxTransactions
                .AsNoTracking()
                .AnyAsync(
                    wht =>
                        wht.CompanyId == companyId &&
                        wht.JournalEntryId == journalId,
                    cancellationToken))
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "A withholding tax Journal must be reversed through its withholding tax workflow.");
        }

        if (rejectWithholdingAndCorporateTaxLinkedSource &&
            await context.CorporateTaxProvisions
                .AsNoTracking()
                .AnyAsync(
                    provision =>
                        provision.CompanyId == companyId &&
                        provision.JournalEntryId == journalId,
                    cancellationToken))
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "A corporate income tax provision Journal must be reversed through its corporate tax workflow.");
        }

        var hasActiveBankReconciliationMatch = await (
            from match in context.BankReconciliationMatches.AsNoTracking()
            join line in context.JournalEntryLines.AsNoTracking()
                on new { match.CompanyId, Id = match.JournalEntryLineId }
                equals new { line.CompanyId, line.Id }
            join reconciliation in context.BankReconciliations.AsNoTracking()
                on new { match.CompanyId, Id = match.BankReconciliationId }
                equals new { reconciliation.CompanyId, reconciliation.Id }
            where
                match.CompanyId == companyId &&
                line.JournalEntryId == journalId &&
                reconciliation.Status != (int)BankReconciliationStatus.Reversed
            select match.Id)
            .AnyAsync(cancellationToken);
        if (hasActiveBankReconciliationMatch)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalBankReconciled,
                "Cannot reverse a journal or voucher that is matched in an active or finalized bank reconciliation.");
        }

        if (requiredSourceType is { } expectedType &&
            (JournalType)original.JournalType != expectedType)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "The linked source Journal type does not match the Voucher workflow.");
        }

        if (requiredSourceJournalNo is not null &&
            !string.Equals(original.JournalNo, requiredSourceJournalNo, StringComparison.Ordinal))
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "The linked source Journal number does not match the Voucher number.");
        }

        if (requiredSourceAmount is { } expectedAmount &&
            (original.TotalDebit != expectedAmount || original.TotalCredit != expectedAmount))
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "The linked source Journal total does not match the Voucher amount.");
        }

        var existingReversal = await context.JournalEntries
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[JournalEntry] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [ReversalOfJournalEntryId] = {journalId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (existingReversal is not null)
        {
            return Failure(
                FinancialReversalPersistenceStatus.LifecycleConflict,
                JournalIssueCodes.JournalAlreadyReversed,
                "The Journal already has a committed reversal.");
        }

        var fiscalYear = await context.FiscalYears
            .SingleOrDefaultAsync(
                year => year.CompanyId == companyId && year.Id == fiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {accountingPeriodId}
                   AND [FiscalYearId] = {fiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null || period is null)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.PeriodNotFound,
                "Reversal posting period was not found in the authenticated company.");
        }

        var isGovernedYearEndCloseReversal =
            !rejectYearEndCloseLinkedSource &&
            original.JournalType == (byte)JournalType.YearEndClose;

        if ((!isGovernedYearEndCloseReversal && (fiscalYear.Status != 0 || fiscalYear.ClosedAtUtc.HasValue)) ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate ||
            postingDate < period.StartDate ||
            postingDate > period.EndDate)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.PostingDateOutsidePeriod,
                "Reversal posting date does not resolve to the selected fiscal period.");
        }

        if (postingDate < original.PostingDate)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.ValidationFailed,
                "Reversal posting date cannot precede the original journal entry posting date.");
        }

        if (!isGovernedYearEndCloseReversal &&
            period.Status != (byte)AccountingPeriodStatus.Open)
        {
            return Failure(
                FinancialReversalPersistenceStatus.PeriodLocked,
                JournalIssueCodes.PeriodLocked,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? "Reversal posting period is soft-closed."
                    : "Reversal posting period is locked.");
        }

        var originalLines = await context.JournalEntryLines
            .AsNoTracking()
            .Where(line => line.CompanyId == companyId && line.JournalEntryId == journalId)
            .OrderBy(line => line.LineNo)
            .ThenBy(line => line.Id)
            .ToArrayAsync(cancellationToken);
        if (originalLines.Length < 2)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.JournalTooFewLines,
                "A Posted Journal must contain at least two lines before it can be reversed.");
        }

        var originalDebit = originalLines.Sum(line => line.Debit);
        var originalCredit = originalLines.Sum(line => line.Credit);
        if (originalDebit != original.TotalDebit ||
            originalCredit != original.TotalCredit ||
            originalDebit != originalCredit)
        {
            return Failure(
                FinancialReversalPersistenceStatus.ValidationFailed,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "The Posted Journal line totals are inconsistent with its immutable header.");
        }

        await faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var reversalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.Reversal,
            "RX",
            cancellationToken);

        await faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var totalDebit = originalCredit;
        var totalCredit = originalDebit;
        var reversal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = reversalNo,
            JournalType = (byte)JournalType.Reversal,
            DocumentDate = postingDate,
            PostingDate = postingDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = accountingPeriodId,
            ReferenceNo = original.JournalNo,
            Description = $"Reversal of {original.JournalNo ?? original.Id.ToString(CultureInfo.InvariantCulture)}",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedByUserId = null,
            PostedAtUtc = null,
            ReversalOfJournalEntryId = original.Id,
            ReversalReason = reason
        };
        context.JournalEntries.Add(reversal);
        await context.SaveChangesAsync(cancellationToken);

        var reversalLines = originalLines
            .Select(line => new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = reversal.Id,
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                PartyId = line.PartyId,
                CostCenterId = line.CostCenterId,
                DepartmentId = line.DepartmentId,
                BranchId = line.BranchId,
                ProjectId = line.ProjectId,
                ProfitCenterId = line.ProfitCenterId,
                SourceVoucherLineId = null,
                Debit = line.Credit,
                Credit = line.Debit,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredAtUtc
            })
            .ToArray();
        context.JournalEntryLines.AddRange(reversalLines);
        await context.SaveChangesAsync(cancellationToken);

        reversal.Status = (byte)JournalStatus.Posted;
        reversal.TotalDebit = totalDebit;
        reversal.TotalCredit = totalCredit;
        reversal.PostedByUserId = userId;
        reversal.PostedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        return new FinancialReversalPersistenceResult(
            FinancialReversalPersistenceStatus.Success,
            new FinancialReversalWrite(
                original,
                reversal,
                reversalLines,
                totalDebit,
                totalCredit),
            null);
    }

    private static FinancialReversalPersistenceResult Failure(
        FinancialReversalPersistenceStatus status,
        string code,
        string message) =>
        new(status, null, new FinancialReversalPersistenceIssue(code, message));
}
