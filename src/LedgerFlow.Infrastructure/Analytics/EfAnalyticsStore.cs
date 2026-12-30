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

public sealed partial class EfAnalyticsStore : IAnalyticsStore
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
