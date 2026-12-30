using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Analytics;

namespace LedgerFlow.Application.Analytics;

public sealed class AnalyticsService(
    IAnalyticsStore store,
    TimeProvider timeProvider) : IAnalyticsService
{
    private const string CsvContentType = "text/csv; charset=utf-8";

    private static readonly JsonSerializerOptions FilterJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    public async Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
        AnalyticsActor actor,
        AnalyticsScorecardQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanView(actor))
        {
            return Forbidden<AnalyticsKpiScorecardSnapshot>();
        }

        var issues = ValidateOptionalIds(query.FiscalYearId, query.AccountingPeriodId);
        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsKpiScorecardSnapshot>(issues);
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await store.GetKpiScorecardAsync(actor.CompanyId, query, generatedAtUtc, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
        AnalyticsActor actor,
        AnalyticsTrendQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanView(actor))
        {
            return Forbidden<AnalyticsMultiPeriodTrendSnapshot>();
        }

        var issues = ValidateOptionalIds(query.FiscalYearId, null);
        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsMultiPeriodTrendSnapshot>(issues);
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await store.GetMultiPeriodTrendAsync(actor.CompanyId, query, generatedAtUtc, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
        AnalyticsActor actor,
        AnalyticsDimensionalBreakdownQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanView(actor))
        {
            return Forbidden<AnalyticsDimensionalBreakdownSnapshot>();
        }

        var issues = ValidateOptionalIds(query.FiscalYearId, null);
        if (!Enum.IsDefined(query.DimensionType))
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidDimension, "DimensionType is invalid."));
        }

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.ToDate.Value < query.FromDate.Value)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "ToDate must not precede FromDate."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsDimensionalBreakdownSnapshot>(issues);
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await store.GetDimensionalBreakdownAsync(actor.CompanyId, query, generatedAtUtc, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsCsvExportPayload>> ExportScorecardCsvAsync(
        AnalyticsActor actor,
        AnalyticsScorecardQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanExport(actor))
        {
            return Forbidden<AnalyticsCsvExportPayload>();
        }

        var issues = ValidateOptionalIds(query.FiscalYearId, query.AccountingPeriodId);
        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsCsvExportPayload>(issues);
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var scorecardResult = await store.GetKpiScorecardAsync(actor.CompanyId, query, generatedAtUtc, cancellationToken);
        if (scorecardResult.Status != AnalyticsOperationStatus.Success || scorecardResult.Value is null)
        {
            return new AnalyticsResult<AnalyticsCsvExportPayload>(scorecardResult.Status, null, scorecardResult.Issues);
        }

        var scorecard = scorecardResult.Value;
        string[] headers =
        [
            "KpiCode",
            "Category",
            "NameEn",
            "NameAr",
            "Value",
            "Unit",
            "AlertStatus",
            "TargetValue",
            "WarningThreshold",
            "CriticalThreshold",
            "IndicatorClassification"
        ];

        var rows = scorecard.Kpis
            .Select(k => (IReadOnlyList<(string Value, bool IsNumeric)>)
            [
                (k.KpiCode, false),
                (k.Category.ToString(), false),
                (k.NameEn, false),
                (k.NameAr, false),
                (FormatDecimal(k.Value), k.Value.HasValue),
                (k.Unit, false),
                (k.AlertStatus.ToString(), false),
                (FormatDecimal(k.TargetValue), k.TargetValue.HasValue),
                (FormatDecimal(k.WarningThreshold), k.WarningThreshold.HasValue),
                (FormatDecimal(k.CriticalThreshold), k.CriticalThreshold.HasValue),
                (k.IndicatorClassification, false)
            ])
            .ToArray();

        var bytes = AnalyticsRules.BuildSafeCsvBytes(headers, rows);
        var fileName = $"analytics-kpi-scorecard-{scorecard.FiscalYearCode}-{scorecard.AsOfDate:yyyyMMdd}.csv";
        return Success(new AnalyticsCsvExportPayload(fileName, CsvContentType, bytes));
    }

    public async Task<AnalyticsResult<AnalyticsCsvExportPayload>> ExportTrendCsvAsync(
        AnalyticsActor actor,
        AnalyticsTrendQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanExport(actor))
        {
            return Forbidden<AnalyticsCsvExportPayload>();
        }

        var issues = ValidateOptionalIds(query.FiscalYearId, null);
        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsCsvExportPayload>(issues);
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var trendResult = await store.GetMultiPeriodTrendAsync(actor.CompanyId, query, generatedAtUtc, cancellationToken);
        if (trendResult.Status != AnalyticsOperationStatus.Success || trendResult.Value is null)
        {
            return new AnalyticsResult<AnalyticsCsvExportPayload>(trendResult.Status, null, trendResult.Issues);
        }

        var trend = trendResult.Value;
        string[] headers =
        [
            "PeriodNo",
            "PeriodName",
            "StartDate",
            "EndDate",
            "Revenue",
            "CostOfGoodsSold",
            "OperatingExpenses",
            "GrossProfit",
            "NetIncome",
            "GrossMarginPct",
            "NetProfitMarginPct",
            "BudgetAmount"
        ];

        var rows = trend.Periods
            .Select(p => (IReadOnlyList<(string Value, bool IsNumeric)>)
            [
                (p.PeriodNo.ToString(CultureInfo.InvariantCulture), true),
                (p.PeriodName, false),
                (p.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), false),
                (p.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), false),
                (p.Revenue.ToString(CultureInfo.InvariantCulture), true),
                (p.CostOfGoodsSold.ToString(CultureInfo.InvariantCulture), true),
                (p.OperatingExpenses.ToString(CultureInfo.InvariantCulture), true),
                (p.GrossProfit.ToString(CultureInfo.InvariantCulture), true),
                (p.NetIncome.ToString(CultureInfo.InvariantCulture), true),
                (FormatDecimal(p.GrossMarginPct), p.GrossMarginPct.HasValue),
                (FormatDecimal(p.NetProfitMarginPct), p.NetProfitMarginPct.HasValue),
                (p.BudgetAmount.ToString(CultureInfo.InvariantCulture), true)
            ])
            .ToArray();

        var bytes = AnalyticsRules.BuildSafeCsvBytes(headers, rows);
        var fileName = $"analytics-period-trend-{trend.FiscalYearCode}.csv";
        return Success(new AnalyticsCsvExportPayload(fileName, CsvContentType, bytes));
    }

    public async Task<AnalyticsResult<IReadOnlyList<AnalyticsKpiTargetSnapshot>>> ListKpiTargetsAsync(
        AnalyticsActor actor,
        AnalyticsKpiTargetQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<AnalyticsKpiTargetSnapshot>>();
        }

        var targets = await store.ListKpiTargetsAsync(actor.CompanyId, query, cancellationToken);
        return Success(targets);
    }

    public async Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
        AnalyticsActor actor,
        UpsertAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!CanManage(actor))
        {
            return Forbidden<AnalyticsKpiTargetSnapshot>();
        }

        var issues = ValidateOptionalIds(command.FiscalYearId, null);
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        try
        {
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                command.KpiCode,
                command.Direction,
                command.TargetValue,
                command.WarningThreshold,
                command.CriticalThreshold));
        }
        catch (AnalyticsDomainException ex)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.DomainRuleViolation, ex.Message));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsKpiTargetSnapshot>(issues);
        }

        return await store.UpsertKpiTargetAsync(actor, command, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
        AnalyticsActor actor,
        long targetId,
        ArchiveAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!CanManage(actor))
        {
            return Forbidden<AnalyticsKpiTargetSnapshot>();
        }

        var issues = new List<AnalyticsIssue>();
        if (targetId <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "TargetId must be positive."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsKpiTargetSnapshot>(issues);
        }

        return await store.ArchiveKpiTargetAsync(actor, targetId, command, cancellationToken);
    }

    public async Task<AnalyticsResult<IReadOnlyList<AnalyticsSavedReportSnapshot>>> ListSavedReportsAsync(
        AnalyticsActor actor,
        AnalyticsSavedReportQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<AnalyticsSavedReportSnapshot>>();
        }

        var reports = await store.ListSavedReportsAsync(actor.CompanyId, query, cancellationToken);
        return Success(reports);
    }

    public async Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
        AnalyticsActor actor,
        SaveAnalyticsReportDefinitionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!CanManage(actor))
        {
            return Forbidden<AnalyticsSavedReportSnapshot>();
        }

        var issues = new List<AnalyticsIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        ValidateRequiredText(command.ReportCode, 64, "ReportCode", issues);
        ValidateRequiredText(command.NameEn, 200, "NameEn", issues);
        ValidateRequiredText(command.NameAr, 200, "NameAr", issues);

        if (!Enum.IsDefined(command.Kind))
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Report Kind is invalid."));
        }

        if (command.Description is { Length: > 1000 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Description must not exceed 1000 characters."));
        }

        var normalizedFilters = ValidateAndNormalizeFilters(command.Filters, issues);
        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsSavedReportSnapshot>(issues);
        }

        var canonicalDefinitionJson = JsonSerializer.Serialize(normalizedFilters, FilterJsonOptions);
        return await store.SaveReportDefinitionAsync(actor, command, canonicalDefinitionJson, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
        AnalyticsActor actor,
        long reportId,
        LockAnalyticsSavedReportCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!CanManage(actor))
        {
            return Forbidden<AnalyticsSavedReportSnapshot>();
        }

        var issues = new List<AnalyticsIssue>();
        if (reportId <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "ReportId must be positive."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsSavedReportSnapshot>(issues);
        }

        return await store.LockSavedReportAsync(actor, reportId, command, cancellationToken);
    }

    public async Task<AnalyticsResult<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>>> ListManagementPacksAsync(
        AnalyticsActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!CanView(actor))
        {
            return Forbidden<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>>();
        }

        var packs = await store.ListManagementPacksAsync(actor.CompanyId, cancellationToken);
        return Success(packs);
    }

    public async Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GetManagementPackAsync(
        AnalyticsActor actor,
        long packId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!CanView(actor))
        {
            return Forbidden<AnalyticsManagementPackDetailSnapshot>();
        }

        if (packId <= 0)
        {
            return ValidationFailed<AnalyticsManagementPackDetailSnapshot>(
                [new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "PackId must be positive.")]);
        }

        var pack = await store.GetManagementPackAsync(actor.CompanyId, packId, cancellationToken);
        return pack is null ? NotFound<AnalyticsManagementPackDetailSnapshot>() : Success(pack);
    }

    public async Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
        AnalyticsActor actor,
        GenerateAnalyticsManagementPackCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!CanManage(actor) && !actor.Permissions.Contains(PermissionKeys.AnalyticsExport))
        {
            return Forbidden<AnalyticsManagementPackDetailSnapshot>();
        }

        var issues = ValidateOptionalIds(command.FiscalYearId, command.AccountingPeriodId);
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.TitleEn is { Length: > 200 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "TitleEn must not exceed 200 characters."));
        }

        if (command.TitleAr is { Length: > 200 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "TitleAr must not exceed 200 characters."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AnalyticsManagementPackDetailSnapshot>(issues);
        }

        return await store.GenerateManagementPackAsync(actor, command, cancellationToken);
    }

    public async Task<AnalyticsResult<AnalyticsManagementPackVerificationSnapshot>> VerifyManagementPackAsync(
        AnalyticsActor actor,
        long packId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!CanView(actor))
        {
            return Forbidden<AnalyticsManagementPackVerificationSnapshot>();
        }

        if (packId <= 0)
        {
            return ValidationFailed<AnalyticsManagementPackVerificationSnapshot>(
                [new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "PackId must be positive.")]);
        }

        var verifiedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var verification = await store.VerifyManagementPackAsync(actor.CompanyId, packId, verifiedAtUtc, cancellationToken);
        return verification is null ? NotFound<AnalyticsManagementPackVerificationSnapshot>() : Success(verification);
    }

    private static bool CanView(AnalyticsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.AnalyticsView) ||
        actor.Permissions.Contains(PermissionKeys.ReportsView);

    private static bool CanExport(AnalyticsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.AnalyticsExport) ||
        actor.Permissions.Contains(PermissionKeys.ReportsExport);

    private static bool CanManage(AnalyticsActor actor) =>
        actor.Permissions.Contains(PermissionKeys.AnalyticsManage);

    private static List<AnalyticsIssue> ValidateOptionalIds(long? fiscalYearId, long? accountingPeriodId)
    {
        var issues = new List<AnalyticsIssue>();
        if (fiscalYearId is <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidFiscalYear, "FiscalYearId must be positive."));
        }

        if (accountingPeriodId is <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidPeriod, "AccountingPeriodId must be positive."));
        }

        return issues;
    }

    private static void ValidateRequiredText(string? value, int maxLength, string fieldName, List<AnalyticsIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, $"{fieldName} is required."));
        }
        else if (value.Trim().Length > maxLength)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, $"{fieldName} must not exceed {maxLength} characters."));
        }
    }

    private static AnalyticsSavedReportFilterDefinition ValidateAndNormalizeFilters(
        AnalyticsSavedReportFilterDefinition? filters,
        List<AnalyticsIssue> issues)
    {
        if (filters is null)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Filters definition is required."));
            return new AnalyticsSavedReportFilterDefinition();
        }

        if (filters.FiscalYearId is <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidFiscalYear, "Filter FiscalYearId must be positive."));
        }

        if (filters.AccountingPeriodId is <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidPeriod, "Filter AccountingPeriodId must be positive."));
        }

        if (filters.FromDate.HasValue && filters.ToDate.HasValue && filters.ToDate.Value < filters.FromDate.Value)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.ValidationFailed, "Filter ToDate must not precede FromDate."));
        }

        if (filters.DimensionType.HasValue && !Enum.IsDefined(filters.DimensionType.Value))
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidDimension, "Filter DimensionType is invalid."));
        }

        if (filters.DimensionId is <= 0)
        {
            issues.Add(new AnalyticsIssue(AnalyticsIssueCodes.InvalidDimension, "Filter DimensionId must be positive."));
        }

        string[]? normalizedKpiCodes = null;
        if (filters.KpiCodes is { Count: > 0 })
        {
            var list = new List<string>(filters.KpiCodes.Count);
            foreach (var code in filters.KpiCodes)
            {
                var trimmed = code?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || !AnalyticsKpiCodes.All.Contains(trimmed))
                {
                    issues.Add(new AnalyticsIssue(
                        AnalyticsIssueCodes.DomainRuleViolation,
                        $"Filter KPI code '{code}' is not a recognized canonical KPI code."));
                }
                else if (!list.Contains(trimmed, StringComparer.Ordinal))
                {
                    list.Add(trimmed);
                }
            }

            list.Sort(StringComparer.Ordinal);
            normalizedKpiCodes = [.. list];
        }

        return new AnalyticsSavedReportFilterDefinition(
            FiscalYearId: filters.FiscalYearId,
            AccountingPeriodId: filters.AccountingPeriodId,
            FromDate: filters.FromDate,
            ToDate: filters.ToDate,
            DimensionType: filters.DimensionType,
            DimensionId: filters.DimensionId,
            KpiCodes: normalizedKpiCodes);
    }

    private static string FormatDecimal(decimal? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static AnalyticsResult<T> Success<T>(T value) =>
        new(AnalyticsOperationStatus.Success, value, []);

    private static AnalyticsResult<T> Forbidden<T>() =>
        new(AnalyticsOperationStatus.Forbidden, default, []);

    private static AnalyticsResult<T> NotFound<T>() =>
        new(AnalyticsOperationStatus.NotFound, default,
            [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Requested analytics resource was not found.")]);

    private static AnalyticsResult<T> ValidationFailed<T>(IReadOnlyList<AnalyticsIssue> issues) =>
        new(AnalyticsOperationStatus.ValidationFailed, default, issues);
}
