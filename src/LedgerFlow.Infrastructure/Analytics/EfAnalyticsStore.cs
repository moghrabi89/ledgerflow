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

public sealed class EfAnalyticsStore : IAnalyticsStore
{
    private const string CommandTypeUpsertKpiTarget = "UpsertAnalyticsKpiTarget";
    private const string CommandTypeSaveReportDefinition = "SaveAnalyticsReportDefinition";
    private const string CommandTypeGenerateManagementPack = "GenerateAnalyticsManagementPack";

    private const string TargetTypeKpiTarget = "AnalyticsKpiTarget";
    private const string TargetTypeSavedReport = "AnalyticsSavedReport";
    private const string TargetTypeManagementPack = "AnalyticsManagementPack";

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfAnalyticsStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfAnalyticsStore(DbContextOptions<LedgerFlowDbContext> options)
        : this(() => new LedgerFlowDbContext(options))
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfAnalyticsStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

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

    public async Task<IReadOnlyList<AnalyticsKpiTargetSnapshot>> ListKpiTargetsAsync(
        long companyId,
        AnalyticsKpiTargetQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();

        var q = context.AnalyticsKpiTargets
            .AsNoTracking()
            .Where(t => t.CompanyId == companyId);

        if (query.FiscalYearId.HasValue)
        {
            q = q.Where(t => t.FiscalYearId == query.FiscalYearId.Value);
        }

        if (query.Status.HasValue)
        {
            var statusByte = (byte)query.Status.Value;
            q = q.Where(t => t.Status == statusByte);
        }

        var rows = await q
            .OrderBy(t => t.KpiCode)
            .ThenByDescending(t => t.FiscalYearId)
            .ThenByDescending(t => t.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapKpiTarget).ToArray();
    }

