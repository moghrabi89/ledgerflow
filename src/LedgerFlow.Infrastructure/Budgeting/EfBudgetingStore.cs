using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Budgeting;

public sealed partial class EfBudgetingStore : IBudgetingStore
{
    public const string ResourceNotFoundErrorCode = "BUDGET_RESOURCE_NOT_FOUND";
    public const string InvalidStateErrorCode = "BUDGET_INVALID_STATE";
    public const string InvalidDimensionErrorCode = "BUDGET_INVALID_DIMENSION";
    public const string InvalidPeriodErrorCode = "BUDGET_INVALID_PERIOD";
    public const string CommandIdReuseMismatchErrorCode = "BUDGET_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "BUDGET_COMMAND_IN_PROGRESS";
    public const string ConcurrencyConflictErrorCode = "BUDGET_CONCURRENCY_CONFLICT";
    public const string ContentDriftErrorCode = "BUDGET_CONTENT_DRIFT";

    private const string CommandTypeCreateVersionDraft = "CreateBudgetVersionDraft";
    private const string CommandTypeReplaceVersionLines = "ReplaceBudgetVersionLines";
    private const string CommandTypeApproveVersion = "ApproveBudgetVersion";
    private const string CommandTypeLockVersion = "LockBudgetVersion";
    private const string CommandTypeCreateRevisionDraft = "CreateBudgetRevisionDraft";
    private const string CommandTypeApproveRevision = "ApproveBudgetRevision";

    private const string TargetTypeBudgetVersion = "BudgetVersion";
    private const string TargetTypeBudgetRevision = "BudgetRevision";

    private const string AuditEventVersionCreated = "BUDGET_VERSION_CREATED";
    private const string AuditEventVersionUpdated = "BUDGET_VERSION_UPDATED";
    private const string AuditEventVersionApproved = "BUDGET_VERSION_APPROVED";
    private const string AuditEventVersionLocked = "BUDGET_VERSION_LOCKED";
    private const string AuditEventRevisionCreated = "BUDGET_REVISION_CREATED";
    private const string AuditEventRevisionApproved = "BUDGET_REVISION_APPROVED";

    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfBudgetingStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfBudgetingStore(DbContextOptions<LedgerFlowDbContext> options)
        : this(() => new LedgerFlowDbContext(options))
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

    private EfBudgetingStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public async Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
        long companyId,
        long? fiscalYearId,
        string? budgetCode,
        BudgetVersionStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var query = context.BudgetVersions
            .AsNoTracking()
            .Where(v => v.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(v => v.FiscalYearId == fiscalYearId.Value);
        }

        if (!string.IsNullOrWhiteSpace(budgetCode))
        {
            var normalizedCode = budgetCode.Trim();
            query = query.Where(v => v.BudgetCode == normalizedCode);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(v => v.Status == statusByte);
        }

        var versions = await query
            .OrderByDescending(v => v.CreatedAtUtc)
            .ThenByDescending(v => v.VersionNumber)
            .ToArrayAsync(cancellationToken);

        if (versions.Length == 0)
        {
            return [];
        }

