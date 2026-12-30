using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Ifrs;

public sealed partial class EfIfrsReadinessStore : IIfrsReadinessStore
{
    public const string ResourceNotFoundErrorCode = "IFRS_RESOURCE_NOT_FOUND";
    public const string CommandIdReuseMismatchErrorCode = "IFRS_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "IFRS_COMMAND_IN_PROGRESS";
    public const string ConcurrencyConflictErrorCode = "IFRS_CONCURRENCY_CONFLICT";
    public const string InvalidStateTransitionErrorCode = "IFRS_INVALID_STATE_TRANSITION";
    public const string MappingIncompleteErrorCode = "IFRS_MAPPING_INCOMPLETE";
    public const string MappingDateOverlapErrorCode = "IFRS_MAPPING_DATE_OVERLAP";

    private const string CommandTypeCreatePolicyDraft = "IfrsCreatePolicyVersionDraft";
    private const string CommandTypeUpdatePolicyDraft = "IfrsUpdatePolicyVersionDraft";
    private const string CommandTypeActivatePolicy = "IfrsActivatePolicyVersion";
    private const string CommandTypeCreateMappingDraft = "IfrsCreateReportMappingVersionDraft";
    private const string CommandTypeActivateMapping = "IfrsActivateReportMappingVersion";
    private const string CommandTypeRecordAuthorityVerification = "IfrsRecordAuthorityVerification";
    private const string CommandTypeSaveIfrs18Assessment = "IfrsSaveIfrs18ReadinessAssessment";

    private const string TargetTypePolicyVersion = "AccountingPolicyVersion";
    private const string TargetTypeReportMappingVersion = "ReportMappingVersion";
    private const string TargetTypeAuthorityVerification = "IfrsAuthorityVerification";
    private const string TargetTypeIfrs18Assessment = "Ifrs18ReadinessAssessment";

    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfIfrsReadinessStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfIfrsReadinessStore(DbContextOptions<LedgerFlowDbContext> options)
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