    public async Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
        AnalyticsActor actor,
        UpsertAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.KpiCode.Trim();
        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeUpsertKpiTarget,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
            command.FiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            normalizedCode,
            ((byte)command.Direction).ToString(CultureInfo.InvariantCulture),
            command.TargetValue.ToString(CultureInfo.InvariantCulture),
            command.WarningThreshold.ToString(CultureInfo.InvariantCulture),
            command.CriticalThreshold.ToString(CultureInfo.InvariantCulture),
            normalizedNotes ?? string.Empty));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == actor.CompanyId && c.CommandId == command.CommandId,
                cancellationToken);

        if (existingCommand is not null)
        {
            var replayError = ValidateIdempotentReplay<AnalyticsKpiTargetSnapshot>(
                existingCommand,
                CommandTypeUpsertKpiTarget,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.AnalyticsKpiTargets
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    t => t.CompanyId == actor.CompanyId && t.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null ? NotFound<AnalyticsKpiTargetSnapshot>() : Success(MapKpiTarget(replayed));
        }

        if (command.FiscalYearId.HasValue)
        {
            var fyExists = await context.FiscalYears
                .AsNoTracking()
                .AnyAsync(f => f.CompanyId == actor.CompanyId && f.Id == command.FiscalYearId.Value, cancellationToken);
            if (!fyExists)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ValidationFailed<AnalyticsKpiTargetSnapshot>(
                    AnalyticsIssueCodes.InvalidFiscalYear,
                    "Specified FiscalYearId does not exist for this company.");
            }
        }

        var activeStatus = (byte)AnalyticsKpiTargetStatus.Active;
        var existingTarget = await context.AnalyticsKpiTargets
            .SingleOrDefaultAsync(
                t => t.CompanyId == actor.CompanyId &&
                     t.FiscalYearId == command.FiscalYearId &&
                     t.KpiCode == normalizedCode &&
                     t.Status == activeStatus,
                cancellationToken);

        object? beforeState = null;
        string auditEventType;
        AnalyticsKpiTarget entity;

        if (existingTarget is null)
        {
            entity = new AnalyticsKpiTarget
            {
                CompanyId = actor.CompanyId,
                FiscalYearId = command.FiscalYearId,
                KpiCode = normalizedCode,
                Direction = (byte)command.Direction,
                TargetValue = command.TargetValue,
                WarningThreshold = command.WarningThreshold,
                CriticalThreshold = command.CriticalThreshold,
                Status = activeStatus,
                Notes = ComplianceRules.RedactSensitiveText(normalizedNotes),
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                CommandId = command.CommandId
            };
            context.AnalyticsKpiTargets.Add(entity);
            auditEventType = "ANALYTICS_KPI_TARGET_CREATED";
        }
        else
        {
            if (command.ExpectedRowVersion is { Length: > 0 })
            {
                if (!existingTarget.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ConcurrencyConflict<AnalyticsKpiTargetSnapshot>();
                }

                context.Entry(existingTarget).Property(t => t.RowVersion).OriginalValue = command.ExpectedRowVersion;
            }

            beforeState = new
            {
                existingTarget.Id,
                existingTarget.KpiCode,
                existingTarget.Direction,
                existingTarget.TargetValue,
                existingTarget.WarningThreshold,
                existingTarget.CriticalThreshold
            };
            existingTarget.Direction = (byte)command.Direction;
            existingTarget.TargetValue = command.TargetValue;
            existingTarget.WarningThreshold = command.WarningThreshold;
            existingTarget.CriticalThreshold = command.CriticalThreshold;
            existingTarget.Notes = ComplianceRules.RedactSensitiveText(normalizedNotes);
            existingTarget.UpdatedByUserId = actor.UserId;
            existingTarget.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;
            existingTarget.CommandId = command.CommandId;
            entity = existingTarget;
            auditEventType = "ANALYTICS_KPI_TARGET_UPDATED";
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsKpiTargetSnapshot>();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsKpiTargetSnapshot>(
                AnalyticsIssueCodes.Conflict,
                "An active KPI target conflict occurred for this fiscal year and KPI code.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeUpsertKpiTarget,
            TargetTypeKpiTarget,
            entity.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            auditEventType,
            TargetTypeKpiTarget,
            entity.Id,
            reason: normalizedNotes,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.FiscalYearId,
                entity.KpiCode,
                entity.Direction,
                entity.TargetValue,
                entity.WarningThreshold,
                entity.CriticalThreshold,
                entity.Status
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapKpiTarget(entity));
    }

    public async Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
        AnalyticsActor actor,
        long targetId,
        ArchiveAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.AnalyticsKpiTargets
            .SingleOrDefaultAsync(t => t.CompanyId == actor.CompanyId && t.Id == targetId, cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<AnalyticsKpiTargetSnapshot>();
        }

        if (entity.Status == (byte)AnalyticsKpiTargetStatus.Archived)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsKpiTargetSnapshot>(
                AnalyticsIssueCodes.TargetAlreadyArchived,
                "The KPI target is already archived.");
        }

        if (!entity.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsKpiTargetSnapshot>();
        }

        var normalizedNotes = NormalizeOptional(command.Notes);
        var beforeState = new { entity.Id, entity.KpiCode, entity.Status };

        entity.Status = (byte)AnalyticsKpiTargetStatus.Archived;
        if (normalizedNotes is not null)
        {
            entity.Notes = ComplianceRules.RedactSensitiveText(normalizedNotes);
        }

        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;

        AddRedactedAuditEvent(
            context,
            actor,
            "ANALYTICS_KPI_TARGET_ARCHIVED",
            TargetTypeKpiTarget,
            entity.Id,
            reason: normalizedNotes,
            before: beforeState,
            after: new { entity.Id, entity.KpiCode, entity.Status });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsKpiTargetSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapKpiTarget(entity));
    }

    public async Task<IReadOnlyList<AnalyticsSavedReportSnapshot>> ListSavedReportsAsync(
        long companyId,
        AnalyticsSavedReportQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();

        var q = context.AnalyticsSavedReports
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (query.Kind.HasValue)
        {
            var kindByte = (byte)query.Kind.Value;
            q = q.Where(r => r.Kind == kindByte);
        }

        if (query.Status.HasValue)
        {
            var statusByte = (byte)query.Status.Value;
            q = q.Where(r => r.Status == statusByte);
        }

        var rows = await q
            .OrderBy(r => r.ReportCode)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapSavedReport).ToArray();
    }

    public async Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
        AnalyticsActor actor,
        SaveAnalyticsReportDefinitionCommand command,
        string canonicalDefinitionJson,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.ReportCode.Trim();
        var normalizedNameEn = command.NameEn.Trim();
        var normalizedNameAr = command.NameAr.Trim();
        var normalizedDescription = NormalizeOptional(command.Description);

        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeSaveReportDefinition,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
            normalizedCode,
            normalizedNameEn,
            normalizedNameAr,
            ((byte)command.Kind).ToString(CultureInfo.InvariantCulture),
            canonicalDefinitionJson,
            command.IsShared ? "1" : "0",
            normalizedDescription ?? string.Empty));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == actor.CompanyId && c.CommandId == command.CommandId,
                cancellationToken);

        if (existingCommand is not null)
        {
            var replayError = ValidateIdempotentReplay<AnalyticsSavedReportSnapshot>(
                existingCommand,
                CommandTypeSaveReportDefinition,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.AnalyticsSavedReports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    r => r.CompanyId == actor.CompanyId && r.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null ? NotFound<AnalyticsSavedReportSnapshot>() : Success(MapSavedReport(replayed));
        }

        var existingReport = await context.AnalyticsSavedReports
            .SingleOrDefaultAsync(
                r => r.CompanyId == actor.CompanyId && r.ReportCode == normalizedCode,
                cancellationToken);

        if (existingReport is not null && existingReport.Status == (byte)AnalyticsSavedReportStatus.Locked)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsSavedReportSnapshot>(
                AnalyticsIssueCodes.ReportAlreadyLocked,
                "A locked saved report definition cannot be modified.");
        }

        object? beforeState = null;
        string auditEventType;
        AnalyticsSavedReport entity;

        if (existingReport is null)
        {
            entity = new AnalyticsSavedReport
            {
                CompanyId = actor.CompanyId,
                ReportCode = normalizedCode,
                NameEn = normalizedNameEn,
                NameAr = normalizedNameAr,
                Kind = (byte)command.Kind,
                Status = (byte)AnalyticsSavedReportStatus.Active,
                DefinitionJson = canonicalDefinitionJson,
                IsShared = command.IsShared,
                Description = ComplianceRules.RedactSensitiveText(normalizedDescription),
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                CommandId = command.CommandId
            };
            context.AnalyticsSavedReports.Add(entity);
            auditEventType = "ANALYTICS_SAVED_REPORT_CREATED";
        }
        else
        {
            if (command.ExpectedRowVersion is { Length: > 0 })
            {
                if (!existingReport.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ConcurrencyConflict<AnalyticsSavedReportSnapshot>();
                }

                context.Entry(existingReport).Property(r => r.RowVersion).OriginalValue = command.ExpectedRowVersion;
            }

            beforeState = new
            {
                existingReport.Id,
                existingReport.ReportCode,
                existingReport.NameEn,
                existingReport.Kind,
                existingReport.IsShared
            };
            existingReport.NameEn = normalizedNameEn;
            existingReport.NameAr = normalizedNameAr;
            existingReport.Kind = (byte)command.Kind;
            existingReport.DefinitionJson = canonicalDefinitionJson;
            existingReport.IsShared = command.IsShared;
            existingReport.Description = ComplianceRules.RedactSensitiveText(normalizedDescription);
            existingReport.UpdatedByUserId = actor.UserId;
            existingReport.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;
            existingReport.CommandId = command.CommandId;
            entity = existingReport;
            auditEventType = "ANALYTICS_SAVED_REPORT_UPDATED";
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsSavedReportSnapshot>();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsSavedReportSnapshot>(
                AnalyticsIssueCodes.Conflict,
                "A saved report with this report code already exists.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeSaveReportDefinition,
            TargetTypeSavedReport,
            entity.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            auditEventType,
            TargetTypeSavedReport,
            entity.Id,
            reason: normalizedDescription,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.ReportCode,
                entity.NameEn,
                entity.Kind,
                entity.Status,
                entity.IsShared
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapSavedReport(entity));
    }

    public async Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
        AnalyticsActor actor,
        long reportId,
        LockAnalyticsSavedReportCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.AnalyticsSavedReports
            .SingleOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.Id == reportId, cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<AnalyticsSavedReportSnapshot>();
        }

        if (entity.Status == (byte)AnalyticsSavedReportStatus.Locked)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsSavedReportSnapshot>(
                AnalyticsIssueCodes.ReportAlreadyLocked,
                "The saved report is already locked.");
        }

        if (!entity.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsSavedReportSnapshot>();
        }

        var beforeState = new { entity.Id, entity.ReportCode, entity.Status };
        entity.Status = (byte)AnalyticsSavedReportStatus.Locked;
        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;

        AddRedactedAuditEvent(
            context,
            actor,
            "ANALYTICS_SAVED_REPORT_LOCKED",
            TargetTypeSavedReport,
            entity.Id,
            reason: null,
            before: beforeState,
            after: new { entity.Id, entity.ReportCode, entity.Status });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<AnalyticsSavedReportSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapSavedReport(entity));
    }

    public async Task<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>> ListManagementPacksAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var packs = await context.AnalyticsManagementPacks
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .OrderByDescending(p => p.GeneratedAtUtc)
            .ThenByDescending(p => p.Id)
            .ToArrayAsync(cancellationToken);

        return packs.Select(MapPackSummary).ToArray();
    }

    public async Task<AnalyticsManagementPackDetailSnapshot?> GetManagementPackAsync(
        long companyId,
        long packId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var pack = await context.AnalyticsManagementPacks
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.CompanyId == companyId && p.Id == packId, cancellationToken);

        return pack is null
            ? null
            : new AnalyticsManagementPackDetailSnapshot(MapPackSummary(pack), pack.ManifestJson);
    }

    public async Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
        AnalyticsActor actor,
        GenerateAnalyticsManagementPackCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedTitleEn = NormalizeOptional(command.TitleEn);
        var normalizedTitleAr = NormalizeOptional(command.TitleAr);
        var normalizedNotes = NormalizeOptional(command.Notes);

        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeGenerateManagementPack,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
            command.FiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            command.AccountingPeriodId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            command.AsOfDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            normalizedTitleEn ?? string.Empty,
            normalizedTitleAr ?? string.Empty,
            normalizedNotes ?? string.Empty));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == actor.CompanyId && c.CommandId == command.CommandId,
                cancellationToken);

        if (existingCommand is not null)
        {
            var replayError = ValidateIdempotentReplay<AnalyticsManagementPackDetailSnapshot>(
                existingCommand,
                CommandTypeGenerateManagementPack,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.AnalyticsManagementPacks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    p => p.CompanyId == actor.CompanyId && p.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null
                ? NotFound<AnalyticsManagementPackDetailSnapshot>()
                : Success(new AnalyticsManagementPackDetailSnapshot(MapPackSummary(replayed), replayed.ManifestJson));
        }

        var generatedAtUtc = actor.OccurredAtUtc.UtcDateTime;
        var scorecardResult = await ComputeScorecardInternalAsync(
            context,
            actor.CompanyId,
            new AnalyticsScorecardQuery(command.FiscalYearId, command.AccountingPeriodId, command.AsOfDate),
            generatedAtUtc,
            cancellationToken);

        if (scorecardResult.Status != AnalyticsOperationStatus.Success || scorecardResult.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AnalyticsResult<AnalyticsManagementPackDetailSnapshot>(
                scorecardResult.Status,
                null,
                scorecardResult.Issues);
        }

        var scorecard = scorecardResult.Value;
        var trendResult = await ComputeMultiPeriodTrendInternalAsync(
            context,
            actor.CompanyId,
            new AnalyticsTrendQuery(scorecard.FiscalYearId),
            generatedAtUtc,
            cancellationToken);

        if (trendResult.Status != AnalyticsOperationStatus.Success || trendResult.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AnalyticsResult<AnalyticsManagementPackDetailSnapshot>(
                trendResult.Status,
                null,
                trendResult.Issues);
        }

        var trend = trendResult.Value;
        var existingCount = await context.AnalyticsManagementPacks
            .AsNoTracking()
            .CountAsync(p => p.CompanyId == actor.CompanyId, cancellationToken);

        var packCode = string.Create(
            CultureInfo.InvariantCulture,
            $"BIPK-{scorecard.AsOfDate:yyyyMMdd}-{existingCount + 1:D4}");

        var titleEn = normalizedTitleEn ?? $"Executive BI Management Pack ({scorecard.FiscalYearCode})";
        var titleAr = normalizedTitleAr ?? $"حزمة التقارير الإدارية التنفيذية ({scorecard.FiscalYearCode})";

        var manifestPayload = new
        {
            PackCode = packCode,
            CompanyId = actor.CompanyId,
            scorecard.FiscalYearId,
            scorecard.FiscalYearCode,
            scorecard.AccountingPeriodId,
            scorecard.FromDate,
            scorecard.AsOfDate,
            TitleEn = titleEn,
            TitleAr = titleAr,
            IsStatutoryStatement = false,
            IndicatorClassification = AnalyticsRules.OperationalIndicatorClassification,
            DisclaimerEn = AnalyticsRules.NonStatutoryDisclaimerEn,
            DisclaimerAr = AnalyticsRules.NonStatutoryDisclaimerAr,
            GeneratedAtUtc = generatedAtUtc,
            GeneratedByUserId = actor.UserId,
            Scorecard = scorecard,
            Trend = trend
        };

        var manifestJson = JsonSerializer.Serialize(manifestPayload, CanonicalJsonOptions);
        var manifestSha256 = AnalyticsRules.ComputeManifestHashSha256(manifestJson);

        var pack = new AnalyticsManagementPack
        {
            CompanyId = actor.CompanyId,
            PackCode = packCode,
            FiscalYearId = scorecard.FiscalYearId,
            AccountingPeriodId = scorecard.AccountingPeriodId,
            AsOfDate = scorecard.AsOfDate,
            TitleEn = titleEn,
            TitleAr = titleAr,
            KpiCount = scorecard.Kpis.Count,
            WarningCount = scorecard.WarningCount,
            CriticalCount = scorecard.CriticalCount,
            ManifestJson = manifestJson,
            ManifestSha256 = manifestSha256,
            GeneratedByUserId = actor.UserId,
            GeneratedAtUtc = generatedAtUtc,
            Notes = ComplianceRules.RedactSensitiveText(normalizedNotes),
            CommandId = command.CommandId
        };

        context.AnalyticsManagementPacks.Add(pack);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AnalyticsManagementPackDetailSnapshot>(
                AnalyticsIssueCodes.Conflict,
                "A management pack conflict occurred for this pack code or command.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeGenerateManagementPack,
            TargetTypeManagementPack,
            pack.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            "ANALYTICS_MANAGEMENT_PACK_GENERATED",
            TargetTypeManagementPack,
            pack.Id,
            reason: normalizedNotes,
            before: null,
            after: new
            {
                pack.Id,
                pack.PackCode,
                pack.FiscalYearId,
                pack.AsOfDate,
                pack.KpiCount,
                pack.WarningCount,
                pack.CriticalCount,
                ManifestSha256 = ToLowerHex(pack.ManifestSha256)
            },
            payloadHash: pack.ManifestSha256);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(new AnalyticsManagementPackDetailSnapshot(MapPackSummary(pack), pack.ManifestJson));
    }

    public async Task<AnalyticsManagementPackVerificationSnapshot?> VerifyManagementPackAsync(
        long companyId,
        long packId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var pack = await context.AnalyticsManagementPacks
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.CompanyId == companyId && p.Id == packId, cancellationToken);

        if (pack is null)
        {
            return null;
        }

        var expectedHex = ToLowerHex(pack.ManifestSha256);
        string computedHex;
        bool isValid;
        string? failureReason = null;

        if (string.IsNullOrWhiteSpace(pack.ManifestJson))
        {
            computedHex = string.Empty;
            isValid = false;
            failureReason = "Stored management pack manifest JSON is empty.";
        }
        else
        {
            var computedBytes = AnalyticsRules.ComputeManifestHashSha256(pack.ManifestJson);
            computedHex = ToLowerHex(computedBytes);
            isValid = AnalyticsRules.VerifyManifestHash(pack.ManifestJson, pack.ManifestSha256);
            if (!isValid)
            {
                failureReason = "Computed SHA-256 hash does not match the stored management pack manifest hash.";
            }
        }

        return new AnalyticsManagementPackVerificationSnapshot(
            PackId: pack.Id,
            CompanyId: pack.CompanyId,
            PackCode: pack.PackCode,
            IsManifestHashValid: isValid,
            ExpectedManifestSha256Hex: expectedHex,
            ComputedManifestSha256Hex: computedHex,
            VerifiedAtUtc: verifiedAtUtc,
            FailureReason: failureReason);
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

    private static AnalyticsKpiTargetSnapshot MapKpiTarget(AnalyticsKpiTarget entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.FiscalYearId,
            entity.KpiCode,
            (AnalyticsKpiDirection)entity.Direction,
            entity.TargetValue,
            entity.WarningThreshold,
            entity.CriticalThreshold,
            (AnalyticsKpiTargetStatus)entity.Status,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            entity.CommandId,
            entity.RowVersion.ToArray());

    private static AnalyticsSavedReportSnapshot MapSavedReport(AnalyticsSavedReport entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.ReportCode,
            entity.NameEn,
            entity.NameAr,
            (AnalyticsSavedReportKind)entity.Kind,
            (AnalyticsSavedReportStatus)entity.Status,
            entity.DefinitionJson,
            entity.IsShared,
            entity.Description,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            entity.CommandId,
            entity.RowVersion.ToArray());

    private static AnalyticsManagementPackSummarySnapshot MapPackSummary(AnalyticsManagementPack entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.PackCode,
            entity.FiscalYearId,
            entity.AccountingPeriodId,
            entity.AsOfDate,
            entity.TitleEn,
            entity.TitleAr,
            entity.KpiCount,
            entity.WarningCount,
            entity.CriticalCount,
            ToLowerHex(entity.ManifestSha256),
            entity.GeneratedByUserId,
            entity.GeneratedAtUtc,
            entity.Notes,
            entity.CommandId);

    private static AnalyticsResult<T>? ValidateIdempotentReplay<T>(
        CommandExecution existing,
        string expectedCommandType,
        byte[] expectedRequestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.AsSpan().SequenceEqual(expectedRequestHash))
        {
            return Conflict<T>(
                AnalyticsIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with a different analytics request payload.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            return Conflict<T>(
                AnalyticsIssueCodes.CommandInProgress,
                "The analytics command is currently in progress.");
        }

        return null;
    }

    private static void AddCommandExecution(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        string commandType,
        string targetEntityType,
        long targetEntityId,
        byte[] requestHash,
        long userId,
        DateTimeOffset occurredAtUtc)
    {
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });
    }

    private static void AddRedactedAuditEvent(
        LedgerFlowDbContext context,
        AnalyticsActor actor,
        string eventType,
        string entityType,
        long? entityId,
        string? reason,
        object? before,
        object after,
        byte[]? payloadHash = null)
    {
        var beforeJson = before is null
            ? null
            : ComplianceRules.RedactSensitiveJson(JsonSerializer.Serialize(before, CanonicalJsonOptions));
        var afterJson = ComplianceRules.RedactSensitiveJson(JsonSerializer.Serialize(after, CanonicalJsonOptions));
        var redactedReason = ComplianceRules.RedactSensitiveText(reason);
        var computedHash = payloadHash ?? ComputeSha256Bytes(afterJson ?? string.Empty);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc.UtcDateTime,
            ClientMachine = actor.ClientMachine,
            CorrelationId = actor.CorrelationId,
            Reason = redactedReason,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            PayloadHash = computedHash
        });
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] ComputeSha256Bytes(string text) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(text));

    private static string ToLowerHex(byte[] bytes) =>
        bytes.Length == 0 ? string.Empty : Convert.ToHexString(bytes).ToLowerInvariant();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static AnalyticsResult<T> Success<T>(T value) =>
        new(AnalyticsOperationStatus.Success, value, []);

    private static AnalyticsResult<T> NotFound<T>() =>
        new(AnalyticsOperationStatus.NotFound, default,
            [new AnalyticsIssue(AnalyticsIssueCodes.ResourceNotFound, "Requested analytics resource was not found.")]);

    private static AnalyticsResult<T> ValidationFailed<T>(string code, string message) =>
        new(AnalyticsOperationStatus.ValidationFailed, default, [new AnalyticsIssue(code, message)]);

    private static AnalyticsResult<T> Conflict<T>(string code, string message) =>
        new(AnalyticsOperationStatus.Conflict, default, [new AnalyticsIssue(code, message)]);

    private static AnalyticsResult<T> ConcurrencyConflict<T>() =>
        new(AnalyticsOperationStatus.ConcurrencyConflict, default,
            [new AnalyticsIssue(AnalyticsIssueCodes.ConcurrencyConflict, "The analytics record was modified concurrently.")]);

    private sealed record DimensionMeta(long Id, string Code, string NameEn, string? NameAr);
}