        var fyIds = versions.Select(v => v.FiscalYearId).Distinct().ToArray();
        var fyCodesById = await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fyIds.Contains(fy.Id))
            .ToDictionaryAsync(fy => fy.Id, fy => fy.Code, cancellationToken);

        var versionIds = versions.Select(v => v.Id).ToArray();
        var approvedStatus = (byte)BudgetRevisionStatus.Approved;
        var revisionDeltasByVersion = await context.BudgetRevisions
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && versionIds.Contains(r.BudgetVersionId) && r.Status == approvedStatus)
            .GroupBy(r => r.BudgetVersionId)
            .Select(g => new { BudgetVersionId = g.Key, NetDelta = g.Sum(r => r.NetDeltaAmount) })
            .ToDictionaryAsync(x => x.BudgetVersionId, x => x.NetDelta, cancellationToken);

        return versions
            .Select(v => MapVersionSummary(
                v,
                fyCodesById,
                revisionDeltasByVersion.GetValueOrDefault(v.Id, 0m),
                company.CurrencyScale))
            .ToArray();
    }

    public async Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var version = await context.BudgetVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.CompanyId == companyId && v.Id == budgetVersionId,
                cancellationToken);

        if (version is null)
        {
            return null;
        }

        return await BuildVersionDetailAsync(context, companyId, version, cancellationToken);
    }

    public async Task<BudgetVersionApprovalWorkflowContext?> GetVersionApprovalWorkflowContextAsync(
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var version = await context.BudgetVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.CompanyId == companyId && v.Id == budgetVersionId,
                cancellationToken);

        if (version is null)
        {
            return null;
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var fiscalYear = await LoadFiscalYearOrThrowAsync(context, companyId, version.FiscalYearId, cancellationToken);
        var domainLines = await LoadBudgetLinesAsDomainInputsAsync(context, companyId, version.Id, cancellationToken);
        var sha256 = BudgetingRules.ComputeVersionSha256(
            version.BudgetCode,
            version.VersionNumber,
            (BudgetVersionKind)version.Kind,
            fiscalYear.StartDate.Year,
            domainLines,
            company.CurrencyScale);

        return new BudgetVersionApprovalWorkflowContext(
            BudgetVersionId: version.Id,
            BudgetCode: version.BudgetCode,
            VersionNumber: version.VersionNumber,
            Kind: (BudgetVersionKind)version.Kind,
            Status: (BudgetVersionStatus)version.Status,
            ContentSha256: sha256,
            RowVersion: version.RowVersion);
    }

    public async Task<BudgetRevisionApprovalWorkflowContext?> GetRevisionApprovalWorkflowContextAsync(
        long companyId,
        long budgetRevisionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var revision = await context.BudgetRevisions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == budgetRevisionId,
                cancellationToken);

        if (revision is null)
        {
            return null;
        }

        return new BudgetRevisionApprovalWorkflowContext(
            BudgetRevisionId: revision.Id,
            BudgetVersionId: revision.BudgetVersionId,
            RevisionNo: revision.RevisionNo,
            Kind: (BudgetRevisionKind)revision.Kind,
            Status: (BudgetRevisionStatus)revision.Status,
            NetDeltaAmount: revision.NetDeltaAmount,
            RowVersion: revision.RowVersion);
    }

    public async Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
        long companyId,
        CreateBudgetVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.BudgetCode.Trim();
        var normalizedNameEn = command.NameEn.Trim();
        var normalizedNameAr = command.NameAr.Trim();
        var normalizedNotes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim();

        var requestHash = ComputeRequestHash(
            JsonSerializer.Serialize(new
            {
                commandType = CommandTypeCreateVersionDraft,
                companyId,
                command.FiscalYearId,
                budgetCode = normalizedCode,
                nameEn = normalizedNameEn,
                nameAr = normalizedNameAr,
                kind = (byte)command.Kind,
                command.WarningThresholdPercent,
                command.ExceededThresholdPercent,
                notes = normalizedNotes,
                lines = command.Lines,
                annualAllocations = command.AnnualAllocations
            }, PayloadJsonOptions));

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeCreateVersionDraft, requestHash);
            return await LoadVersionDetailOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var fiscalYear = await LoadFiscalYearOrThrowAsync(context, companyId, command.FiscalYearId, cancellationToken);
        var periods = await LoadFiscalYearPeriodsAsync(context, companyId, fiscalYear.Id, cancellationToken);

        var resolvedLines = await ResolveAndValidateDraftLinesAsync(
            context,
            companyId,
            periods,
            command.Lines,
            command.AnnualAllocations,
            company.CurrencyScale,
            cancellationToken);

        var existingSeries = await LockVersionSeriesAsync(context, companyId, normalizedCode, cancellationToken);
        var nextVersionNumber = existingSeries.Length == 0
            ? 1
            : existingSeries.Max(v => v.VersionNumber) + 1;

        var totalPlanned = CurrencyRules.RoundMonetary(
            resolvedLines.Sum(l => l.PlannedAmount),
            company.CurrencyScale);

        var versionRecord = new BudgetVersionRecord
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYear.Id,
            BudgetCode = normalizedCode,
            NameEn = normalizedNameEn,
            NameAr = normalizedNameAr,
            Kind = (byte)command.Kind,
            VersionNumber = nextVersionNumber,
            Status = (byte)BudgetVersionStatus.Draft,
            WarningThresholdPercent = command.WarningThresholdPercent,
            ExceededThresholdPercent = command.ExceededThresholdPercent,
            TotalPlannedAmount = totalPlanned,
            ContentSha256 = null,
            Notes = normalizedNotes,
            WorkflowApprovalRequestId = null,
            CommandId = command.CommandId,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            ApprovedByUserId = null,
            ApprovedAtUtc = null,
            LockedByUserId = null,
            LockedAtUtc = null,
            SupersededAtUtc = null
        };

        context.BudgetVersions.Add(versionRecord);
        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);

        if (resolvedLines.Count > 0)
        {
            var lineRecords = resolvedLines
                .Select(l => new BudgetLineRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = versionRecord.Id,
                    AccountId = l.AccountId,
                    AccountingPeriodId = l.AccountingPeriodId,
                    BranchId = l.Dimensions.BranchId,
                    DepartmentId = l.Dimensions.DepartmentId,
                    CostCenterId = l.Dimensions.CostCenterId,
                    ProjectId = l.Dimensions.ProjectId,
                    ProfitCenterId = l.Dimensions.ProfitCenterId,
                    DimensionKey = l.DimensionKey,
                    PlannedAmount = l.PlannedAmount,
                    Notes = l.Notes
                })
                .ToArray();

            context.BudgetLines.AddRange(lineRecords);
        }

        var afterJson = JsonSerializer.Serialize(new
        {
            versionRecord.Id,
            versionRecord.FiscalYearId,
            versionRecord.BudgetCode,
            versionRecord.VersionNumber,
            kind = ((BudgetVersionKind)versionRecord.Kind).ToString(),
            status = BudgetVersionStatus.Draft.ToString(),
            versionRecord.TotalPlannedAmount,
            lineCount = resolvedLines.Count
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeCreateVersionDraft,
            TargetTypeBudgetVersion,
            versionRecord.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventVersionCreated,
            TargetTypeBudgetVersion,
            versionRecord.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadVersionDetailOrThrowAsync(context, companyId, versionRecord.Id, cancellationToken);
    }

    public async Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
        long companyId,
        ReplaceBudgetVersionLinesCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedNotes = command.Notes is null
            ? null
            : string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim();

        var requestHash = ComputeRequestHash(
            JsonSerializer.Serialize(new
            {
                commandType = CommandTypeReplaceVersionLines,
                companyId,
                command.BudgetVersionId,
                command.ExpectedRowVersion,
                notes = normalizedNotes,
                lines = command.Lines,
                annualAllocations = command.AnnualAllocations
            }, PayloadJsonOptions));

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeReplaceVersionLines, requestHash);
            return await LoadVersionDetailOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var version = await LockVersionByIdAsync(context, companyId, command.BudgetVersionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {command.BudgetVersionId} was not found.");

        EnsureExpectedRowVersion(version.RowVersion, command.ExpectedRowVersion, TargetTypeBudgetVersion);

        if (version.Status != (byte)BudgetVersionStatus.Draft)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Budget version {version.Id} is in status '{(BudgetVersionStatus)version.Status}' and can only be edited while in Draft status.");
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var periods = await LoadFiscalYearPeriodsAsync(context, companyId, version.FiscalYearId, cancellationToken);

        var resolvedLines = await ResolveAndValidateDraftLinesAsync(
            context,
            companyId,
            periods,
            command.Lines,
            command.AnnualAllocations,
            company.CurrencyScale,
            cancellationToken);

        var beforeTotal = version.TotalPlannedAmount;
        var existingLines = await context.BudgetLines
            .Where(l => l.CompanyId == companyId && l.BudgetVersionId == version.Id)
            .ToArrayAsync(cancellationToken);

        if (existingLines.Length > 0)
        {
            context.BudgetLines.RemoveRange(existingLines);
            await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);
        }

        if (resolvedLines.Count > 0)
        {
            var newLineRecords = resolvedLines
                .Select(l => new BudgetLineRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = version.Id,
                    AccountId = l.AccountId,
                    AccountingPeriodId = l.AccountingPeriodId,
                    BranchId = l.Dimensions.BranchId,
                    DepartmentId = l.Dimensions.DepartmentId,
                    CostCenterId = l.Dimensions.CostCenterId,
                    ProjectId = l.Dimensions.ProjectId,
                    ProfitCenterId = l.Dimensions.ProfitCenterId,
                    DimensionKey = l.DimensionKey,
                    PlannedAmount = l.PlannedAmount,
                    Notes = l.Notes
                })
                .ToArray();

            context.BudgetLines.AddRange(newLineRecords);
        }

        var newTotal = CurrencyRules.RoundMonetary(
            resolvedLines.Sum(l => l.PlannedAmount),
            company.CurrencyScale);

        version.TotalPlannedAmount = newTotal;
        version.ContentSha256 = null;
        if (command.Notes is not null)
        {
            version.Notes = normalizedNotes;
        }

        var beforeJson = JsonSerializer.Serialize(new
        {
            version.Id,
            totalPlannedAmount = beforeTotal,
            lineCount = existingLines.Length
        }, PayloadJsonOptions);

        var afterJson = JsonSerializer.Serialize(new
        {
            version.Id,
            totalPlannedAmount = newTotal,
            lineCount = resolvedLines.Count,
            status = BudgetVersionStatus.Draft.ToString()
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeReplaceVersionLines,
            TargetTypeBudgetVersion,
            version.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventVersionUpdated,
            TargetTypeBudgetVersion,
            version.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadVersionDetailOrThrowAsync(context, companyId, version.Id, cancellationToken);
    }

    public async Task<BudgetVersionDetailDto> ApproveVersionAsync(
        long companyId,
        ApproveBudgetVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        string? expectedContentSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            $"{CommandTypeApproveVersion}|{companyId}|{command.BudgetVersionId}|{command.ExpectedRowVersion ?? string.Empty}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{normalizedReason ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeApproveVersion, requestHash);
            return await LoadVersionDetailOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var version = await LockVersionByIdAsync(context, companyId, command.BudgetVersionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {command.BudgetVersionId} was not found.");

        EnsureExpectedRowVersion(version.RowVersion, command.ExpectedRowVersion, TargetTypeBudgetVersion);

        if (version.Status != (byte)BudgetVersionStatus.Draft)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Budget version {version.Id} is in status '{(BudgetVersionStatus)version.Status}' and can only be approved from Draft status.");
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var fiscalYear = await LoadFiscalYearOrThrowAsync(context, companyId, version.FiscalYearId, cancellationToken);
        var domainLines = await LoadBudgetLinesAsDomainInputsAsync(context, companyId, version.Id, cancellationToken);

        BudgetingRules.ValidateBudgetLines(domainLines, company.CurrencyScale);

        var contentSha256 = BudgetingRules.ComputeVersionSha256(
            version.BudgetCode,
            version.VersionNumber,
            (BudgetVersionKind)version.Kind,
            fiscalYear.StartDate.Year,
            domainLines,
            company.CurrencyScale);

        if (!string.IsNullOrWhiteSpace(expectedContentSha256) &&
            !string.Equals(contentSha256, expectedContentSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new BudgetingDomainException(
                ContentDriftErrorCode,
                $"Budget version {version.Id} content drifted between workflow preview ({expectedContentSha256.Trim()}) and approval ({contentSha256}).");
        }

        var totalPlanned = CurrencyRules.RoundMonetary(
            domainLines.Sum(l => l.PlannedAmount),
            company.CurrencyScale);

        var series = await LockVersionSeriesAsync(
            context,
            companyId,
            version.BudgetCode,
            version.FiscalYearId,
            version.Kind,
            cancellationToken);
        var supersededVersionIds = new List<long>();
        foreach (var prior in series.Where(v =>
                     v.Id != version.Id &&
                     v.FiscalYearId == version.FiscalYearId &&
                     v.Kind == version.Kind &&
                     (v.Status == (byte)BudgetVersionStatus.Approved ||
                      v.Status == (byte)BudgetVersionStatus.Locked)))
        {
            prior.Status = (byte)BudgetVersionStatus.Superseded;
            prior.SupersededAtUtc = occurredAtUtc;
            supersededVersionIds.Add(prior.Id);
        }

        var beforeJson = JsonSerializer.Serialize(new
        {
            version.Id,
            status = BudgetVersionStatus.Draft.ToString(),
            version.TotalPlannedAmount
        }, PayloadJsonOptions);

        version.TotalPlannedAmount = totalPlanned;
        version.ContentSha256 = contentSha256;
        version.Status = (byte)BudgetVersionStatus.Approved;
        version.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
        version.ApprovedByUserId = userId;
        version.ApprovedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            version.Id,
            version.BudgetCode,
            version.VersionNumber,
            status = BudgetVersionStatus.Approved.ToString(),
            version.TotalPlannedAmount,
            version.ContentSha256,
            version.WorkflowApprovalRequestId,
            supersededVersionIds
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeApproveVersion,
            TargetTypeBudgetVersion,
            version.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventVersionApproved,
            TargetTypeBudgetVersion,
            version.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            normalizedReason,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadVersionDetailOrThrowAsync(context, companyId, version.Id, cancellationToken);
    }

    public async Task<BudgetVersionDetailDto> LockVersionAsync(
        long companyId,
        LockBudgetVersionCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            $"{CommandTypeLockVersion}|{companyId}|{command.BudgetVersionId}|{command.ExpectedRowVersion ?? string.Empty}|{normalizedReason ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeLockVersion, requestHash);
            return await LoadVersionDetailOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var version = await LockVersionByIdAsync(context, companyId, command.BudgetVersionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {command.BudgetVersionId} was not found.");

        EnsureExpectedRowVersion(version.RowVersion, command.ExpectedRowVersion, TargetTypeBudgetVersion);

        if (version.Status != (byte)BudgetVersionStatus.Approved)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Budget version {version.Id} is in status '{(BudgetVersionStatus)version.Status}' and can only be locked from Approved status.");
        }

        var beforeJson = JsonSerializer.Serialize(new
        {
            version.Id,
            status = BudgetVersionStatus.Approved.ToString()
        }, PayloadJsonOptions);

        version.Status = (byte)BudgetVersionStatus.Locked;
        version.LockedByUserId = userId;
        version.LockedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            version.Id,
            version.BudgetCode,
            version.VersionNumber,
            status = BudgetVersionStatus.Locked.ToString(),
            version.LockedByUserId,
            version.LockedAtUtc
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeLockVersion,
            TargetTypeBudgetVersion,
            version.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventVersionLocked,
            TargetTypeBudgetVersion,
            version.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            normalizedReason,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadVersionDetailOrThrowAsync(context, companyId, version.Id, cancellationToken);
    }

    private static async Task<IReadOnlyList<ResolvedDraftLine>> ResolveAndValidateDraftLinesAsync(
        LedgerFlowDbContext context,
        long companyId,
        AccountingPeriod[] orderedPeriods,
        IReadOnlyList<BudgetLineDraftInput>? explicitLines,
        IReadOnlyList<AnnualBudgetAllocationInput>? annualAllocations,
        byte scale,
        CancellationToken cancellationToken)
    {
        var combined = new List<BudgetLineDraftInput>();

        if (annualAllocations is { Count: > 0 })
        {
            if (orderedPeriods.Length == 0)
            {
                throw new BudgetingDomainException(
                    InvalidPeriodErrorCode,
                    "Fiscal year has no configured accounting periods for annual budget allocation.");
            }

            foreach (var alloc in annualAllocations)
            {
                ArgumentNullException.ThrowIfNull(alloc);
                var amounts = BudgetingRules.AllocateAnnualAmount(
                    alloc.AnnualAmount,
                    orderedPeriods.Length,
                    alloc.Method,
                    alloc.CustomWeights,
                    scale);

                for (var i = 0; i < orderedPeriods.Length; i++)
                {
                    combined.Add(new BudgetLineDraftInput(
                        AccountId: alloc.AccountId,
                        AccountingPeriodId: orderedPeriods[i].Id,
                        Dimensions: alloc.Dimensions,
                        PlannedAmount: amounts[i],
                        Notes: alloc.Notes));
                }
            }
        }

        if (explicitLines is { Count: > 0 })
        {
            combined.AddRange(explicitLines);
        }

        if (combined.Count == 0)
        {
            return [];
        }

        var periodsById = orderedPeriods.ToDictionary(p => p.Id);
        var accountIds = combined.Select(l => l.AccountId).Distinct().ToArray();
        var accountsById = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var dimensionSlices = combined
            .Select(l => l.Dimensions ?? BudgetDimensionSlice.Unassigned)
            .ToArray();
        await ValidateActiveDimensionsAsync(context, companyId, dimensionSlices, cancellationToken);

        var domainInputs = new List<BudgetLineInput>(combined.Count);
        var resolved = new List<ResolvedDraftLine>(combined.Count);

        foreach (var item in combined)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (!accountsById.TryGetValue(item.AccountId, out var account))
            {
                throw new BudgetingDomainException(
                    BudgetingRules.InvalidAccountErrorCode,
                    $"Account ID {item.AccountId} was not found for company {companyId}.");
            }

            if (!periodsById.TryGetValue(item.AccountingPeriodId, out var period))
            {
                throw new BudgetingDomainException(
                    InvalidPeriodErrorCode,
                    $"Accounting period ID {item.AccountingPeriodId} does not belong to the budget's fiscal year.");
            }

            var slice = item.Dimensions ?? BudgetDimensionSlice.Unassigned;
            var dimKey = BudgetingRules.BuildDimensionKey(slice);
            var roundedAmount = CurrencyRules.RoundMonetary(item.PlannedAmount, scale);
            var notes = string.IsNullOrWhiteSpace(item.Notes) ? null : item.Notes.Trim();
            if (notes is not null && notes.Length > 500)
            {
                throw new BudgetingDomainException(
                    BudgetingRules.InvalidInputErrorCode,
                    "Budget line notes must not exceed 500 characters.");
            }

            domainInputs.Add(new BudgetLineInput(
                AccountId: account.Id,
                AccountCode: account.Code,
                AccountNameEn: account.NameEn,
                AccountNameAr: account.NameAr ?? account.NameEn,
                AccountClass: (AccountClass)account.AccountClass,
                IsPostingAccount: account.IsPostingAccount,
                IsActive: account.IsActive,
                AccountingPeriodId: period.Id,
                PeriodNo: period.PeriodNo,
                Dimensions: slice,
                PlannedAmount: roundedAmount));

            resolved.Add(new ResolvedDraftLine(
                AccountId: account.Id,
                AccountingPeriodId: period.Id,
                Dimensions: slice,
                DimensionKey: dimKey,
                PlannedAmount: roundedAmount,
                Notes: notes));
        }

        BudgetingRules.ValidateBudgetLines(domainInputs, scale);
        return resolved;
    }

    private static async Task ValidateActiveDimensionsAsync(
        LedgerFlowDbContext context,
        long companyId,
        IReadOnlyList<BudgetDimensionSlice> slices,
        CancellationToken cancellationToken)
    {
        var branchIds = slices.Where(s => s.BranchId.HasValue).Select(s => s.BranchId!.Value).Distinct().ToArray();
        if (branchIds.Length > 0)
        {
            var activeCount = await context.Branches
                .AsNoTracking()
                .CountAsync(b => b.CompanyId == companyId && b.IsActive && branchIds.Contains(b.Id), cancellationToken);
            if (activeCount != branchIds.Length)
            {
                throw new BudgetingDomainException(
                    InvalidDimensionErrorCode,
                    "One or more referenced Branch identifiers do not exist or are inactive.");
            }
        }

        var departmentIds = slices.Where(s => s.DepartmentId.HasValue).Select(s => s.DepartmentId!.Value).Distinct().ToArray();
        if (departmentIds.Length > 0)
        {
            var activeCount = await context.Departments
                .AsNoTracking()
                .CountAsync(d => d.CompanyId == companyId && d.IsActive && departmentIds.Contains(d.Id), cancellationToken);
            if (activeCount != departmentIds.Length)
            {
                throw new BudgetingDomainException(
                    InvalidDimensionErrorCode,
                    "One or more referenced Department identifiers do not exist or are inactive.");
            }
        }

        var costCenterIds = slices.Where(s => s.CostCenterId.HasValue).Select(s => s.CostCenterId!.Value).Distinct().ToArray();
        if (costCenterIds.Length > 0)
        {
            var activeCount = await context.CostCenters
                .AsNoTracking()
                .CountAsync(c => c.CompanyId == companyId && c.IsActive && costCenterIds.Contains(c.Id), cancellationToken);
            if (activeCount != costCenterIds.Length)
            {
                throw new BudgetingDomainException(
                    InvalidDimensionErrorCode,
                    "One or more referenced CostCenter identifiers do not exist or are inactive.");
            }
        }

        var projectIds = slices.Where(s => s.ProjectId.HasValue).Select(s => s.ProjectId!.Value).Distinct().ToArray();
        if (projectIds.Length > 0)
        {
            var activeCount = await context.Projects
                .AsNoTracking()
                .CountAsync(p => p.CompanyId == companyId && p.IsActive && projectIds.Contains(p.Id), cancellationToken);
            if (activeCount != projectIds.Length)
            {
                throw new BudgetingDomainException(
                    InvalidDimensionErrorCode,
                    "One or more referenced Project identifiers do not exist or are inactive.");
            }
        }

        var profitCenterIds = slices.Where(s => s.ProfitCenterId.HasValue).Select(s => s.ProfitCenterId!.Value).Distinct().ToArray();
        if (profitCenterIds.Length > 0)
        {
            var activeCount = await context.ProfitCenters
                .AsNoTracking()
                .CountAsync(p => p.CompanyId == companyId && p.IsActive && profitCenterIds.Contains(p.Id), cancellationToken);
            if (activeCount != profitCenterIds.Length)
            {
                throw new BudgetingDomainException(
                    InvalidDimensionErrorCode,
                    "One or more referenced ProfitCenter identifiers do not exist or are inactive.");
            }
        }
    }

    private static async Task<Dictionary<(long AccountId, long AccountingPeriodId, string DimensionKey), decimal>>
        ComputeEffectiveBudgetMapAsync(
            LedgerFlowDbContext context,
            long companyId,
            long budgetVersionId,
            byte scale,
            CancellationToken cancellationToken)
    {
        var map = new Dictionary<(long AccountId, long AccountingPeriodId, string DimensionKey), decimal>();

        var baselineLines = await context.BudgetLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BudgetVersionId == budgetVersionId)
            .ToArrayAsync(cancellationToken);

        foreach (var line in baselineLines)
        {
            var key = (line.AccountId, line.AccountingPeriodId, line.DimensionKey);
            map[key] = CurrencyRules.RoundMonetary(
                map.GetValueOrDefault(key, 0m) + line.PlannedAmount,
                scale);
        }

        var approvedStatus = (byte)BudgetRevisionStatus.Approved;
        var approvedRevisionLines = await (
            from revLine in context.BudgetRevisionLines.AsNoTracking()
            join rev in context.BudgetRevisions.AsNoTracking()
                on new { revLine.CompanyId, Id = revLine.BudgetRevisionId }
                equals new { rev.CompanyId, rev.Id }
            where rev.CompanyId == companyId &&
                  rev.BudgetVersionId == budgetVersionId &&
                  rev.Status == approvedStatus
            select new
            {
                revLine.AccountId,
                revLine.AccountingPeriodId,
                revLine.DimensionKey,
                revLine.DeltaAmount
            })
            .ToArrayAsync(cancellationToken);

        foreach (var revLine in approvedRevisionLines)
        {
            var key = (revLine.AccountId, revLine.AccountingPeriodId, revLine.DimensionKey);
            map[key] = CurrencyRules.RoundMonetary(
                map.GetValueOrDefault(key, 0m) + revLine.DeltaAmount,
                scale);
        }

        return map;
    }

    private static async Task<BudgetVersionDetailDto> LoadVersionDetailOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken)
    {
        var version = await context.BudgetVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.CompanyId == companyId && v.Id == budgetVersionId,
                cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {budgetVersionId} was not found.");

        return await BuildVersionDetailAsync(context, companyId, version, cancellationToken);
    }

    private static async Task<BudgetVersionDetailDto> BuildVersionDetailAsync(
        LedgerFlowDbContext context,
        long companyId,
        BudgetVersionRecord version,
        CancellationToken cancellationToken)
    {
        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var scale = company.CurrencyScale;

        var fyCodesById = await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fy.Id == version.FiscalYearId)
            .ToDictionaryAsync(fy => fy.Id, fy => fy.Code, cancellationToken);

        var lineRecords = await context.BudgetLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BudgetVersionId == version.Id)
            .ToArrayAsync(cancellationToken);

        var revisionRecords = await context.BudgetRevisions
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.BudgetVersionId == version.Id)
            .OrderBy(r => r.RevisionNo)
            .ToArrayAsync(cancellationToken);

        var revisionIds = revisionRecords.Select(r => r.Id).ToArray();
        var revisionLineRecords = revisionIds.Length == 0
            ? []
            : await context.BudgetRevisionLines
                .AsNoTracking()
                .Where(l => l.CompanyId == companyId && revisionIds.Contains(l.BudgetRevisionId))
                .ToArrayAsync(cancellationToken);

        var accountIds = lineRecords.Select(l => l.AccountId)
            .Concat(revisionLineRecords.Select(l => l.AccountId))
            .Distinct()
            .ToArray();

        var periodIds = lineRecords.Select(l => l.AccountingPeriodId)
            .Concat(revisionLineRecords.Select(l => l.AccountingPeriodId))
            .Distinct()
            .ToArray();

        var accountsById = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, cancellationToken);

        var periodsById = periodIds.Length == 0
            ? new Dictionary<long, AccountingPeriod>()
            : await context.AccountingPeriods
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && periodIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

        var approvedRevisionIds = revisionRecords
            .Where(r => r.Status == (byte)BudgetRevisionStatus.Approved)
            .Select(r => r.Id)
            .ToHashSet();

        var approvedDeltasByKey = new Dictionary<(long AccountId, long PeriodId, string DimensionKey), decimal>();
        foreach (var revLine in revisionLineRecords.Where(l => approvedRevisionIds.Contains(l.BudgetRevisionId)))
        {
            var key = (revLine.AccountId, revLine.AccountingPeriodId, revLine.DimensionKey);
            approvedDeltasByKey[key] = CurrencyRules.RoundMonetary(
                approvedDeltasByKey.GetValueOrDefault(key, 0m) + revLine.DeltaAmount,
                scale);
        }

        var lineDtos = lineRecords
            .Select(l =>
            {
                accountsById.TryGetValue(l.AccountId, out var account);
                periodsById.TryGetValue(l.AccountingPeriodId, out var period);
                var delta = approvedDeltasByKey.GetValueOrDefault((l.AccountId, l.AccountingPeriodId, l.DimensionKey), 0m);
                var effective = CurrencyRules.RoundMonetary(l.PlannedAmount + delta, scale);

                return new BudgetLineDto(
                    Id: l.Id,
                    BudgetVersionId: l.BudgetVersionId,
                    AccountId: l.AccountId,
                    AccountCode: account?.Code ?? l.AccountId.ToString(CultureInfo.InvariantCulture),
                    AccountNameEn: account?.NameEn ?? string.Empty,
                    AccountNameAr: account?.NameAr ?? account?.NameEn ?? string.Empty,
                    AccountClass: account is not null ? (AccountClass)account.AccountClass : AccountClass.Expense,
                    AccountingPeriodId: l.AccountingPeriodId,
                    PeriodNo: period?.PeriodNo ?? 0,
                    PeriodName: period?.Name ?? string.Empty,
                    Dimensions: new BudgetDimensionSlice(
                        l.BranchId,
                        l.DepartmentId,
                        l.CostCenterId,
                        l.ProjectId,
                        l.ProfitCenterId),
                    DimensionKey: l.DimensionKey,
                    PlannedAmount: CurrencyRules.RoundMonetary(l.PlannedAmount, scale),
                    ApprovedRevisionDelta: delta,
                    EffectiveAmount: effective,
                    Notes: l.Notes);
            })
            .OrderBy(l => l.AccountCode, StringComparer.Ordinal)
            .ThenBy(l => l.PeriodNo)
            .ThenBy(l => l.DimensionKey, StringComparer.Ordinal)
            .ToArray();

        var revisionLinesByRevisionId = revisionLineRecords
            .GroupBy(l => l.BudgetRevisionId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var revisionDtos = revisionRecords
            .Select(r => MapRevisionDto(
                r,
                revisionLinesByRevisionId.GetValueOrDefault(r.Id, []),
                accountsById,
                periodsById,
                scale))
            .ToArray();

        var approvedNetDelta = revisionRecords
            .Where(r => r.Status == (byte)BudgetRevisionStatus.Approved)
            .Sum(r => r.NetDeltaAmount);

        var summary = MapVersionSummary(version, fyCodesById, approvedNetDelta, scale);

        return new BudgetVersionDetailDto(
            Summary: summary,
            Lines: lineDtos,
            Revisions: revisionDtos);
    }

    private static BudgetVersionSummaryDto MapVersionSummary(
        BudgetVersionRecord record,
        Dictionary<long, string> fyCodesById,
        decimal approvedRevisionNetDelta,
        byte scale)
    {
        var planned = CurrencyRules.RoundMonetary(record.TotalPlannedAmount, scale);
        var effective = CurrencyRules.RoundMonetary(planned + approvedRevisionNetDelta, scale);

        return new BudgetVersionSummaryDto(
            Id: record.Id,
            CompanyId: record.CompanyId,
            FiscalYearId: record.FiscalYearId,
            FiscalYearCode: fyCodesById.GetValueOrDefault(
                record.FiscalYearId,
                record.FiscalYearId.ToString(CultureInfo.InvariantCulture)),
            BudgetCode: record.BudgetCode,
            NameEn: record.NameEn,
            NameAr: record.NameAr,
            Kind: (BudgetVersionKind)record.Kind,
            VersionNumber: record.VersionNumber,
            Status: (BudgetVersionStatus)record.Status,
            WarningThresholdPercent: record.WarningThresholdPercent,
            ExceededThresholdPercent: record.ExceededThresholdPercent,
            TotalPlannedAmount: planned,
            EffectiveTotalAmount: effective,
            ContentSha256: record.ContentSha256,
            Notes: record.Notes,
            WorkflowApprovalRequestId: record.WorkflowApprovalRequestId,
            CommandId: record.CommandId,
            CreatedByUserId: record.CreatedByUserId,
            CreatedAtUtc: record.CreatedAtUtc,
            ApprovedByUserId: record.ApprovedByUserId,
            ApprovedAtUtc: record.ApprovedAtUtc,
            LockedByUserId: record.LockedByUserId,
            LockedAtUtc: record.LockedAtUtc,
            SupersededAtUtc: record.SupersededAtUtc,
            RowVersion: EncodeRowVersion(record.RowVersion));
    }
}
