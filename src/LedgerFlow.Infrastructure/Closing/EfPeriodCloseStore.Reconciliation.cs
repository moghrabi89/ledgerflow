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

        var openingBalanceType = (byte)JournalType.OpeningBalance;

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

        var openingBalanceNet = receivableAccountIds.Length == 0
            ? 0m
            : (await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      receivableAccountIds.Contains(line.AccountId) &&
                      line.PartyId != null &&
                      entry.JournalType == openingBalanceType &&
                      entry.PostingDate <= asOfDate &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus)
                select new
                {
                    entry.Id,
                    Net = line.Debit - line.Credit
                })
                .ToArrayAsync(cancellationToken))
                .Where(item => !reversed.Contains(item.Id))
                .Sum(item => item.Net);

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

        var subledgerNet = openTargets - unappliedReceipts - unappliedCredits + openingBalanceNet;
        var variance = CurrencyRules.RoundMonetary(Math.Abs(glBalance - subledgerNet), currencyScale);

        var openingNote = openingBalanceNet != 0m
            ? $" (includes {openingBalanceNet} party-attributed opening balance)"
            : string.Empty;
        var summary = variance == 0m
            ? $"AR subledger ({subledgerNet}){openingNote} reconciles to GL control ({glBalance})."
            : $"AR subledger ({subledgerNet}){openingNote} differs from GL control ({glBalance}) by {variance}.";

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

        var openingBalanceType = (byte)JournalType.OpeningBalance;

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

        var openingBalanceNet = payableAccountIds.Length == 0
            ? 0m
            : (await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      payableAccountIds.Contains(line.AccountId) &&
                      line.PartyId != null &&
                      entry.JournalType == openingBalanceType &&
                      entry.PostingDate <= asOfDate &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus)
                select new
                {
                    entry.Id,
                    Net = line.Credit - line.Debit
                })
                .ToArrayAsync(cancellationToken))
                .Where(item => !reversed.Contains(item.Id))
                .Sum(item => item.Net);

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

        var subledgerNet = openTargets - unappliedPayments - unappliedCredits + openingBalanceNet;
        var variance = CurrencyRules.RoundMonetary(Math.Abs(glBalance - subledgerNet), currencyScale);

        var openingNote = openingBalanceNet != 0m
            ? $" (includes {openingBalanceNet} party-attributed opening balance)"
            : string.Empty;
        var summary = variance == 0m
            ? $"AP subledger ({subledgerNet}){openingNote} reconciles to GL control ({glBalance})."
            : $"AP subledger ({subledgerNet}){openingNote} differs from GL control ({glBalance}) by {variance}.";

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
}
