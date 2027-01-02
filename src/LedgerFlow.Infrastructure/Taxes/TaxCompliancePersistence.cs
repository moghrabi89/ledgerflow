using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Taxes;

internal sealed record TaxPostingControlResult(
    TaxDocumentOperationStatus Status,
    TaxDocumentIssue? Issue);

internal static class TaxCompliancePersistence
{
    public static async Task<TaxPostingControlResult> EvaluatePostingControlsAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        DateTime operationAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var activationRecord = await context.TaxRegimeActivations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[TaxRegimeActivation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        var gate = TaxActivationRules.Evaluate(
            activationRecord is null ? null : ToActivationDefinition(activationRecord),
            DateOnly.FromDateTime(operationAtUtc));
        if (gate != TaxActivationGateStatus.Allowed)
        {
            return new TaxPostingControlResult(
                TaxDocumentOperationStatus.ValidationFailed,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.TaxActivationRequired,
                    gate switch
                    {
                        TaxActivationGateStatus.NotConfigured =>
                            "Tax posting is not activated for the company: no verified tax authority activation is recorded.",
                        TaxActivationGateStatus.Inactive =>
                            "Tax posting is deactivated for the company.",
                        TaxActivationGateStatus.AuthorityNotYetVerified =>
                            "Tax posting is blocked: the tax authority verification is not yet effective.",
                        TaxActivationGateStatus.AuthorityExpired =>
                            "Tax posting is blocked: the tax authority verification and professional review have expired.",
                        _ => "Tax posting is blocked by the tax activation gate."
                    }));
        }

        var periods = (await context.TaxPeriods
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[TaxPeriod] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {companyId}
                       AND [StartDate] <= {postingDate}
                       AND [EndDate] >= {postingDate}
                     """)
                .AsNoTracking()
                .ToArrayAsync(cancellationToken))
            .Select(ToPeriodDefinition)
            .ToArray();
        var resolution = TaxPeriodRules.ResolveForPosting(postingDate, periods);

        return resolution.Status switch
        {
            TaxPeriodResolutionStatus.Open => new TaxPostingControlResult(TaxDocumentOperationStatus.Success, null),
            TaxPeriodResolutionStatus.Locked => new TaxPostingControlResult(
                TaxDocumentOperationStatus.PeriodLocked,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.TaxPeriodNotOpen,
                    "The tax period of the posting date is closed or filed.")),
            _ => new TaxPostingControlResult(
                TaxDocumentOperationStatus.ValidationFailed,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.TaxPeriodNotOpen,
                    "The posting date must resolve to exactly one open tax period."))
        };
    }

    public static async Task<TaxReconciliationReport> ReconcileAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var postedStatus = (byte)JournalStatus.Posted;
        var taxAccountIds = await context.TaxCodes
            .AsNoTracking()
            .Where(code => code.CompanyId == companyId && code.TaxAccountId != null)
            .Select(code => code.TaxAccountId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var factRows = await (
                from fact in context.JournalLineTaxFacts.AsNoTracking()
                join line in context.JournalEntryLines.AsNoTracking()
                    on new { fact.CompanyId, Id = fact.JournalEntryLineId } equals new { line.CompanyId, line.Id }
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId } equals new { journal.CompanyId, journal.Id }
                join code in context.TaxCodes.AsNoTracking()
                    on new { fact.CompanyId, Id = fact.TaxCodeId } equals new { code.CompanyId, code.Id }
                where fact.CompanyId == companyId &&
                      code.TaxAccountId != null &&
                      journal.Status == postedStatus &&
                      journal.PostingDate >= fromDate &&
                      journal.PostingDate <= toDate
                select new
                {
                    TaxAccountId = code.TaxAccountId!.Value,
                    code.Direction,
                    fact.AdjustmentKind,
                    IsReversal = fact.ReversalOfTaxFactId != null,
                    fact.TaxAmount,
                    fact.RecoverableTaxAmount
                })
            .ToArrayAsync(cancellationToken);

        var paymentJournalType = (byte)JournalType.Payment;
        var receiptJournalType = (byte)JournalType.Receipt;

        var activityRows = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId } equals new { journal.CompanyId, journal.Id }
                where line.CompanyId == companyId &&
                      taxAccountIds.Contains(line.AccountId) &&
                      journal.Status == postedStatus &&
                      journal.JournalType != paymentJournalType &&
                      journal.JournalType != receiptJournalType &&
                      journal.PostingDate >= fromDate &&
                      journal.PostingDate <= toDate
                group line by line.AccountId into accountLines
                select new
                {
                    AccountId = accountLines.Key,
                    Debit = accountLines.Sum(item => item.Debit),
                    Credit = accountLines.Sum(item => item.Credit)
                })
            .ToArrayAsync(cancellationToken);

        var result = TaxReconciliation.Reconcile(
            fromDate,
            toDate,
            taxAccountIds,
            factRows
                .Select(row =>
                {
                    var sign = TaxSubledger.EffectSign((TaxAdjustmentKind)row.AdjustmentKind, row.IsReversal);
                    return new TaxLedgerExpectation(
                        row.TaxAccountId,
                        (TaxFlowDirection)row.Direction,
                        sign * row.TaxAmount,
                        sign * row.RecoverableTaxAmount);
                })
                .ToArray(),
            activityRows
                .Select(row => new TaxAccountActivity(row.AccountId, row.Debit, row.Credit))
                .ToArray());

        var accountIds = result.Lines.Select(line => line.AccountId).ToArray();
        var accountCodes = await context.Accounts
            .AsNoTracking()
            .Where(account => account.CompanyId == companyId && accountIds.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, account => account.Code, cancellationToken);

        return new TaxReconciliationReport(
            result.FromDate,
            result.ToDate,
            result.IsBalanced,
            result.Lines
                .Select(line => new TaxReconciliationAccount(
                    line.AccountId,
                    accountCodes.GetValueOrDefault(line.AccountId) ?? string.Empty,
                    line.ExpectedNetDebit,
                    line.LedgerNetDebit,
                    line.Difference,
                    line.IsBalanced))
                .ToArray());
    }

    public static TaxActivationDefinition ToActivationDefinition(TaxRegimeActivationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new TaxActivationDefinition(
            record.IsActive,
            record.AuthorityReference,
            record.AuthorityVerifiedOn,
            record.ProfessionalReviewReference,
            record.ReviewValidUntil);
    }

    public static TaxPeriodDefinition ToPeriodDefinition(TaxPeriodRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new TaxPeriodDefinition(
            record.Id,
            record.StartDate,
            record.EndDate,
            (TaxPeriodStatus)record.Status);
    }
}