    private EfIfrsReadinessStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public async Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
        long companyId,
        long? fiscalYearId,
        DateOnly asOfDate,
        string legalClaimDisclaimer,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        FiscalYear? resolvedFiscalYear = null;
        if (fiscalYearId.HasValue)
        {
            resolvedFiscalYear = await context.FiscalYears
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    fy => fy.CompanyId == companyId && fy.Id == fiscalYearId.Value,
                    cancellationToken)
                ?? throw new IfrsDomainException(
                    ResourceNotFoundErrorCode,
                    $"Fiscal year {fiscalYearId.Value} was not found.");
        }
        else
        {
            resolvedFiscalYear = await context.FiscalYears
                .AsNoTracking()
                .Where(fy => fy.CompanyId == companyId && fy.StartDate <= asOfDate && fy.EndDate >= asOfDate)
                .OrderByDescending(fy => fy.StartDate)
                .FirstOrDefaultAsync(cancellationToken)
                ?? await context.FiscalYears
                    .AsNoTracking()
                    .Where(fy => fy.CompanyId == companyId)
                    .OrderByDescending(fy => fy.EndDate)
                    .FirstOrDefaultAsync(cancellationToken);
        }

        var policies = await context.AccountingPolicyVersions
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .OrderBy(p => p.PolicyCode)
            .ThenBy(p => p.EntityProfile)
            .ThenByDescending(p => p.VersionNumber)
            .ToArrayAsync(cancellationToken);

        var mappingRecords = await context.ReportMappingVersions
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId)
            .OrderBy(m => m.MappingCode)
            .ThenByDescending(m => m.VersionNumber)
            .ToArrayAsync(cancellationToken);

        var mappings = await MapReportMappingVersionsAsync(context, companyId, mappingRecords, cancellationToken);
        var latestAuthorities = await LoadLatestAuthorityVerificationsAsync(context, companyId, asOfDate, cancellationToken);
        var gate = await EvaluateProductionActivationGateInternalAsync(context, companyId, asOfDate, latestAuthorities, cancellationToken);

        Ifrs18ReadinessAssessmentDto? ifrs18Assessment = null;
        if (resolvedFiscalYear is not null)
        {
            ifrs18Assessment = await LoadIfrs18AssessmentAsync(
                context,
                companyId,
                resolvedFiscalYear,
                cancellationToken);
        }

        return new IfrsWorkspaceSummaryDto(
            CompanyId: companyId,
            AsOfDate: asOfDate,
            FiscalYearId: resolvedFiscalYear?.Id,
            FiscalYearCode: resolvedFiscalYear?.Code,
            LegalClaimDisclaimer: legalClaimDisclaimer,
            Policies: policies.Select(MapPolicyVersion).ToArray(),
            ReportMappings: mappings,
            LatestAuthorityVerifications: latestAuthorities,
            ProductionActivationGate: gate,
            Ifrs18Assessment: ifrs18Assessment);
    }

    public async Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
        long companyId,
        string? policyCode,
        IfrsEntityReportingProfile? entityProfile,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.AccountingPolicyVersions
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(policyCode))
        {
            var normalizedCode = policyCode.Trim();
            query = query.Where(p => p.PolicyCode == normalizedCode);
        }

        if (entityProfile.HasValue)
        {
            var profileByte = (byte)entityProfile.Value;
            query = query.Where(p => p.EntityProfile == profileByte);
        }

        var rows = await query
            .OrderBy(p => p.PolicyCode)
            .ThenBy(p => p.EntityProfile)
            .ThenByDescending(p => p.VersionNumber)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapPolicyVersion).ToArray();
    }

    public async Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.AccountingPolicyVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == policyVersionId,
                cancellationToken);

        return record is null ? null : MapPolicyVersion(record);
    }

    public async Task<PolicyActivationWorkflowContext?> GetPolicyActivationWorkflowContextAsync(
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.AccountingPolicyVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == policyVersionId,
                cancellationToken);

        return record is null
            ? null
            : new PolicyActivationWorkflowContext(
                record.Id,
                record.PolicyCode,
                (IfrsEntityReportingProfile)record.EntityProfile,
                record.VersionNumber,
                record.EffectiveFrom,
                record.EffectiveTo,
                (PolicyVersionStatus)record.Status,
                record.RowVersion.ToArray());
    }

    public async Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
        long companyId,
        CreatePolicyVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.PolicyCode?.Trim() ?? string.Empty;
        var normalizedTitle = command.Title?.Trim() ?? string.Empty;
        var normalizedStandardRef = command.StandardReference?.Trim() ?? string.Empty;
        var normalizedStandardVersion = command.StandardVersion?.Trim() ?? string.Empty;
        var normalizedTreatment = command.ApprovedTreatment?.Trim() ?? string.Empty;
        var normalizedImpact = command.ReportMappingImpact?.Trim() ?? string.Empty;
        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeCreatePolicyDraft}|{companyId}|{normalizedCode}|{normalizedTitle}|{(byte)command.Scope}|{(byte)command.EntityProfile}|{normalizedStandardRef}|{normalizedStandardVersion}|{command.EffectiveFrom:yyyy-MM-dd}|{command.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{normalizedTreatment}|{normalizedImpact}|{normalizedReviewer ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeCreatePolicyDraft, requestHash);
            return await LoadPolicyVersionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        await EnsureCompanyExistsAsync(context, companyId, cancellationToken);

        var existingSeries = await LockPolicySeriesAsync(
            context,
            companyId,
            normalizedCode,
            (byte)command.EntityProfile,
            cancellationToken);

        var nextVersionNumber = existingSeries.Length == 0
            ? 1
            : existingSeries.Max(p => p.VersionNumber) + 1;

        var spec = new AccountingPolicyVersionSpec(
            PolicyCode: normalizedCode,
            Title: normalizedTitle,
            Scope: command.Scope,
            EntityProfile: command.EntityProfile,
            StandardReference: normalizedStandardRef,
            StandardVersion: normalizedStandardVersion,
            EffectiveFrom: command.EffectiveFrom,
            EffectiveTo: command.EffectiveTo,
            ApprovedTreatment: normalizedTreatment,
            ReportMappingImpact: normalizedImpact,
            ReviewerReference: normalizedReviewer,
            Status: PolicyVersionStatus.Draft,
            VersionNumber: nextVersionNumber);

        var existingIntervals = existingSeries.Select(ToExistingPolicyInterval).ToArray();
        IfrsReadinessRules.ValidatePolicyVersion(spec, existingIntervals);

        var record = new AccountingPolicyVersionRecord
        {
            CompanyId = companyId,
            PolicyCode = normalizedCode,
            Title = normalizedTitle,
            Scope = (byte)command.Scope,
            EntityProfile = (byte)command.EntityProfile,
            StandardReference = normalizedStandardRef,
            StandardVersion = normalizedStandardVersion,
            VersionNumber = nextVersionNumber,
            EffectiveFrom = command.EffectiveFrom,
            EffectiveTo = command.EffectiveTo,
            ApprovedTreatment = normalizedTreatment,
            ReportMappingImpact = normalizedImpact,
            ReviewerReference = normalizedReviewer,
            Status = (byte)PolicyVersionStatus.Draft,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.AccountingPolicyVersions.Add(record);
        await SaveWithConcurrencyGuardAsync(context, TargetTypePolicyVersion, cancellationToken);

        var afterJson = JsonSerializer.Serialize(new
        {
            record.Id,
            record.PolicyCode,
            record.Title,
            scope = command.Scope.ToString(),
            entityProfile = command.EntityProfile.ToString(),
            record.StandardReference,
            record.StandardVersion,
            record.VersionNumber,
            record.EffectiveFrom,
            record.EffectiveTo,
            status = PolicyVersionStatus.Draft.ToString()
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeCreatePolicyDraft,
            TargetTypePolicyVersion,
            record.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_POLICY_CREATED",
            TargetTypePolicyVersion,
            record.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypePolicyVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPolicyVersionOrThrowAsync(context, companyId, record.Id, cancellationToken);
    }

    public async Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
        long companyId,
        UpdatePolicyVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var normalizedTitle = command.Title?.Trim() ?? string.Empty;
        var normalizedStandardRef = command.StandardReference?.Trim() ?? string.Empty;
        var normalizedStandardVersion = command.StandardVersion?.Trim() ?? string.Empty;
        var normalizedTreatment = command.ApprovedTreatment?.Trim() ?? string.Empty;
        var normalizedImpact = command.ReportMappingImpact?.Trim() ?? string.Empty;
        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeUpdatePolicyDraft}|{companyId}|{command.PolicyVersionId}|{command.RowVersion.Trim()}|{normalizedTitle}|{(byte)command.Scope}|{(byte)command.EntityProfile}|{normalizedStandardRef}|{normalizedStandardVersion}|{command.EffectiveFrom:yyyy-MM-dd}|{command.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{normalizedTreatment}|{normalizedImpact}|{normalizedReviewer ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeUpdatePolicyDraft, requestHash);
            return await LoadPolicyVersionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var record = await LockPolicyVersionAsync(context, companyId, command.PolicyVersionId, cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting policy version {command.PolicyVersionId} was not found.");

        EnsureRowVersionMatch(record.RowVersion, expectedRowVersion, TargetTypePolicyVersion);

        if ((PolicyVersionStatus)record.Status != PolicyVersionStatus.Draft)
        {
            throw new IfrsDomainException(
                InvalidStateTransitionErrorCode,
                $"Accounting policy version '{record.PolicyCode}' v{record.VersionNumber} is {(PolicyVersionStatus)record.Status} and cannot be edited; only Draft versions can be modified.");
        }

        var existingSeries = await LockPolicySeriesAsync(
            context,
            companyId,
            record.PolicyCode,
            (byte)command.EntityProfile,
            cancellationToken);

        var spec = new AccountingPolicyVersionSpec(
            PolicyCode: record.PolicyCode,
            Title: normalizedTitle,
            Scope: command.Scope,
            EntityProfile: command.EntityProfile,
            StandardReference: normalizedStandardRef,
            StandardVersion: normalizedStandardVersion,
            EffectiveFrom: command.EffectiveFrom,
            EffectiveTo: command.EffectiveTo,
            ApprovedTreatment: normalizedTreatment,
            ReportMappingImpact: normalizedImpact,
            ReviewerReference: normalizedReviewer,
            Status: PolicyVersionStatus.Draft,
            VersionNumber: record.VersionNumber);

        var existingIntervals = existingSeries.Select(ToExistingPolicyInterval).ToArray();
        IfrsReadinessRules.ValidatePolicyVersion(spec, existingIntervals, excludePolicyVersionId: record.Id);

        var beforeJson = JsonSerializer.Serialize(new
        {
            record.Title,
            scope = ((AccountingPolicyScope)record.Scope).ToString(),
            entityProfile = ((IfrsEntityReportingProfile)record.EntityProfile).ToString(),
            record.StandardReference,
            record.StandardVersion,
            record.EffectiveFrom,
            record.EffectiveTo,
            record.ApprovedTreatment,
            record.ReportMappingImpact,
            record.ReviewerReference
        }, AuditJsonOptions);

        record.Title = normalizedTitle;
        record.Scope = (byte)command.Scope;
        record.EntityProfile = (byte)command.EntityProfile;
        record.StandardReference = normalizedStandardRef;
        record.StandardVersion = normalizedStandardVersion;
        record.EffectiveFrom = command.EffectiveFrom;
        record.EffectiveTo = command.EffectiveTo;
        record.ApprovedTreatment = normalizedTreatment;
        record.ReportMappingImpact = normalizedImpact;
        record.ReviewerReference = normalizedReviewer;

        var afterJson = JsonSerializer.Serialize(new
        {
            record.Title,
            scope = command.Scope.ToString(),
            entityProfile = command.EntityProfile.ToString(),
            record.StandardReference,
            record.StandardVersion,
            record.EffectiveFrom,
            record.EffectiveTo,
            record.ApprovedTreatment,
            record.ReportMappingImpact,
            record.ReviewerReference
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeUpdatePolicyDraft,
            TargetTypePolicyVersion,
            record.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_POLICY_UPDATED",
            TargetTypePolicyVersion,
            record.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypePolicyVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPolicyVersionOrThrowAsync(context, companyId, record.Id, cancellationToken);
    }

    public async Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
        long companyId,
        ActivatePolicyVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);
        var requestHash = ComputeRequestHash(
            $"{CommandTypeActivatePolicy}|{companyId}|{command.PolicyVersionId}|{command.RowVersion.Trim()}|{command.SupersedePriorActiveVersion}|{normalizedReviewer ?? string.Empty}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeActivatePolicy, requestHash);
            return await LoadPolicyVersionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var draft = await LockPolicyVersionAsync(context, companyId, command.PolicyVersionId, cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting policy version {command.PolicyVersionId} was not found.");

        EnsureRowVersionMatch(draft.RowVersion, expectedRowVersion, TargetTypePolicyVersion);

        if ((PolicyVersionStatus)draft.Status != PolicyVersionStatus.Draft)
        {
            throw new IfrsDomainException(
                InvalidStateTransitionErrorCode,
                $"Accounting policy version '{draft.PolicyCode}' v{draft.VersionNumber} is {(PolicyVersionStatus)draft.Status} and cannot be activated; only Draft versions can be activated.");
        }

        var series = await LockPolicySeriesAsync(
            context,
            companyId,
            draft.PolicyCode,
            draft.EntityProfile,
            cancellationToken);

        var supersededIds = new List<long>();
        if (command.SupersedePriorActiveVersion)
        {
            var priorActives = series
                .Where(p => p.Id != draft.Id && p.Status == (byte)PolicyVersionStatus.Active)
                .ToArray();

            foreach (var prior in priorActives)
            {
                if (draft.EffectiveFrom <= prior.EffectiveFrom)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessRules.OverlappingPolicyEffectiveRangeErrorCode,
                        $"Policy '{draft.PolicyCode}' v{draft.VersionNumber} effective-from date ({draft.EffectiveFrom:yyyy-MM-dd}) must be strictly after prior active v{prior.VersionNumber} effective-from date ({prior.EffectiveFrom:yyyy-MM-dd}) so historical periods are never mutated.");
                }

                prior.EffectiveTo = draft.EffectiveFrom.AddDays(-1);
                prior.Status = (byte)PolicyVersionStatus.Superseded;
                prior.SupersededAtUtc = occurredAtUtc;
                supersededIds.Add(prior.Id);
            }
        }

        var effectiveReviewer = normalizedReviewer ?? draft.ReviewerReference;
        var spec = new AccountingPolicyVersionSpec(
            PolicyCode: draft.PolicyCode,
            Title: draft.Title,
            Scope: (AccountingPolicyScope)draft.Scope,
            EntityProfile: (IfrsEntityReportingProfile)draft.EntityProfile,
            StandardReference: draft.StandardReference,
            StandardVersion: draft.StandardVersion,
            EffectiveFrom: draft.EffectiveFrom,
            EffectiveTo: draft.EffectiveTo,
            ApprovedTreatment: draft.ApprovedTreatment,
            ReportMappingImpact: draft.ReportMappingImpact,
            ReviewerReference: effectiveReviewer,
            Status: PolicyVersionStatus.Active,
            VersionNumber: draft.VersionNumber);

        var existingIntervals = series
            .Where(p => p.Id != draft.Id)
            .Select(ToExistingPolicyInterval)
            .ToArray();
        IfrsReadinessRules.ValidatePolicyVersion(spec, existingIntervals, excludePolicyVersionId: draft.Id);

        var beforeJson = JsonSerializer.Serialize(new
        {
            status = PolicyVersionStatus.Draft.ToString(),
            draft.ReviewerReference,
            draft.WorkflowApprovalRequestId
        }, AuditJsonOptions);

        draft.Status = (byte)PolicyVersionStatus.Active;
        draft.ReviewerReference = effectiveReviewer;
        draft.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
        draft.ActivatedByUserId = userId;
        draft.ActivatedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            draft.Id,
            draft.PolicyCode,
            draft.VersionNumber,
            status = PolicyVersionStatus.Active.ToString(),
            draft.EffectiveFrom,
            draft.EffectiveTo,
            draft.ReviewerReference,
            draft.WorkflowApprovalRequestId,
            supersededPolicyVersionIds = supersededIds,
            activatedByUserId = userId,
            activatedAtUtc = occurredAtUtc
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeActivatePolicy,
            TargetTypePolicyVersion,
            draft.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_POLICY_ACTIVATED",
            TargetTypePolicyVersion,
            draft.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypePolicyVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadPolicyVersionOrThrowAsync(context, companyId, draft.Id, cancellationToken);
    }

    public async Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
        long companyId,
        string policyCode,
        IfrsEntityReportingProfile entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var normalizedCode = policyCode.Trim();
        var profileByte = (byte)entityProfile;

        var records = await context.AccountingPolicyVersions
            .AsNoTracking()
            .Where(p =>
                p.CompanyId == companyId &&
                p.PolicyCode == normalizedCode &&
                p.EntityProfile == profileByte)
            .ToArrayAsync(cancellationToken);

        var intervals = records.Select(ToExistingPolicyInterval).ToArray();
        var resolved = IfrsReadinessRules.ResolveEffectivePolicyVersion(
            normalizedCode,
            asOfDate,
            intervals);

        if (resolved is null)
        {
            return null;
        }

        var matched = records.Single(r => r.Id == resolved.PolicyVersionId);
        return MapPolicyVersion(matched);
    }

    public async Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
        long companyId,
        DateOnly evaluationDate,
        string? authorityCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.IfrsAuthorityVerifications
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(authorityCode))
        {
            var normalizedCode = authorityCode.Trim();
            query = query.Where(a => a.AuthorityCode == normalizedCode);
        }

        var rows = await query
            .OrderByDescending(a => a.VerifiedAtUtc)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(r => MapAuthorityVerification(r, evaluationDate)).ToArray();
    }

    public async Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
        long companyId,
        RecordAuthorityVerificationCommand command,
        DateOnly evaluationDate,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.AuthorityCode?.Trim() ?? string.Empty;
        var normalizedTitle = command.SourceTitle?.Trim() ?? string.Empty;
        var normalizedSourceRef = command.SourceReference?.Trim() ?? string.Empty;
        var normalizedEvidenceRef = command.EvidenceReference?.Trim() ?? string.Empty;
        var normalizedPrIfrsRef = NormalizeOptional(command.PrIfrsReviewerReference);

        if (string.IsNullOrEmpty(normalizedCode))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Authority code is required.");
        }

        if (string.IsNullOrEmpty(normalizedTitle))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Authority source title is required.");
        }

        if (string.IsNullOrEmpty(normalizedSourceRef))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Authority source reference is required.");
        }

        if (string.IsNullOrEmpty(normalizedEvidenceRef))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Authority evidence reference is required.");
        }

        if (command.NextReviewDueDate == default)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Next review due date is required.");
        }

        if (command.PrIfrsApproved && string.IsNullOrEmpty(normalizedPrIfrsRef))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "A PR-IFRS reviewer reference is required when recording PR-IFRS approval.");
        }

        var requestHash = ComputeRequestHash(
            $"{CommandTypeRecordAuthorityVerification}|{companyId}|{normalizedCode}|{normalizedTitle}|{normalizedSourceRef}|{command.VerifiedAtUtc:O}|{command.NextReviewDueDate:yyyy-MM-dd}|{command.HasConflict}|{normalizedEvidenceRef}|{command.PrIfrsApproved}|{normalizedPrIfrsRef ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeRecordAuthorityVerification, requestHash);
            return await LoadAuthorityVerificationOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                evaluationDate,
                cancellationToken);
        }

        await EnsureCompanyExistsAsync(context, companyId, cancellationToken);

        var record = new IfrsAuthorityVerificationRecord
        {
            CompanyId = companyId,
            AuthorityCode = normalizedCode,
            SourceTitle = normalizedTitle,
            SourceReference = normalizedSourceRef,
            VerifiedAtUtc = command.VerifiedAtUtc,
            NextReviewDueDate = command.NextReviewDueDate,
            HasConflict = command.HasConflict,
            EvidenceReference = normalizedEvidenceRef,
            PrIfrsApproved = command.PrIfrsApproved,
            PrIfrsReviewerReference = normalizedPrIfrsRef,
            RecordedByUserId = userId,
            RecordedAtUtc = occurredAtUtc
        };

        context.IfrsAuthorityVerifications.Add(record);
        await SaveWithConcurrencyGuardAsync(context, TargetTypeAuthorityVerification, cancellationToken);

        var afterJson = JsonSerializer.Serialize(new
        {
            record.Id,
            record.AuthorityCode,
            record.SourceTitle,
            record.SourceReference,
            record.VerifiedAtUtc,
            record.NextReviewDueDate,
            record.HasConflict,
            record.EvidenceReference,
            record.PrIfrsApproved,
            record.PrIfrsReviewerReference
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeRecordAuthorityVerification,
            TargetTypeAuthorityVerification,
            record.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_AUTHORITY_VERIFIED",
            TargetTypeAuthorityVerification,
            record.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeAuthorityVerification, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapAuthorityVerification(record, evaluationDate);
    }

    public async Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var latestAuthorities = await LoadLatestAuthorityVerificationsAsync(
            context,
            companyId,
            asOfDate,
            cancellationToken);

        return await EvaluateProductionActivationGateInternalAsync(
            context,
            companyId,
            asOfDate,
            latestAuthorities,
            cancellationToken);
    }

    public async Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == fiscalYearId,
                cancellationToken);
        if (fiscalYear is null)
        {
            return null;
        }

        return await LoadIfrs18AssessmentAsync(context, companyId, fiscalYear, cancellationToken);
    }

    public async Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
        long companyId,
        SaveIfrs18ReadinessAssessmentCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);
        var normalizedNotes = NormalizeOptional(command.Notes);
        byte[]? expectedRowVersion = string.IsNullOrWhiteSpace(command.RowVersion)
            ? null
            : DecodeRowVersion(command.RowVersion);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeSaveIfrs18Assessment}|{companyId}|{command.FiscalYearId}|{(byte)command.EntityProfile}|{command.PresentationStructureReviewed}|{command.MpmInventoryReviewed}|{command.MappingDeltaReviewed}|{command.ComparativeImpactReviewed}|{command.TransitionPlanReviewed}|{normalizedReviewer ?? string.Empty}|{normalizedNotes ?? string.Empty}|{command.RowVersion?.Trim() ?? string.Empty}");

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
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeSaveIfrs18Assessment, requestHash);
            var existingFy = await context.FiscalYears
                .AsNoTracking()
                .SingleAsync(fy => fy.CompanyId == companyId && fy.Id == command.FiscalYearId, cancellationToken);
            return await LoadIfrs18AssessmentAsync(context, companyId, existingFy, cancellationToken)
                ?? throw new IfrsDomainException(
                    ResourceNotFoundErrorCode,
                    $"IFRS 18 readiness assessment for fiscal year {command.FiscalYearId} was not found.");
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == command.FiscalYearId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {command.FiscalYearId} was not found.");

        var evaluation = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: command.EntityProfile,
            FiscalYearStartDate: fiscalYear.StartDate,
            PresentationStructureReviewed: command.PresentationStructureReviewed,
            MpmInventoryReviewed: command.MpmInventoryReviewed,
            MappingDeltaReviewed: command.MappingDeltaReviewed,
            ComparativeImpactReviewed: command.ComparativeImpactReviewed,
            TransitionPlanReviewed: command.TransitionPlanReviewed,
            ReviewerReference: normalizedReviewer));

        var record = await LockIfrs18AssessmentAsync(
            context,
            companyId,
            command.FiscalYearId,
            cancellationToken);

        string? beforeJson = null;
        if (record is null)
        {
            record = new Ifrs18ReadinessAssessmentRecord
            {
                CompanyId = companyId,
                FiscalYearId = command.FiscalYearId,
                EntityProfile = (byte)command.EntityProfile,
                Status = (byte)evaluation.RecommendedStatus,
                PresentationStructureReviewed = command.PresentationStructureReviewed,
                MpmInventoryReviewed = command.MpmInventoryReviewed,
                MappingDeltaReviewed = command.MappingDeltaReviewed,
                ComparativeImpactReviewed = command.ComparativeImpactReviewed,
                TransitionPlanReviewed = command.TransitionPlanReviewed,
                ReviewerReference = normalizedReviewer,
                Notes = normalizedNotes,
                AssessedByUserId = userId,
                AssessedAtUtc = occurredAtUtc
            };
            context.Ifrs18ReadinessAssessments.Add(record);
            await SaveWithConcurrencyGuardAsync(context, TargetTypeIfrs18Assessment, cancellationToken);
        }
        else
        {
            if (expectedRowVersion is not null)
            {
                EnsureRowVersionMatch(record.RowVersion, expectedRowVersion, TargetTypeIfrs18Assessment);
            }

            beforeJson = JsonSerializer.Serialize(new
            {
                entityProfile = ((IfrsEntityReportingProfile)record.EntityProfile).ToString(),
                status = ((Ifrs18ReadinessStatus)record.Status).ToString(),
                record.PresentationStructureReviewed,
                record.MpmInventoryReviewed,
                record.MappingDeltaReviewed,
                record.ComparativeImpactReviewed,
                record.TransitionPlanReviewed,
                record.ReviewerReference,
                record.Notes
            }, AuditJsonOptions);

            record.EntityProfile = (byte)command.EntityProfile;
            record.Status = (byte)evaluation.RecommendedStatus;
            record.PresentationStructureReviewed = command.PresentationStructureReviewed;
            record.MpmInventoryReviewed = command.MpmInventoryReviewed;
            record.MappingDeltaReviewed = command.MappingDeltaReviewed;
            record.ComparativeImpactReviewed = command.ComparativeImpactReviewed;
            record.TransitionPlanReviewed = command.TransitionPlanReviewed;
            record.ReviewerReference = normalizedReviewer;
            record.Notes = normalizedNotes;
            record.AssessedByUserId = userId;
            record.AssessedAtUtc = occurredAtUtc;
        }

        var afterJson = JsonSerializer.Serialize(new
        {
            record.Id,
            record.FiscalYearId,
            entityProfile = command.EntityProfile.ToString(),
            status = evaluation.RecommendedStatus.ToString(),
            evaluation.CompletedDimensions,
            evaluation.TotalDimensions,
            evaluation.IsIfrs18EffectiveForPeriod,
            evaluation.IsJscSupervisedProfile,
            record.ReviewerReference,
            record.Notes
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeSaveIfrs18Assessment,
            TargetTypeIfrs18Assessment,
            record.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_18_ASSESSED",
            TargetTypeIfrs18Assessment,
            record.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeIfrs18Assessment, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadIfrs18AssessmentAsync(context, companyId, fiscalYear, cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"IFRS 18 readiness assessment for fiscal year {command.FiscalYearId} was not found.");
    }

    private static async Task<IReadOnlyList<IfrsAuthorityVerificationDto>> LoadLatestAuthorityVerificationsAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly evaluationDate,
        CancellationToken cancellationToken)
    {
        var allRecords = await context.IfrsAuthorityVerifications
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderByDescending(a => a.VerifiedAtUtc)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        return allRecords
            .GroupBy(a => a.AuthorityCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => MapAuthorityVerification(g.First(), evaluationDate))
            .OrderBy(a => a.AuthorityCode, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task<ProductionActivationGateDto> EvaluateProductionActivationGateInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        IReadOnlyList<IfrsAuthorityVerificationDto> latestAuthorities,
        CancellationToken cancellationToken)
    {
        var hasActivePolicies = await context.AccountingPolicyVersions
            .AsNoTracking()
            .AnyAsync(
                p => p.CompanyId == companyId && p.Status == (byte)PolicyVersionStatus.Active,
                cancellationToken);

        var hasCompleteActiveMapping = await context.ReportMappingVersions
            .AsNoTracking()
            .AnyAsync(
                m => m.CompanyId == companyId &&
                     m.Status == (byte)ReportMappingVersionStatus.Active &&
                     m.CompletenessSha256 != null &&
                     m.CompletenessSha256 != string.Empty,
                cancellationToken);

        var prIfrsSignOff = latestAuthorities
            .Where(a => a.PrIfrsApproved && !string.IsNullOrWhiteSpace(a.PrIfrsReviewerReference))
            .OrderByDescending(a => a.VerifiedAtUtc)
            .ThenByDescending(a => a.Id)
            .FirstOrDefault();

        var authorityInputs = latestAuthorities
            .Select(a => new AuthorityVerificationInput(
                a.AuthorityCode,
                a.SourceTitle,
                a.VerifiedAtUtc,
                a.NextReviewDueDate,
                a.EvidenceReference,
                a.HasConflict))
            .ToArray();

        var evaluation = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: asOfDate,
            authorities: authorityInputs,
            prIfrsApproved: prIfrsSignOff is not null,
            prIfrsReviewerEvidenceReference: prIfrsSignOff?.PrIfrsReviewerReference,
            hasActivePolicies: hasActivePolicies,
            hasCompleteActiveMapping: hasCompleteActiveMapping);

        return new ProductionActivationGateDto(
            EvaluationDate: asOfDate,
            Status: evaluation.Status,
            HasPrIfrsSignOff: evaluation.HasPrIfrsSignOff,
            PrIfrsReviewerReference: prIfrsSignOff?.PrIfrsReviewerReference,
            HasActivePolicies: hasActivePolicies,
            HasCompleteActiveMapping: hasCompleteActiveMapping,
            StaleOrMissingAuthorities: evaluation.StaleOrMissingAuthorities,
            BlockingReasons: evaluation.BlockingReasons);
    }

    private static async Task<Ifrs18ReadinessAssessmentDto?> LoadIfrs18AssessmentAsync(
        LedgerFlowDbContext context,
        long companyId,
        FiscalYear fiscalYear,
        CancellationToken cancellationToken)
    {
        var record = await context.Ifrs18ReadinessAssessments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.FiscalYearId == fiscalYear.Id,
                cancellationToken);

        if (record is null)
        {
            return null;
        }

        var evaluation = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
            EntityProfile: (IfrsEntityReportingProfile)record.EntityProfile,
            FiscalYearStartDate: fiscalYear.StartDate,
            PresentationStructureReviewed: record.PresentationStructureReviewed,
            MpmInventoryReviewed: record.MpmInventoryReviewed,
            MappingDeltaReviewed: record.MappingDeltaReviewed,
            ComparativeImpactReviewed: record.ComparativeImpactReviewed,
            TransitionPlanReviewed: record.TransitionPlanReviewed,
            ReviewerReference: record.ReviewerReference));

        return new Ifrs18ReadinessAssessmentDto(
            Id: record.Id,
            CompanyId: record.CompanyId,
            FiscalYearId: record.FiscalYearId,
            FiscalYearCode: fiscalYear.Code,
            FiscalYearStartDate: fiscalYear.StartDate,
            FiscalYearEndDate: fiscalYear.EndDate,
            EntityProfile: (IfrsEntityReportingProfile)record.EntityProfile,
            Status: (Ifrs18ReadinessStatus)record.Status,
            PresentationStructureReviewed: record.PresentationStructureReviewed,
            MpmInventoryReviewed: record.MpmInventoryReviewed,
            MappingDeltaReviewed: record.MappingDeltaReviewed,
            ComparativeImpactReviewed: record.ComparativeImpactReviewed,
            TransitionPlanReviewed: record.TransitionPlanReviewed,
            ReviewerReference: record.ReviewerReference,
            Notes: record.Notes,
            AssessedByUserId: record.AssessedByUserId,
            AssessedAtUtc: record.AssessedAtUtc,
            RowVersion: EncodeRowVersion(record.RowVersion),
            Evaluation: evaluation);
    }
}
