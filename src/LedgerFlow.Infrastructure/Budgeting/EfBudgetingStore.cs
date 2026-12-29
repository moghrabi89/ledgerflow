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

public sealed class EfBudgetingStore : IBudgetingStore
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

        var series = await LockVersionSeriesAsync(context, companyId, version.BudgetCode, cancellationToken);
        var supersededVersionIds = new List<long>();
        foreach (var prior in series.Where(v =>
                     v.Id != version.Id &&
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

    public async Task<BudgetRevisionDto> CreateRevisionDraftAsync(
        long companyId,
        CreateBudgetRevisionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            JsonSerializer.Serialize(new
            {
                commandType = CommandTypeCreateRevisionDraft,
                companyId,
                command.BudgetVersionId,
                kind = (byte)command.Kind,
                reason = normalizedReason,
                lines = command.Lines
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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeCreateRevisionDraft, requestHash);
            return await LoadRevisionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var version = await LockVersionByIdAsync(context, companyId, command.BudgetVersionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {command.BudgetVersionId} was not found.");

        if (version.Status != (byte)BudgetVersionStatus.Approved)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Budget version {version.Id} is in status '{(BudgetVersionStatus)version.Status}'. Revisions can only be created against Approved budget versions.");
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var scale = company.CurrencyScale;
        var periods = await LoadFiscalYearPeriodsAsync(context, companyId, version.FiscalYearId, cancellationToken);
        var periodIds = periods.Select(p => p.Id).ToHashSet();

        var accountIds = command.Lines.Select(l => l.AccountId).Distinct().ToArray();
        var accountsById = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var dimensionSlices = command.Lines
            .Select(l => l.Dimensions ?? BudgetDimensionSlice.Unassigned)
            .ToArray();
        await ValidateActiveDimensionsAsync(context, companyId, dimensionSlices, cancellationToken);

        foreach (var line in command.Lines)
        {
            if (!accountsById.TryGetValue(line.AccountId, out var account))
            {
                throw new BudgetingDomainException(
                    BudgetingRules.InvalidAccountErrorCode,
                    $"Account ID {line.AccountId} was not found for company {companyId}.");
            }

            if (!account.IsPostingAccount || !account.IsActive)
            {
                throw new BudgetingDomainException(
                    BudgetingRules.InvalidAccountErrorCode,
                    $"Account '{account.Code.Trim()}' (ID {account.Id}) must be an active posting account.");
            }

            if (!periodIds.Contains(line.AccountingPeriodId))
            {
                throw new BudgetingDomainException(
                    InvalidPeriodErrorCode,
                    $"Accounting period ID {line.AccountingPeriodId} does not belong to fiscal year {version.FiscalYearId}.");
            }
        }

        var effectiveAmounts = await ComputeEffectiveBudgetMapAsync(
            context,
            companyId,
            version.Id,
            scale,
            cancellationToken);

        var domainRevisionLines = new List<BudgetRevisionLineInput>(command.Lines.Count);
        var pendingLineRecords = new List<BudgetRevisionLineRecord>(command.Lines.Count);

        foreach (var line in command.Lines)
        {
            var slice = line.Dimensions ?? BudgetDimensionSlice.Unassigned;
            var dimKey = BudgetingRules.BuildDimensionKey(slice);
            var currentEffective = effectiveAmounts.GetValueOrDefault((line.AccountId, line.AccountingPeriodId, dimKey), 0m);
            var roundedDelta = CurrencyRules.RoundMonetary(line.DeltaAmount, scale);
            var newAmount = CurrencyRules.RoundMonetary(currentEffective + roundedDelta, scale);

            domainRevisionLines.Add(new BudgetRevisionLineInput(
                AccountId: line.AccountId,
                AccountingPeriodId: line.AccountingPeriodId,
                Dimensions: slice,
                CurrentAmount: currentEffective,
                DeltaAmount: roundedDelta));

            pendingLineRecords.Add(new BudgetRevisionLineRecord
            {
                CompanyId = companyId,
                AccountId = line.AccountId,
                AccountingPeriodId = line.AccountingPeriodId,
                BranchId = slice.BranchId,
                DepartmentId = slice.DepartmentId,
                CostCenterId = slice.CostCenterId,
                ProjectId = slice.ProjectId,
                ProfitCenterId = slice.ProfitCenterId,
                DimensionKey = dimKey,
                PreviousAmount = currentEffective,
                DeltaAmount = roundedDelta,
                NewAmount = newAmount
            });
        }

        BudgetingRules.ValidateRevision(command.Kind, domainRevisionLines, scale);

        var existingRevisions = await LockRevisionsForVersionAsync(context, companyId, version.Id, cancellationToken);
        var nextRevisionNo = existingRevisions.Length == 0
            ? 1
            : existingRevisions.Max(r => r.RevisionNo) + 1;

        var netDelta = CurrencyRules.RoundMonetary(
            pendingLineRecords.Sum(l => l.DeltaAmount),
            scale);

        var revisionRecord = new BudgetRevisionRecord
        {
            CompanyId = companyId,
            BudgetVersionId = version.Id,
            RevisionNo = nextRevisionNo,
            Kind = (byte)command.Kind,
            Status = (byte)BudgetRevisionStatus.Draft,
            NetDeltaAmount = netDelta,
            Reason = normalizedReason,
            WorkflowApprovalRequestId = null,
            CommandId = command.CommandId,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            ApprovedByUserId = null,
            ApprovedAtUtc = null
        };

        context.BudgetRevisions.Add(revisionRecord);
        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetRevision, cancellationToken);

        foreach (var lineRecord in pendingLineRecords)
        {
            lineRecord.BudgetRevisionId = revisionRecord.Id;
        }

        context.BudgetRevisionLines.AddRange(pendingLineRecords);

        var afterJson = JsonSerializer.Serialize(new
        {
            revisionRecord.Id,
            revisionRecord.BudgetVersionId,
            revisionRecord.RevisionNo,
            kind = ((BudgetRevisionKind)revisionRecord.Kind).ToString(),
            status = BudgetRevisionStatus.Draft.ToString(),
            revisionRecord.NetDeltaAmount,
            lineCount = pendingLineRecords.Count
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeCreateRevisionDraft,
            TargetTypeBudgetRevision,
            revisionRecord.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventRevisionCreated,
            TargetTypeBudgetRevision,
            revisionRecord.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            normalizedReason,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetRevision, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadRevisionOrThrowAsync(context, companyId, revisionRecord.Id, cancellationToken);
    }

    public async Task<BudgetRevisionDto> ApproveRevisionAsync(
        long companyId,
        ApproveBudgetRevisionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        var requestHash = ComputeRequestHash(
            $"{CommandTypeApproveRevision}|{companyId}|{command.BudgetRevisionId}|{command.ExpectedRowVersion ?? string.Empty}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{normalizedReason ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeApproveRevision, requestHash);
            return await LoadRevisionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var revision = await LockRevisionByIdAsync(context, companyId, command.BudgetRevisionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget revision {command.BudgetRevisionId} was not found.");

        EnsureExpectedRowVersion(revision.RowVersion, command.ExpectedRowVersion, TargetTypeBudgetRevision);

        if (revision.Status != (byte)BudgetRevisionStatus.Draft)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Budget revision {revision.Id} is in status '{(BudgetRevisionStatus)revision.Status}' and can only be approved from Draft status.");
        }

        var version = await LockVersionByIdAsync(context, companyId, revision.BudgetVersionId, cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Parent budget version {revision.BudgetVersionId} was not found.");

        if (version.Status != (byte)BudgetVersionStatus.Approved)
        {
            throw new BudgetingDomainException(
                InvalidStateErrorCode,
                $"Parent budget version {version.Id} is in status '{(BudgetVersionStatus)version.Status}'. Revisions can only be approved while the parent budget version is Approved.");
        }

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var scale = company.CurrencyScale;

        var revisionLines = await context.BudgetRevisionLines
            .Where(l => l.CompanyId == companyId && l.BudgetRevisionId == revision.Id)
            .ToArrayAsync(cancellationToken);

        var effectiveAmounts = await ComputeEffectiveBudgetMapAsync(
            context,
            companyId,
            version.Id,
            scale,
            cancellationToken);

        var domainLines = new List<BudgetRevisionLineInput>(revisionLines.Length);
        var lineAdjusted = false;

        foreach (var line in revisionLines)
        {
            var slice = new BudgetDimensionSlice(
                line.BranchId,
                line.DepartmentId,
                line.CostCenterId,
                line.ProjectId,
                line.ProfitCenterId);

            var currentEffective = effectiveAmounts.GetValueOrDefault(
                (line.AccountId, line.AccountingPeriodId, line.DimensionKey),
                0m);
            var roundedDelta = CurrencyRules.RoundMonetary(line.DeltaAmount, scale);
            var newAmount = CurrencyRules.RoundMonetary(currentEffective + roundedDelta, scale);

            domainLines.Add(new BudgetRevisionLineInput(
                AccountId: line.AccountId,
                AccountingPeriodId: line.AccountingPeriodId,
                Dimensions: slice,
                CurrentAmount: currentEffective,
                DeltaAmount: roundedDelta));

            if (line.PreviousAmount != currentEffective || line.NewAmount != newAmount)
            {
                line.PreviousAmount = currentEffective;
                line.NewAmount = newAmount;
                lineAdjusted = true;
            }
        }

        BudgetingRules.ValidateRevision((BudgetRevisionKind)revision.Kind, domainLines, scale);

        if (lineAdjusted)
        {
            // Persist refreshed PreviousAmount/NewAmount while revision is still Draft.
            await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetRevision, cancellationToken);
        }

        var beforeJson = JsonSerializer.Serialize(new
        {
            revision.Id,
            status = BudgetRevisionStatus.Draft.ToString(),
            revision.NetDeltaAmount
        }, PayloadJsonOptions);

        revision.Status = (byte)BudgetRevisionStatus.Approved;
        revision.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
        revision.ApprovedByUserId = userId;
        revision.ApprovedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            revision.Id,
            revision.BudgetVersionId,
            revision.RevisionNo,
            kind = ((BudgetRevisionKind)revision.Kind).ToString(),
            status = BudgetRevisionStatus.Approved.ToString(),
            revision.NetDeltaAmount,
            revision.WorkflowApprovalRequestId
        }, PayloadJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeApproveRevision,
            TargetTypeBudgetRevision,
            revision.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            AuditEventRevisionApproved,
            TargetTypeBudgetRevision,
            revision.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            normalizedReason ?? revision.Reason,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBudgetRevision, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadRevisionOrThrowAsync(context, companyId, revision.Id, cancellationToken);
    }

    public async Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
        long companyId,
        BudgetVarianceQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var scale = company.CurrencyScale;

        var version = await context.BudgetVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.CompanyId == companyId && v.Id == query.BudgetVersionId,
                cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {query.BudgetVersionId} was not found.");

        var fiscalYear = await LoadFiscalYearOrThrowAsync(context, companyId, version.FiscalYearId, cancellationToken);
        var periods = await LoadFiscalYearPeriodsAsync(context, companyId, fiscalYear.Id, cancellationToken);
        var periodsById = periods.ToDictionary(p => p.Id);

        var minPeriodNo = periods.Length > 0 ? periods.Min(p => (int)p.PeriodNo) : 1;
        var maxPeriodNo = periods.Length > 0 ? periods.Max(p => (int)p.PeriodNo) : 12;
        var fromPeriodNo = query.FromPeriodNo ?? minPeriodNo;
        var toPeriodNo = query.ToPeriodNo ?? maxPeriodNo;

        var allowedPeriodIds = periods
            .Where(p => p.PeriodNo >= fromPeriodNo && p.PeriodNo <= toPeriodNo)
            .Select(p => p.Id)
            .ToHashSet();

        var filter = new BudgetQueryFilter(
            AllowedPeriodIds: allowedPeriodIds,
            AccountId: query.AccountId,
            BranchId: query.BranchId,
            DepartmentId: query.DepartmentId,
            CostCenterId: query.CostCenterId,
            ProjectId: query.ProjectId,
            ProfitCenterId: query.ProfitCenterId);

        var accountsById = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var effectiveBudgetInputs = await BuildEffectiveBudgetLineInputsAsync(
            context,
            companyId,
            version.Id,
            accountsById,
            periodsById,
            filter,
            scale,
            cancellationToken);

        var actualEntries = await LoadActualEntriesAsync(
            context,
            companyId,
            fiscalYear.Id,
            accountsById,
            periodsById,
            filter,
            scale,
            cancellationToken);

        var evaluation = BudgetingRules.EvaluateBudgetVsActual(
            effectiveBudgetInputs,
            actualEntries,
            version.WarningThresholdPercent,
            version.ExceededThresholdPercent,
            scale);

        var lines = query.IncludeUnbudgeted
            ? evaluation.Lines
            : evaluation.Lines.Where(l => !l.IsUnbudgetedActual).ToArray();

        return new BudgetVarianceReportDto(
            CompanyId: companyId,
            BudgetVersionId: version.Id,
            BudgetCode: version.BudgetCode,
            BudgetNameEn: version.NameEn,
            BudgetNameAr: version.NameAr,
            Kind: (BudgetVersionKind)version.Kind,
            VersionNumber: version.VersionNumber,
            Status: (BudgetVersionStatus)version.Status,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            FromPeriodNo: fromPeriodNo,
            ToPeriodNo: toPeriodNo,
            WarningThresholdPercent: version.WarningThresholdPercent,
            ExceededThresholdPercent: version.ExceededThresholdPercent,
            BaseCurrencyCode: company.BaseCurrencyCode,
            BaseCurrencyScale: scale,
            Lines: lines,
            TotalBudget: evaluation.TotalBudget,
            TotalBudgetedActuals: evaluation.TotalBudgetedActuals,
            TotalUnbudgetedActuals: evaluation.TotalUnbudgetedActuals,
            TotalGlActuals: evaluation.TotalGlActuals,
            ReconciliationDifference: evaluation.ReconciliationDifference,
            ExceededCount: evaluation.ExceededCount,
            WarningCount: evaluation.WarningCount,
            UnbudgetedCount: evaluation.UnbudgetedCount,
            IsReconciled: evaluation.IsReconciled);
    }

    public async Task<RollingForecastReportDto> GetRollingForecastReportAsync(
        long companyId,
        RollingForecastQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var scale = company.CurrencyScale;

        var version = await context.BudgetVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.CompanyId == companyId && v.Id == query.BudgetVersionId,
                cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget version {query.BudgetVersionId} was not found.");

        var fiscalYear = await LoadFiscalYearOrThrowAsync(context, companyId, version.FiscalYearId, cancellationToken);
        var periods = await LoadFiscalYearPeriodsAsync(context, companyId, fiscalYear.Id, cancellationToken);
        var periodsById = periods.ToDictionary(p => p.Id);

        var closedThroughPeriodNo = query.ClosedThroughPeriodNo ??
            periods
                .Where(p => p.Status != (byte)AccountingPeriodStatus.Open)
                .Select(p => (int)p.PeriodNo)
                .DefaultIfEmpty(0)
                .Max();

        var filter = new BudgetQueryFilter(
            AllowedPeriodIds: periods.Select(p => p.Id).ToHashSet(),
            AccountId: query.AccountId,
            BranchId: query.BranchId,
            DepartmentId: query.DepartmentId,
            CostCenterId: query.CostCenterId,
            ProjectId: query.ProjectId,
            ProfitCenterId: query.ProfitCenterId);

        var accountsById = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var effectiveBudgetInputs = await BuildEffectiveBudgetLineInputsAsync(
            context,
            companyId,
            version.Id,
            accountsById,
            periodsById,
            filter,
            scale,
            cancellationToken);

        var actualEntries = await LoadActualEntriesAsync(
            context,
            companyId,
            fiscalYear.Id,
            accountsById,
            periodsById,
            filter,
            scale,
            cancellationToken);

        var forecast = BudgetingRules.BuildRollingForecast(
            effectiveBudgetInputs,
            actualEntries,
            closedThroughPeriodNo,
            scale);

        return new RollingForecastReportDto(
            CompanyId: companyId,
            BudgetVersionId: version.Id,
            BudgetCode: version.BudgetCode,
            BudgetNameEn: version.NameEn,
            BudgetNameAr: version.NameAr,
            Kind: (BudgetVersionKind)version.Kind,
            VersionNumber: version.VersionNumber,
            Status: (BudgetVersionStatus)version.Status,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            ClosedThroughPeriodNo: closedThroughPeriodNo,
            BaseCurrencyCode: company.BaseCurrencyCode,
            BaseCurrencyScale: scale,
            Lines: forecast.Lines,
            TotalBudget: forecast.TotalBudget,
            TotalActualToDate: forecast.TotalActualToDate,
            TotalRemainingForecast: forecast.TotalRemainingForecast,
            TotalFullYearForecast: forecast.TotalFullYearForecast,
            TotalVarianceToBudget: forecast.TotalVarianceToBudget);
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

    private static async Task<IReadOnlyList<BudgetLineInput>> BuildEffectiveBudgetLineInputsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetVersionId,
        Dictionary<long, Account> accountsById,
        Dictionary<long, AccountingPeriod> periodsById,
        BudgetQueryFilter filter,
        byte scale,
        CancellationToken cancellationToken)
    {
        var effectiveMap = new Dictionary<(long AccountId, long AccountingPeriodId, string DimensionKey), (BudgetDimensionSlice Dimensions, decimal Amount)>();

        var baselineLines = await context.BudgetLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BudgetVersionId == budgetVersionId)
            .ToArrayAsync(cancellationToken);

        foreach (var line in baselineLines)
        {
            var slice = new BudgetDimensionSlice(
                line.BranchId,
                line.DepartmentId,
                line.CostCenterId,
                line.ProjectId,
                line.ProfitCenterId);

            if (!MatchesFilter(line.AccountId, line.AccountingPeriodId, slice, filter))
            {
                continue;
            }

            var key = (line.AccountId, line.AccountingPeriodId, line.DimensionKey);
            var existingAmount = effectiveMap.TryGetValue(key, out var existing) ? existing.Amount : 0m;
            effectiveMap[key] = (slice, CurrencyRules.RoundMonetary(existingAmount + line.PlannedAmount, scale));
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
            select revLine)
            .ToArrayAsync(cancellationToken);

        foreach (var revLine in approvedRevisionLines)
        {
            var slice = new BudgetDimensionSlice(
                revLine.BranchId,
                revLine.DepartmentId,
                revLine.CostCenterId,
                revLine.ProjectId,
                revLine.ProfitCenterId);

            if (!MatchesFilter(revLine.AccountId, revLine.AccountingPeriodId, slice, filter))
            {
                continue;
            }

            var key = (revLine.AccountId, revLine.AccountingPeriodId, revLine.DimensionKey);
            var existingAmount = effectiveMap.TryGetValue(key, out var existing) ? existing.Amount : 0m;
            effectiveMap[key] = (slice, CurrencyRules.RoundMonetary(existingAmount + revLine.DeltaAmount, scale));
        }

        var results = new List<BudgetLineInput>(effectiveMap.Count);
        foreach (var ((accountId, periodId, _), (slice, effectiveAmount)) in effectiveMap)
        {
            if (!accountsById.TryGetValue(accountId, out var account) ||
                !periodsById.TryGetValue(periodId, out var period))
            {
                continue;
            }

            results.Add(new BudgetLineInput(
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
                PlannedAmount: effectiveAmount));
        }

        return results;
    }

    private static async Task<IReadOnlyList<BudgetActualEntryInput>> LoadActualEntriesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        Dictionary<long, Account> accountsById,
        Dictionary<long, AccountingPeriod> periodsById,
        BudgetQueryFilter filter,
        byte scale,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var yearEndCloseType = (byte)JournalType.YearEndClose;

        var yecIds = (await context.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.JournalType == yearEndCloseType)
            .Select(e => e.Id)
            .ToArrayAsync(cancellationToken))
            .ToHashSet();

        var rawRows = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            where entry.CompanyId == companyId &&
                  entry.FiscalYearId == fiscalYearId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus)
            select new
            {
                line.AccountId,
                entry.AccountingPeriodId,
                entry.JournalType,
                entry.ReversalOfJournalEntryId,
                line.BranchId,
                line.DepartmentId,
                line.CostCenterId,
                line.ProjectId,
                line.ProfitCenterId,
                line.Debit,
                line.Credit
            })
            .ToArrayAsync(cancellationToken);

        var grouped = new Dictionary<(long AccountId, long PeriodId, BudgetDimensionSlice Dimensions), (decimal Debit, decimal Credit)>();

        foreach (var row in rawRows)
        {
            if (row.JournalType == yearEndCloseType ||
                (row.ReversalOfJournalEntryId.HasValue && yecIds.Contains(row.ReversalOfJournalEntryId.Value)))
            {
                continue;
            }

            var slice = new BudgetDimensionSlice(
                row.BranchId,
                row.DepartmentId,
                row.CostCenterId,
                row.ProjectId,
                row.ProfitCenterId);

            if (!MatchesFilter(row.AccountId, row.AccountingPeriodId, slice, filter))
            {
                continue;
            }

            var key = (row.AccountId, row.AccountingPeriodId, slice);
            grouped.TryGetValue(key, out var current);
            grouped[key] = (current.Debit + row.Debit, current.Credit + row.Credit);
        }

        var results = new List<BudgetActualEntryInput>(grouped.Count);
        foreach (var ((accountId, periodId, slice), (sumDebit, sumCredit)) in grouped)
        {
            if (!accountsById.TryGetValue(accountId, out var account) ||
                !periodsById.TryGetValue(periodId, out var period))
            {
                continue;
            }

            var accountClass = (AccountClass)account.AccountClass;
            var signedActual = IfrsReadinessRules.ComputeSignedLineBalance(
                accountClass,
                sumDebit,
                sumCredit,
                scale);

            results.Add(new BudgetActualEntryInput(
                AccountId: account.Id,
                AccountCode: account.Code,
                AccountNameEn: account.NameEn,
                AccountNameAr: account.NameAr ?? account.NameEn,
                AccountClass: accountClass,
                AccountingPeriodId: period.Id,
                PeriodNo: period.PeriodNo,
                IsPeriodClosed: period.Status != (byte)AccountingPeriodStatus.Open,
                Dimensions: slice,
                ActualAmount: signedActual));
        }

        return results;
    }

    private static bool MatchesFilter(
        long accountId,
        long accountingPeriodId,
        BudgetDimensionSlice slice,
        BudgetQueryFilter filter)
    {
        if (filter.AllowedPeriodIds.Count > 0 && !filter.AllowedPeriodIds.Contains(accountingPeriodId))
        {
            return false;
        }

        if (filter.AccountId.HasValue && accountId != filter.AccountId.Value)
        {
            return false;
        }

        if (filter.BranchId.HasValue && slice.BranchId != filter.BranchId.Value)
        {
            return false;
        }

        if (filter.DepartmentId.HasValue && slice.DepartmentId != filter.DepartmentId.Value)
        {
            return false;
        }

        if (filter.CostCenterId.HasValue && slice.CostCenterId != filter.CostCenterId.Value)
        {
            return false;
        }

        if (filter.ProjectId.HasValue && slice.ProjectId != filter.ProjectId.Value)
        {
            return false;
        }

        if (filter.ProfitCenterId.HasValue && slice.ProfitCenterId != filter.ProfitCenterId.Value)
        {
            return false;
        }

        return true;
    }

    private static async Task<IReadOnlyList<BudgetLineInput>> LoadBudgetLinesAsDomainInputsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken)
    {
        var lines = await context.BudgetLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BudgetVersionId == budgetVersionId)
            .ToArrayAsync(cancellationToken);

        if (lines.Length == 0)
        {
            return [];
        }

        var accountIds = lines.Select(l => l.AccountId).Distinct().ToArray();
        var periodIds = lines.Select(l => l.AccountingPeriodId).Distinct().ToArray();

        var accountsById = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        var periodsById = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && periodIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var result = new List<BudgetLineInput>(lines.Length);
        foreach (var line in lines)
        {
            if (!accountsById.TryGetValue(line.AccountId, out var account))
            {
                throw new BudgetingDomainException(
                    BudgetingRules.InvalidAccountErrorCode,
                    $"Account ID {line.AccountId} was not found.");
            }

            if (!periodsById.TryGetValue(line.AccountingPeriodId, out var period))
            {
                throw new BudgetingDomainException(
                    InvalidPeriodErrorCode,
                    $"Accounting period ID {line.AccountingPeriodId} was not found.");
            }

            result.Add(new BudgetLineInput(
                AccountId: account.Id,
                AccountCode: account.Code,
                AccountNameEn: account.NameEn,
                AccountNameAr: account.NameAr ?? account.NameEn,
                AccountClass: (AccountClass)account.AccountClass,
                IsPostingAccount: account.IsPostingAccount,
                IsActive: account.IsActive,
                AccountingPeriodId: period.Id,
                PeriodNo: period.PeriodNo,
                Dimensions: new BudgetDimensionSlice(
                    line.BranchId,
                    line.DepartmentId,
                    line.CostCenterId,
                    line.ProjectId,
                    line.ProfitCenterId),
                PlannedAmount: line.PlannedAmount));
        }

        return result;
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

    private static async Task<BudgetRevisionDto> LoadRevisionOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetRevisionId,
        CancellationToken cancellationToken)
    {
        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var revision = await context.BudgetRevisions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == budgetRevisionId,
                cancellationToken)
            ?? throw new BudgetingDomainException(
                ResourceNotFoundErrorCode,
                $"Budget revision {budgetRevisionId} was not found.");

        var lineRecords = await context.BudgetRevisionLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BudgetRevisionId == revision.Id)
            .ToArrayAsync(cancellationToken);

        var accountIds = lineRecords.Select(l => l.AccountId).Distinct().ToArray();
        var periodIds = lineRecords.Select(l => l.AccountingPeriodId).Distinct().ToArray();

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

        return MapRevisionDto(revision, lineRecords, accountsById, periodsById, company.CurrencyScale);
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

    private static BudgetRevisionDto MapRevisionDto(
        BudgetRevisionRecord revision,
        BudgetRevisionLineRecord[] lineRecords,
        Dictionary<long, Account> accountsById,
        Dictionary<long, AccountingPeriod> periodsById,
        byte scale)
    {
        var lines = lineRecords
            .Select(l =>
            {
                accountsById.TryGetValue(l.AccountId, out var account);
                periodsById.TryGetValue(l.AccountingPeriodId, out var period);

                return new BudgetRevisionLineDto(
                    Id: l.Id,
                    BudgetRevisionId: l.BudgetRevisionId,
                    AccountId: l.AccountId,
                    AccountCode: account?.Code ?? l.AccountId.ToString(CultureInfo.InvariantCulture),
                    AccountNameEn: account?.NameEn ?? string.Empty,
                    AccountNameAr: account?.NameAr ?? account?.NameEn ?? string.Empty,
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
                    PreviousAmount: CurrencyRules.RoundMonetary(l.PreviousAmount, scale),
                    DeltaAmount: CurrencyRules.RoundMonetary(l.DeltaAmount, scale),
                    NewAmount: CurrencyRules.RoundMonetary(l.NewAmount, scale));
            })
            .OrderBy(l => l.AccountCode, StringComparer.Ordinal)
            .ThenBy(l => l.PeriodNo)
            .ThenBy(l => l.DimensionKey, StringComparer.Ordinal)
            .ToArray();

        return new BudgetRevisionDto(
            Id: revision.Id,
            CompanyId: revision.CompanyId,
            BudgetVersionId: revision.BudgetVersionId,
            RevisionNo: revision.RevisionNo,
            Kind: (BudgetRevisionKind)revision.Kind,
            Status: (BudgetRevisionStatus)revision.Status,
            NetDeltaAmount: CurrencyRules.RoundMonetary(revision.NetDeltaAmount, scale),
            Reason: revision.Reason,
            WorkflowApprovalRequestId: revision.WorkflowApprovalRequestId,
            CommandId: revision.CommandId,
            CreatedByUserId: revision.CreatedByUserId,
            CreatedAtUtc: revision.CreatedAtUtc,
            ApprovedByUserId: revision.ApprovedByUserId,
            ApprovedAtUtc: revision.ApprovedAtUtc,
            RowVersion: EncodeRowVersion(revision.RowVersion),
            Lines: lines);
    }

    private static async Task<Company> LoadCompanyOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken) =>
        await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
        ?? throw new BudgetingDomainException(
            ResourceNotFoundErrorCode,
            $"Company {companyId} was not found.");

    private static async Task<FiscalYear> LoadFiscalYearOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken) =>
        await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(fy => fy.CompanyId == companyId && fy.Id == fiscalYearId, cancellationToken)
        ?? throw new BudgetingDomainException(
            ResourceNotFoundErrorCode,
            $"Fiscal year {fiscalYearId} was not found.");

    private static Task<AccountingPeriod[]> LoadFiscalYearPeriodsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken) =>
        context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYearId)
            .OrderBy(p => p.PeriodNo)
            .ToArrayAsync(cancellationToken);

    private static Task<BudgetVersionRecord[]> LockVersionSeriesAsync(
        LedgerFlowDbContext context,
        long companyId,
        string budgetCode,
        CancellationToken cancellationToken) =>
        context.BudgetVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BudgetVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [BudgetCode] = {budgetCode}
                 """)
            .ToArrayAsync(cancellationToken);

    private static Task<BudgetVersionRecord?> LockVersionByIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken) =>
        context.BudgetVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BudgetVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {budgetVersionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static Task<BudgetRevisionRecord[]> LockRevisionsForVersionAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken) =>
        context.BudgetRevisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BudgetRevision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [BudgetVersionId] = {budgetVersionId}
                 """)
            .ToArrayAsync(cancellationToken);

    private static Task<BudgetRevisionRecord?> LockRevisionByIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        long budgetRevisionId,
        CancellationToken cancellationToken) =>
        context.BudgetRevisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BudgetRevision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {budgetRevisionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static void EnsureExpectedRowVersion(
        byte[] actualRowVersion,
        string? expectedRowVersion,
        string entityName)
    {
        if (string.IsNullOrWhiteSpace(expectedRowVersion))
        {
            return;
        }

        byte[] expectedBytes;
        try
        {
            expectedBytes = Convert.FromBase64String(expectedRowVersion.Trim());
        }
        catch (FormatException ex)
        {
            throw new BudgetingDomainException(
                ConcurrencyConflictErrorCode,
                $"Invalid RowVersion token supplied for {entityName}.",
                ex);
        }

        if (!actualRowVersion.SequenceEqual(expectedBytes))
        {
            throw new BudgetingDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.");
        }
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

    private static void AddAuditEvent(
        LedgerFlowDbContext context,
        long companyId,
        long userId,
        string eventType,
        string entityType,
        long entityId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        Guid correlationId,
        string? reason,
        string? beforeJson,
        string afterJson,
        byte[] payloadHash)
    {
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = correlationId,
            Reason = reason,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            PayloadHash = payloadHash
        });
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;

    private static void EnsureIdempotentCommandMatch(
        CommandExecution existing,
        string expectedCommandType,
        byte[] requestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new BudgetingDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new BudgetingDomainException(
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
            throw new BudgetingDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.",
                ex);
        }
    }

    private sealed record ResolvedDraftLine(
        long AccountId,
        long AccountingPeriodId,
        BudgetDimensionSlice Dimensions,
        string DimensionKey,
        decimal PlannedAmount,
        string? Notes);

    private sealed record BudgetQueryFilter(
        HashSet<long> AllowedPeriodIds,
        long? AccountId,
        long? BranchId,
        long? DepartmentId,
        long? CostCenterId,
        long? ProjectId,
        long? ProfitCenterId);
}
