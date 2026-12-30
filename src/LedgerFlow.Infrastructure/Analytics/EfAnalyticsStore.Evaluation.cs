using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Analytics;

public sealed partial class EfAnalyticsStore
{
    public async Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
        long companyId,
        AnalyticsScorecardQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();
        return await ComputeScorecardInternalAsync(context, companyId, query, generatedAtUtc, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
        long companyId,
        AnalyticsTrendQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();
        return await ComputeMultiPeriodTrendInternalAsync(context, companyId, query, generatedAtUtc, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
        long companyId,
        AnalyticsDimensionalBreakdownQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken);
        if (company is null)
        {
            return NotFound<AnalyticsDimensionalBreakdownSnapshot>();
        }

        var fiscalYear = await ResolveFiscalYearAsync(context, companyId, query.FiscalYearId, query.ToDate, cancellationToken);
        if (fiscalYear is null)
        {
            return ValidationFailed<AnalyticsDimensionalBreakdownSnapshot>(
                AnalyticsIssueCodes.InvalidFiscalYear,
                "A matching fiscal year could not be resolved for the dimensional breakdown.");
        }

        var fromDate = query.FromDate ?? fiscalYear.StartDate;
        var toDate = query.ToDate ?? fiscalYear.EndDate;
        var scale = company.CurrencyScale;

        var yecIds = await LoadYearEndCloseJournalIdsAsync(context, companyId, cancellationToken);
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var revenueClass = (byte)AccountClass.Revenue;
        var expenseClass = (byte)AccountClass.Expense;

        var rawLines = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate >= fromDate &&
                  entry.PostingDate <= toDate &&
                  (account.AccountClass == revenueClass || account.AccountClass == expenseClass)
            select new
            {
                entry.JournalType,
                entry.ReversalOfJournalEntryId,
                account.AccountClass,
                line.Debit,
                line.Credit,
                line.CostCenterId,
                line.DepartmentId,
                line.BranchId,
                line.ProjectId,
                line.ProfitCenterId
            })
            .ToArrayAsync(cancellationToken);

        var flowLines = rawLines
            .Where(r => !IsYearEndCloseOrReversal(r.JournalType, r.ReversalOfJournalEntryId, yecIds))
            .ToArray();

        var dimensionLookup = await LoadDimensionLookupAsync(context, companyId, query.DimensionType, cancellationToken);

        var grouped = new Dictionary<long, (decimal Revenue, decimal Expenses)>();
        decimal unassignedRevenue = 0m;
        decimal unassignedExpenses = 0m;

        foreach (var line in flowLines)
        {
            var dimId = query.DimensionType switch
            {
                OrganizationalDimensionType.CostCenter => line.CostCenterId,
                OrganizationalDimensionType.Department => line.DepartmentId,
                OrganizationalDimensionType.Branch => line.BranchId,
                OrganizationalDimensionType.Project => line.ProjectId,
                OrganizationalDimensionType.ProfitCenter => line.ProfitCenterId,
                _ => null
            };

            var rev = line.AccountClass == revenueClass ? line.Credit - line.Debit : 0m;
            var exp = line.AccountClass == expenseClass ? line.Debit - line.Credit : 0m;

            if (dimId.HasValue)
            {
                grouped.TryGetValue(dimId.Value, out var current);
                grouped[dimId.Value] = (current.Revenue + rev, current.Expenses + exp);
            }
            else
            {
                unassignedRevenue += rev;
                unassignedExpenses += exp;
            }
        }

        var totalRevenue = CurrencyRules.RoundMonetary(
            grouped.Values.Sum(v => v.Revenue) + unassignedRevenue,
            scale);
        var totalExpenses = CurrencyRules.RoundMonetary(
            grouped.Values.Sum(v => v.Expenses) + unassignedExpenses,
            scale);
        var totalNetContribution = CurrencyRules.RoundMonetary(totalRevenue - totalExpenses, scale);

        var slices = new List<AnalyticsDimensionalSliceRow>();
        foreach (var kvp in grouped.OrderBy(k => k.Key))
        {
            dimensionLookup.TryGetValue(kvp.Key, out var meta);
            var rev = CurrencyRules.RoundMonetary(kvp.Value.Revenue, scale);
            var exp = CurrencyRules.RoundMonetary(kvp.Value.Expenses, scale);
            var net = CurrencyRules.RoundMonetary(rev - exp, scale);

            slices.Add(new AnalyticsDimensionalSliceRow(
                DimensionId: kvp.Key,
                DimensionCode: meta?.Code ?? $"DIM-{kvp.Key.ToString(CultureInfo.InvariantCulture)}",
                DimensionNameEn: meta?.NameEn ?? $"Dimension {kvp.Key.ToString(CultureInfo.InvariantCulture)}",
                DimensionNameAr: meta?.NameAr,
                IsUnassigned: false,
                Revenue: rev,
                Expenses: exp,
                NetContribution: net,
                ShareOfRevenuePct: ComputeSharePct(rev, totalRevenue),
                ShareOfExpensesPct: ComputeSharePct(exp, totalExpenses)));
        }

        slices = slices
            .OrderBy(s => s.DimensionCode, StringComparer.Ordinal)
            .ThenBy(s => s.DimensionId)
            .ToList();

        var roundedUnassignedRev = CurrencyRules.RoundMonetary(unassignedRevenue, scale);
        var roundedUnassignedExp = CurrencyRules.RoundMonetary(unassignedExpenses, scale);
        if (roundedUnassignedRev != 0m || roundedUnassignedExp != 0m || slices.Count == 0)
        {
            slices.Add(new AnalyticsDimensionalSliceRow(
                DimensionId: null,
                DimensionCode: "UNASSIGNED",
                DimensionNameEn: "Unassigned",
                DimensionNameAr: "غير مخصص",
                IsUnassigned: true,
                Revenue: roundedUnassignedRev,
                Expenses: roundedUnassignedExp,
                NetContribution: CurrencyRules.RoundMonetary(roundedUnassignedRev - roundedUnassignedExp, scale),
                ShareOfRevenuePct: ComputeSharePct(roundedUnassignedRev, totalRevenue),
                ShareOfExpensesPct: ComputeSharePct(roundedUnassignedExp, totalExpenses)));
        }

        return Success(new AnalyticsDimensionalBreakdownSnapshot(
            CompanyId: companyId,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            DimensionType: query.DimensionType,
            FromDate: fromDate,
            ToDate: toDate,
            BaseCurrencyCode: company.BaseCurrencyCode,
            CurrencyScale: scale,
            IsDimensionalSubset: true,
            IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
            DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
            DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
            GeneratedAtUtc: generatedAtUtc,
            TotalRevenue: totalRevenue,
            TotalExpenses: totalExpenses,
            TotalNetContribution: totalNetContribution,
            Slices: slices));
    }

    private static async Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> ComputeScorecardInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        AnalyticsScorecardQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken);
        if (company is null)
        {
            return NotFound<AnalyticsKpiScorecardSnapshot>();
        }

        AccountingPeriod? period = null;
        if (query.AccountingPeriodId.HasValue)
        {
            period = await context.AccountingPeriods
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    p => p.CompanyId == companyId && p.Id == query.AccountingPeriodId.Value,
                    cancellationToken);
            if (period is null)
            {
                return ValidationFailed<AnalyticsKpiScorecardSnapshot>(
                    AnalyticsIssueCodes.InvalidPeriod,
                    "Specified AccountingPeriodId does not exist for this company.");
            }
        }

        var resolvedFiscalYearId = query.FiscalYearId ?? period?.FiscalYearId;
        var fiscalYear = await ResolveFiscalYearAsync(context, companyId, resolvedFiscalYearId, query.AsOfDate, cancellationToken);
        if (fiscalYear is null)
        {
            return ValidationFailed<AnalyticsKpiScorecardSnapshot>(
                AnalyticsIssueCodes.InvalidFiscalYear,
                "A matching fiscal year could not be resolved for the KPI scorecard.");
        }

        if (period is not null && period.FiscalYearId != fiscalYear.Id)
        {
            return ValidationFailed<AnalyticsKpiScorecardSnapshot>(
                AnalyticsIssueCodes.InvalidPeriod,
                "AccountingPeriodId does not belong to the specified FiscalYearId.");
        }

        var fromDate = fiscalYear.StartDate;
        var asOfDate = query.AsOfDate ?? period?.EndDate ?? fiscalYear.EndDate;
        if (asOfDate < fromDate)
        {
            return ValidationFailed<AnalyticsKpiScorecardSnapshot>(
                AnalyticsIssueCodes.ValidationFailed,
                "AsOfDate must not precede the fiscal year start date.");
        }

        var scale = company.CurrencyScale;
        var yecIds = await LoadYearEndCloseJournalIdsAsync(context, companyId, cancellationToken);
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;

        var ledgerLines = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate <= asOfDate
            select new
            {
                entry.PostingDate,
                entry.JournalType,
                entry.ReversalOfJournalEntryId,
                AccountId = account.Id,
                account.Code,
                account.NameEn,
                account.AccountClass,
                account.IsCashAccount,
                account.IsBankAccount,
                account.IsControlAccount,
                account.ControlAccountType,
                line.Debit,
                line.Credit
            })
            .ToArrayAsync(cancellationToken);

        var inventoryAssetAccountIds = (await context.InventoryItems
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.InventoryAssetAccountId.HasValue)
            .Select(i => i.InventoryAssetAccountId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken))
            .ToHashSet();

        var fixedAssetCategoryAccounts = await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new { c.AssetCostAccountId, c.AccumulatedDepreciationAccountId })
            .ToArrayAsync(cancellationToken);

        var fixedAssetAccountIds = new HashSet<long>(fixedAssetCategoryAccounts.Length * 2);
        foreach (var categoryAccount in fixedAssetCategoryAccounts)
        {
            fixedAssetAccountIds.Add(categoryAccount.AssetCostAccountId);
            fixedAssetAccountIds.Add(categoryAccount.AccumulatedDepreciationAccountId);
        }

        decimal totalAssets = 0m;
        decimal nonCurrentAssets = 0m;
        decimal endingInventory = 0m;
        decimal openingInventory = 0m;
        decimal endingReceivables = 0m;
        decimal totalLiabilities = 0m;
        decimal nonCurrentLiabilities = 0m;
        decimal endingPayables = 0m;
        decimal equityAccounts = 0m;
        decimal unclosedEarnings = 0m;

        decimal revenue = 0m;
        decimal cogs = 0m;
        decimal operatingExpenses = 0m;

        var openingCutoffDate = fromDate.AddDays(-1);

        foreach (var row in ledgerLines)
        {
            var accountClass = (AccountClass)row.AccountClass;
            var debitMinusCredit = row.Debit - row.Credit;
            var creditMinusDebit = row.Credit - row.Debit;

            // Point-in-time Balance Sheet (INCLUDES YearEndClose and RX(YEC))
            switch (accountClass)
            {
                case AccountClass.Asset:
                    totalAssets += debitMinusCredit;
                    if (IsNonCurrentAsset(row.AccountId, row.Code, row.NameEn, fixedAssetAccountIds))
                    {
                        nonCurrentAssets += debitMinusCredit;
                    }

                    if (IsInventoryAccount(row.AccountId, row.Code, row.NameEn, inventoryAssetAccountIds))
                    {
                        endingInventory += debitMinusCredit;
                        if (row.PostingDate <= openingCutoffDate)
                        {
                            openingInventory += debitMinusCredit;
                        }
                    }

                    if (IsReceivableAccount(row.IsControlAccount, row.ControlAccountType, row.Code, row.NameEn))
                    {
                        endingReceivables += debitMinusCredit;
                    }

                    break;

                case AccountClass.Liability:
                    totalLiabilities += creditMinusDebit;
                    if (IsNonCurrentLiability(row.Code, row.NameEn))
                    {
                        nonCurrentLiabilities += creditMinusDebit;
                    }

                    if (IsPayableAccount(row.IsControlAccount, row.ControlAccountType, row.Code, row.NameEn))
                    {
                        endingPayables += creditMinusDebit;
                    }

                    break;

                case AccountClass.Equity:
                    equityAccounts += creditMinusDebit;
                    break;

                case AccountClass.Revenue:
                    unclosedEarnings += creditMinusDebit;
                    if (row.PostingDate >= fromDate &&
                        !IsYearEndCloseOrReversal(row.JournalType, row.ReversalOfJournalEntryId, yecIds))
                    {
                        revenue += creditMinusDebit;
                    }

                    break;

                case AccountClass.Expense:
                    unclosedEarnings -= debitMinusCredit;
                    if (row.PostingDate >= fromDate &&
                        !IsYearEndCloseOrReversal(row.JournalType, row.ReversalOfJournalEntryId, yecIds))
                    {
                        if (IsCogsAccount(row.Code, row.NameEn))
                        {
                            cogs += debitMinusCredit;
                        }
                        else
                        {
                            operatingExpenses += debitMinusCredit;
                        }
                    }

                    break;
            }
        }

        var currentAssets = CurrencyRules.RoundMonetary(totalAssets - nonCurrentAssets, scale);
        var currentLiabilities = CurrencyRules.RoundMonetary(totalLiabilities - nonCurrentLiabilities, scale);
        var totalEquity = CurrencyRules.RoundMonetary(equityAccounts + unclosedEarnings, scale);
        var netIncome = CurrencyRules.RoundMonetary(revenue - cogs - operatingExpenses, scale);
        var averageInventory = openingInventory == 0m
            ? CurrencyRules.RoundMonetary(endingInventory, scale)
            : CurrencyRules.RoundMonetary((openingInventory + endingInventory) / 2m, scale);
        var periodDays = Math.Max(1, asOfDate.DayNumber - fromDate.DayNumber + 1);

        var (budgetTotal, budgetActualTotal) = await ComputeBudgetTotalsAsync(
            context,
            companyId,
            fiscalYear.Id,
            fromDate,
            asOfDate,
            yecIds,
            scale,
            cancellationToken);

        var inputs = new AnalyticsFinancialInputs(
            CurrentAssets: currentAssets,
            Inventory: CurrencyRules.RoundMonetary(endingInventory, scale),
            TotalAssets: CurrencyRules.RoundMonetary(totalAssets, scale),
            CurrentLiabilities: currentLiabilities,
            TotalLiabilities: CurrencyRules.RoundMonetary(totalLiabilities, scale),
            TotalEquity: totalEquity,
            Revenue: CurrencyRules.RoundMonetary(revenue, scale),
            CostOfGoodsSold: CurrencyRules.RoundMonetary(cogs, scale),
            OperatingExpenses: CurrencyRules.RoundMonetary(operatingExpenses, scale),
            NetIncome: netIncome,
            EndingReceivables: CurrencyRules.RoundMonetary(endingReceivables, scale),
            EndingPayables: CurrencyRules.RoundMonetary(endingPayables, scale),
            AverageInventory: averageInventory,
            PeriodDays: periodDays,
            BudgetTotal: budgetTotal,
            BudgetActualTotal: budgetActualTotal,
            CurrencyScale: scale);

        var targets = await LoadActiveTargetDictionaryAsync(context, companyId, fiscalYear.Id, cancellationToken);
        var kpis = AnalyticsRules.EvaluateKpiScorecard(inputs, targets);

        return Success(new AnalyticsKpiScorecardSnapshot(
            CompanyId: companyId,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            AccountingPeriodId: period?.Id,
            FromDate: fromDate,
            AsOfDate: asOfDate,
            BaseCurrencyCode: company.BaseCurrencyCode,
            CurrencyScale: scale,
            IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
            DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
            DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
            GeneratedAtUtc: generatedAtUtc,
            HealthyCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Healthy),
            WarningCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Warning),
            CriticalCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.Critical),
            NotComputableCount: kpis.Count(k => k.AlertStatus == AnalyticsKpiAlertStatus.NotComputable),
            Inputs: inputs,
            Kpis: kpis));
    }

    private static async Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> ComputeMultiPeriodTrendInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        AnalyticsTrendQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken);
        if (company is null)
        {
            return NotFound<AnalyticsMultiPeriodTrendSnapshot>();
        }

        var fiscalYear = await ResolveFiscalYearAsync(context, companyId, query.FiscalYearId, null, cancellationToken);
        if (fiscalYear is null)
        {
            return ValidationFailed<AnalyticsMultiPeriodTrendSnapshot>(
                AnalyticsIssueCodes.InvalidFiscalYear,
                "A matching fiscal year could not be resolved for the multi-period trend.");
        }

        var periods = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYear.Id)
            .OrderBy(p => p.PeriodNo)
            .ToArrayAsync(cancellationToken);

        var scale = company.CurrencyScale;
        var yecIds = await LoadYearEndCloseJournalIdsAsync(context, companyId, cancellationToken);
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var revenueClass = (byte)AccountClass.Revenue;
        var expenseClass = (byte)AccountClass.Expense;

        var rawLines = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  entry.FiscalYearId == fiscalYear.Id &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  (account.AccountClass == revenueClass || account.AccountClass == expenseClass)
            select new
            {
                entry.AccountingPeriodId,
                entry.JournalType,
                entry.ReversalOfJournalEntryId,
                account.Code,
                account.NameEn,
                account.AccountClass,
                line.Debit,
                line.Credit
            })
            .ToArrayAsync(cancellationToken);

        var flowLines = rawLines
            .Where(r => !IsYearEndCloseOrReversal(r.JournalType, r.ReversalOfJournalEntryId, yecIds))
            .ToArray();

        var budgetByPeriod = await LoadBudgetByPeriodAsync(context, companyId, fiscalYear.Id, cancellationToken);

        var points = new List<AnalyticsPeriodTrendPoint>(periods.Length);
        foreach (var period in periods)
        {
            var periodLines = flowLines.Where(l => l.AccountingPeriodId == period.Id);
            decimal rev = 0m;
            decimal cogs = 0m;
            decimal opex = 0m;

            foreach (var row in periodLines)
            {
                if (row.AccountClass == revenueClass)
                {
                    rev += row.Credit - row.Debit;
                }
                else if (IsCogsAccount(row.Code, row.NameEn))
                {
                    cogs += row.Debit - row.Credit;
                }
                else
                {
                    opex += row.Debit - row.Credit;
                }
            }

            rev = CurrencyRules.RoundMonetary(rev, scale);
            cogs = CurrencyRules.RoundMonetary(cogs, scale);
            opex = CurrencyRules.RoundMonetary(opex, scale);
            var grossProfit = CurrencyRules.RoundMonetary(rev - cogs, scale);
            var netIncome = CurrencyRules.RoundMonetary(grossProfit - opex, scale);
            decimal? grossMarginPct = rev <= 0m ? null : decimal.Round((grossProfit / rev) * 100m, 2, CurrencyRules.MonetaryRounding);
            decimal? netMarginPct = rev <= 0m ? null : decimal.Round((netIncome / rev) * 100m, 2, CurrencyRules.MonetaryRounding);
            budgetByPeriod.TryGetValue(period.Id, out var budgetAmount);

            points.Add(new AnalyticsPeriodTrendPoint(
                AccountingPeriodId: period.Id,
                PeriodNo: period.PeriodNo,
                PeriodName: period.Name,
                StartDate: period.StartDate,
                EndDate: period.EndDate,
                Revenue: rev,
                CostOfGoodsSold: cogs,
                OperatingExpenses: opex,
                GrossProfit: grossProfit,
                NetIncome: netIncome,
                GrossMarginPct: grossMarginPct,
                NetProfitMarginPct: netMarginPct,
                BudgetAmount: CurrencyRules.RoundMonetary(budgetAmount, scale)));
        }

        return Success(new AnalyticsMultiPeriodTrendSnapshot(
            CompanyId: companyId,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            BaseCurrencyCode: company.BaseCurrencyCode,
            CurrencyScale: scale,
            IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
            DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
            DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
            GeneratedAtUtc: generatedAtUtc,
            TotalRevenue: CurrencyRules.RoundMonetary(points.Sum(p => p.Revenue), scale),
            TotalCostOfGoodsSold: CurrencyRules.RoundMonetary(points.Sum(p => p.CostOfGoodsSold), scale),
            TotalOperatingExpenses: CurrencyRules.RoundMonetary(points.Sum(p => p.OperatingExpenses), scale),
            TotalNetIncome: CurrencyRules.RoundMonetary(points.Sum(p => p.NetIncome), scale),
            TotalBudget: CurrencyRules.RoundMonetary(points.Sum(p => p.BudgetAmount), scale),
            Periods: points));
    }

    private static async Task<FiscalYear?> ResolveFiscalYearAsync(
        LedgerFlowDbContext context,
        long companyId,
        long? fiscalYearId,
        DateOnly? referenceDate,
        CancellationToken cancellationToken)
    {
        if (fiscalYearId.HasValue)
        {
            return await context.FiscalYears
                .AsNoTracking()
                .SingleOrDefaultAsync(f => f.CompanyId == companyId && f.Id == fiscalYearId.Value, cancellationToken);
        }

        if (referenceDate.HasValue)
        {
            var matchingByDate = await context.FiscalYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId &&
                            f.StartDate <= referenceDate.Value &&
                            f.EndDate >= referenceDate.Value)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstOrDefaultAsync(cancellationToken);
            if (matchingByDate is not null)
            {
                return matchingByDate;
            }
        }

        return await context.FiscalYears
            .AsNoTracking()
            .Where(f => f.CompanyId == companyId)
            .OrderByDescending(f => f.IsCurrent)
            .ThenByDescending(f => f.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static async Task<HashSet<long>> LoadYearEndCloseJournalIdsAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken)
    {
        var yecType = (byte)JournalType.YearEndClose;
        var ids = await context.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.JournalType == yecType)
            .Select(e => e.Id)
            .ToArrayAsync(cancellationToken);

        return new HashSet<long>(ids);
    }

    private static bool IsYearEndCloseOrReversal(
        byte journalType,
        long? reversalOfJournalEntryId,
        HashSet<long> yecIds) =>
        journalType == (byte)JournalType.YearEndClose ||
        (journalType == (byte)JournalType.Reversal &&
         reversalOfJournalEntryId.HasValue &&
         yecIds.Contains(reversalOfJournalEntryId.Value));

    private static async Task<(decimal BudgetTotal, decimal BudgetActualTotal)> ComputeBudgetTotalsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        DateOnly fromDate,
        DateOnly asOfDate,
        HashSet<long> yecIds,
        byte scale,
        CancellationToken cancellationToken)
    {
        var approved = (byte)BudgetVersionStatus.Approved;
        var locked = (byte)BudgetVersionStatus.Locked;

        var budgetVersion = await context.BudgetVersions
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId &&
                        b.FiscalYearId == fiscalYearId &&
                        (b.Status == approved || b.Status == locked))
            .OrderByDescending(b => b.VersionNumber)
            .ThenByDescending(b => b.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (budgetVersion is null)
        {
            return (0m, 0m);
        }

        var matchingPeriodIds = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId &&
                        p.FiscalYearId == fiscalYearId &&
                        p.StartDate <= asOfDate &&
                        p.EndDate >= fromDate)
            .Select(p => p.Id)
            .ToArrayAsync(cancellationToken);

        if (matchingPeriodIds.Length == 0)
        {
            return (0m, 0m);
        }

        var budgetLines = await (
            from line in context.BudgetLines.AsNoTracking()
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  line.BudgetVersionId == budgetVersion.Id &&
                  matchingPeriodIds.Contains(line.AccountingPeriodId)
            select new { line.AccountId, account.AccountClass, line.PlannedAmount })
            .ToArrayAsync(cancellationToken);

        var approvedRevisionStatus = (byte)BudgetRevisionStatus.Approved;
        var approvedRevisionLines = await (
            from revLine in context.BudgetRevisionLines.AsNoTracking()
            join rev in context.BudgetRevisions.AsNoTracking()
                on new { revLine.CompanyId, Id = revLine.BudgetRevisionId }
                equals new { rev.CompanyId, rev.Id }
            join account in context.Accounts.AsNoTracking()
                on new { revLine.CompanyId, Id = revLine.AccountId } equals new { account.CompanyId, account.Id }
            where rev.CompanyId == companyId &&
                  rev.BudgetVersionId == budgetVersion.Id &&
                  rev.Status == approvedRevisionStatus &&
                  matchingPeriodIds.Contains(revLine.AccountingPeriodId)
            select new { revLine.AccountId, account.AccountClass, revLine.DeltaAmount })
            .ToArrayAsync(cancellationToken);

        if (budgetLines.Length == 0 && approvedRevisionLines.Length == 0)
        {
            return (0m, 0m);
        }

        var budgetedAccountIds = budgetLines.Select(l => l.AccountId)
            .Concat(approvedRevisionLines.Select(l => l.AccountId))
            .Distinct()
            .ToArray();

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;

        var actualRows = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  budgetedAccountIds.Contains(line.AccountId) &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate >= fromDate &&
                  entry.PostingDate <= asOfDate
            select new
            {
                entry.JournalType,
                entry.ReversalOfJournalEntryId,
                account.AccountClass,
                line.Debit,
                line.Credit
            })
            .ToArrayAsync(cancellationToken);

        var budgetEntries = budgetLines
            .Select(l => (l.AccountClass, Amount: l.PlannedAmount))
            .Concat(approvedRevisionLines.Select(r => (r.AccountClass, Amount: r.DeltaAmount)));

        var actualEntries = actualRows
            .Where(r => !IsYearEndCloseOrReversal(r.JournalType, r.ReversalOfJournalEntryId, yecIds))
            .Select(r => (r.AccountClass, r.Debit, r.Credit));

        return AggregateClassAwareBudgetTotals(budgetEntries, actualEntries, scale);
    }

    private static async Task<Dictionary<long, decimal>> LoadBudgetByPeriodAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        var approved = (byte)BudgetVersionStatus.Approved;
        var locked = (byte)BudgetVersionStatus.Locked;

        var budgetVersionId = await context.BudgetVersions
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId &&
                        b.FiscalYearId == fiscalYearId &&
                        (b.Status == approved || b.Status == locked))
            .OrderByDescending(b => b.VersionNumber)
            .ThenByDescending(b => b.Id)
            .Select(b => (long?)b.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!budgetVersionId.HasValue)
        {
            return new Dictionary<long, decimal>();
        }

        var rows = await (
            from line in context.BudgetLines.AsNoTracking()
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId && line.BudgetVersionId == budgetVersionId.Value
            select new { PeriodId = line.AccountingPeriodId, account.AccountClass, Amount = line.PlannedAmount })
            .ToArrayAsync(cancellationToken);

        var approvedRevisionStatus = (byte)BudgetRevisionStatus.Approved;
        var revisionRows = await (
            from revLine in context.BudgetRevisionLines.AsNoTracking()
            join rev in context.BudgetRevisions.AsNoTracking()
                on new { revLine.CompanyId, Id = revLine.BudgetRevisionId }
                equals new { rev.CompanyId, rev.Id }
            join account in context.Accounts.AsNoTracking()
                on new { revLine.CompanyId, Id = revLine.AccountId } equals new { account.CompanyId, account.Id }
            where rev.CompanyId == companyId &&
                  rev.BudgetVersionId == budgetVersionId.Value &&
                  rev.Status == approvedRevisionStatus
            select new { PeriodId = revLine.AccountingPeriodId, account.AccountClass, Amount = revLine.DeltaAmount })
            .ToArrayAsync(cancellationToken);

        return AggregateClassAwareBudgetByPeriod(
            rows.Select(r => (r.PeriodId, r.AccountClass, r.Amount))
                .Concat(revisionRows.Select(r => (r.PeriodId, r.AccountClass, r.Amount))));
    }

    internal static (decimal BudgetTotal, decimal BudgetActualTotal) AggregateClassAwareBudgetTotals(
        IEnumerable<(byte AccountClass, decimal Amount)> budgetEntries,
        IEnumerable<(byte AccountClass, decimal Debit, decimal Credit)> actualEntries,
        byte scale)
    {
        const byte revenueClass = (byte)AccountClass.Revenue;

        var hasRevenue = false;
        var hasExpense = false;
        decimal revenueBudget = 0m;
        decimal expenseBudget = 0m;

        foreach (var (accountClass, amount) in budgetEntries)
        {
            if (accountClass == revenueClass)
            {
                hasRevenue = true;
                revenueBudget += amount;
            }
            else
            {
                hasExpense = true;
                expenseBudget += amount;
            }
        }

        decimal revenueActual = 0m;
        decimal expenseActual = 0m;

        foreach (var (accountClass, debit, credit) in actualEntries)
        {
            if (accountClass == revenueClass)
            {
                revenueActual += credit - debit;
            }
            else
            {
                expenseActual += debit - credit;
            }
        }

        decimal budgetTotal;
        decimal actualTotal;

        if (hasRevenue && hasExpense)
        {
            budgetTotal = revenueBudget - expenseBudget;
            actualTotal = revenueActual - expenseActual;
        }
        else if (hasRevenue)
        {
            budgetTotal = revenueBudget;
            actualTotal = revenueActual;
        }
        else
        {
            budgetTotal = expenseBudget;
            actualTotal = expenseActual;
        }

        return (
            CurrencyRules.RoundMonetary(budgetTotal, scale),
            CurrencyRules.RoundMonetary(actualTotal, scale));
    }

    internal static Dictionary<long, decimal> AggregateClassAwareBudgetByPeriod(
        IEnumerable<(long PeriodId, byte AccountClass, decimal Amount)> entries)
    {
        const byte revenueClass = (byte)AccountClass.Revenue;

        var hasRevenue = false;
        var hasExpense = false;
        var revenueByPeriod = new Dictionary<long, decimal>();
        var expenseByPeriod = new Dictionary<long, decimal>();
        var periodIds = new HashSet<long>();

        foreach (var (periodId, accountClass, amount) in entries)
        {
            periodIds.Add(periodId);
            if (accountClass == revenueClass)
            {
                hasRevenue = true;
                revenueByPeriod[periodId] = revenueByPeriod.GetValueOrDefault(periodId, 0m) + amount;
            }
            else
            {
                hasExpense = true;
                expenseByPeriod[periodId] = expenseByPeriod.GetValueOrDefault(periodId, 0m) + amount;
            }
        }

        var totalsByPeriod = new Dictionary<long, decimal>(periodIds.Count);
        foreach (var periodId in periodIds)
        {
            var rev = revenueByPeriod.GetValueOrDefault(periodId, 0m);
            var exp = expenseByPeriod.GetValueOrDefault(periodId, 0m);

            totalsByPeriod[periodId] = hasRevenue && hasExpense
                ? rev - exp
                : hasRevenue
                    ? rev
                    : exp;
        }

        return totalsByPeriod;
    }

    private static async Task<Dictionary<string, AnalyticsKpiTargetDefinition>> LoadActiveTargetDictionaryAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        var activeStatus = (byte)AnalyticsKpiTargetStatus.Active;
        var rows = await context.AnalyticsKpiTargets
            .AsNoTracking()
            .Where(t => t.CompanyId == companyId &&
                        t.Status == activeStatus &&
                        (t.FiscalYearId == fiscalYearId || t.FiscalYearId == null))
            .ToArrayAsync(cancellationToken);

        var dict = new Dictionary<string, AnalyticsKpiTargetDefinition>(StringComparer.Ordinal);
        foreach (var row in rows.OrderBy(r => r.FiscalYearId.HasValue ? 1 : 0))
        {
            dict[row.KpiCode] = new AnalyticsKpiTargetDefinition(
                row.KpiCode,
                (AnalyticsKpiDirection)row.Direction,
                row.TargetValue,
                row.WarningThreshold,
                row.CriticalThreshold);
        }

        return dict;
    }

    private static async Task<Dictionary<long, DimensionMeta>> LoadDimensionLookupAsync(
        LedgerFlowDbContext context,
        long companyId,
        OrganizationalDimensionType dimensionType,
        CancellationToken cancellationToken)
    {
        DimensionMeta[] rows = dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => await context.CostCenters
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId)
                .Select(d => new DimensionMeta(d.Id, d.Code, d.NameEn, d.NameAr))
                .ToArrayAsync(cancellationToken),
            OrganizationalDimensionType.Department => await context.Departments
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId)
                .Select(d => new DimensionMeta(d.Id, d.Code, d.NameEn, d.NameAr))
                .ToArrayAsync(cancellationToken),
            OrganizationalDimensionType.Branch => await context.Branches
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId)
                .Select(d => new DimensionMeta(d.Id, d.Code, d.NameEn, d.NameAr))
                .ToArrayAsync(cancellationToken),
            OrganizationalDimensionType.Project => await context.Projects
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId)
                .Select(d => new DimensionMeta(d.Id, d.Code, d.NameEn, d.NameAr))
                .ToArrayAsync(cancellationToken),
            OrganizationalDimensionType.ProfitCenter => await context.ProfitCenters
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId)
                .Select(d => new DimensionMeta(d.Id, d.Code, d.NameEn, d.NameAr))
                .ToArrayAsync(cancellationToken),
            _ => []
        };

        return rows.ToDictionary(r => r.Id);
    }

    private static bool IsNonCurrentAsset(
        long accountId,
        string code,
        string nameEn,
        HashSet<long> fixedAssetAccountIds) =>
        fixedAssetAccountIds.Contains(accountId) ||
        code.StartsWith("15", StringComparison.Ordinal) ||
        code.StartsWith("16", StringComparison.Ordinal) ||
        code.StartsWith("17", StringComparison.Ordinal) ||
        code.StartsWith("18", StringComparison.Ordinal) ||
        code.StartsWith("19", StringComparison.Ordinal) ||
        nameEn.Contains("Fixed Asset", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Property", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Equipment", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Intangible", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Accumulated Depreciation", StringComparison.OrdinalIgnoreCase);

    private static bool IsNonCurrentLiability(string code, string nameEn) =>
        code.StartsWith("25", StringComparison.Ordinal) ||
        code.StartsWith("26", StringComparison.Ordinal) ||
        code.StartsWith("27", StringComparison.Ordinal) ||
        code.StartsWith("28", StringComparison.Ordinal) ||
        code.StartsWith("29", StringComparison.Ordinal) ||
        nameEn.Contains("Long-Term", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Long Term", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Non-Current", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Non Current", StringComparison.OrdinalIgnoreCase);

    private static bool IsInventoryAccount(
        long accountId,
        string code,
        string nameEn,
        HashSet<long> inventoryAssetAccountIds) =>
        inventoryAssetAccountIds.Contains(accountId) ||
        code.StartsWith("13", StringComparison.Ordinal) ||
        nameEn.Contains("Inventory", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Merchandise", StringComparison.OrdinalIgnoreCase);

    private static bool IsReceivableAccount(bool isControl, byte controlType, string code, string nameEn) =>
        (isControl && controlType == (byte)ControlAccountType.AccountsReceivable) ||
        code.StartsWith("12", StringComparison.Ordinal) ||
        nameEn.Contains("Receivable", StringComparison.OrdinalIgnoreCase);

    private static bool IsPayableAccount(bool isControl, byte controlType, string code, string nameEn) =>
        (isControl && controlType == (byte)ControlAccountType.AccountsPayable) ||
        code.StartsWith("21", StringComparison.Ordinal) ||
        nameEn.Contains("Payable", StringComparison.OrdinalIgnoreCase);

    private static bool IsCogsAccount(string code, string nameEn) =>
        code.StartsWith("50", StringComparison.Ordinal) ||
        code.StartsWith("51", StringComparison.Ordinal) ||
        nameEn.Contains("Cost of Goods", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("Cost of Sales", StringComparison.OrdinalIgnoreCase) ||
        nameEn.Contains("COGS", StringComparison.OrdinalIgnoreCase);

    private static decimal? ComputeSharePct(decimal sliceAmount, decimal totalAmount) =>
        totalAmount == 0m
            ? null
            : decimal.Round((sliceAmount / Math.Abs(totalAmount)) * 100m, 2, CurrencyRules.MonetaryRounding);
}
