using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.FinancialStatements;

namespace LedgerFlow.Application.FinancialStatements;

public sealed class FinancialStatementService(
    IFinancialStatementStore store,
    WorkflowApprovalGate? workflowApprovalGate = null,
    TimeProvider? timeProvider = null) : IFinancialStatementService
{
    public const string PermissionDeniedErrorCode = "FS_PERMISSION_DENIED";
    public const string ResourceNotFoundErrorCode = "FS_RESOURCE_NOT_FOUND";
    public const string InvalidCommandErrorCode = "FS_INVALID_COMMAND";
    public const string WorkflowApprovalRequiredErrorCode = "FS_WORKFLOW_APPROVAL_REQUIRED";
    public const string PublishContentDriftErrorCode = "FS_PUBLISH_CONTENT_DRIFT";
    public const string DimensionalPublishRejectedErrorCode = "FS_DIMENSIONAL_PUBLISH_REJECTED";

    public const string PublishWorkflowPolicyKey = "financial-statement-publish";
    public const string PublishWorkflowSubjectType = "FinancialStatementPackage";

    private readonly IFinancialStatementStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static WorkflowPayloadBinding BuildPackagePublishWorkflowBinding(
        string contentSha256,
        long payloadVersion = 1L)
    {
        if (string.IsNullOrWhiteSpace(contentSha256))
        {
            throw new FinancialStatementDomainException(
                InvalidCommandErrorCode,
                "A non-empty ContentSha256 is required to bind a financial statement publish workflow.");
        }

        if (payloadVersion < 1L)
        {
            throw new FinancialStatementDomainException(
                InvalidCommandErrorCode,
                "PayloadVersion must be at least 1.");
        }

        return new WorkflowPayloadBinding(payloadVersion, contentSha256.Trim().ToLowerInvariant());
    }

    public Task<FinancialStatementPackageDto> GeneratePackageAsync(
        FinancialStatementActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.ReportsView);
        ValidateGenerateQuery(query);

        return _store.GeneratePackageAsync(actor.CompanyId, query, cancellationToken);
    }

    public Task<FinancialStatementNotesDto> GetNotesAsync(
        FinancialStatementActor actor,
        long? fiscalYearId,
        DateOnly? asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ReportsView);

        if (fiscalYearId.HasValue)
        {
            EnsurePositiveId(fiscalYearId.Value, "FiscalYearId");
        }

        var effectiveDate = asOfDate ?? DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        return _store.GetNotesAsync(actor.CompanyId, fiscalYearId, effectiveDate, cancellationToken);
    }

    public Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
        FinancialStatementActor actor,
        FinancialStatementDrilldownQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.ReportsView);

        EnsurePositiveId(query.ReportMappingVersionId, "ReportMappingVersionId");
        if (string.IsNullOrWhiteSpace(query.LineCode))
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                "LineCode is required for financial statement drill-down.");
        }

        if (query.FromDate == default || query.ToDate == default)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                "FromDate and ToDate are required for financial statement drill-down.");
        }

        if (query.ToDate < query.FromDate)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"ToDate ({query.ToDate:yyyy-MM-dd}) cannot precede FromDate ({query.FromDate:yyyy-MM-dd}).");
        }

        ValidateDimensionFilter(query.DimensionKind, query.DimensionId);

        return _store.GetLineDrilldownAsync(actor.CompanyId, query, cancellationToken);
    }

    public async Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
        FinancialStatementActor actor,
        PublishFinancialStatementPackageCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FinancialStatementsPublish);
        EnsureValidCommandId(command.CommandId);

        var normalizedCode = command.PackageCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(normalizedCode) || normalizedCode.Length > 64)
        {
            throw new FinancialStatementDomainException(
                InvalidCommandErrorCode,
                "PackageCode is required and must not exceed 64 characters.");
        }

        if (command.DimensionKind != FinancialStatementDimensionKind.None || command.DimensionId.HasValue)
        {
            throw new FinancialStatementDomainException(
                DimensionalPublishRejectedErrorCode,
                "Published statutory financial statement packages must be full-company balanced statements; dimensional subsets cannot be published.");
        }

        var previewQuery = new GenerateFinancialStatementQuery(
            FiscalYearId: command.FiscalYearId,
            FromDate: command.FromDate,
            ToDate: command.ToDate,
            ComparativeFiscalYearId: command.ComparativeFiscalYearId,
            ComparativeFromDate: command.ComparativeFromDate,
            ComparativeToDate: command.ComparativeToDate,
            ReportMappingVersionId: command.ReportMappingVersionId,
            DimensionKind: FinancialStatementDimensionKind.None,
            DimensionId: null,
            IncludeNotes: false);

        ValidateGenerateQuery(previewQuery);

        var occurredAtUtc = _timeProvider.GetUtcNow();
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;
        string? expectedContentSha256 = null;

        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                PublishWorkflowPolicyKey,
                occurredAtUtc.UtcDateTime,
                cancellationToken);

            var preview = await _store.GeneratePackageAsync(
                actor.CompanyId,
                previewQuery,
                cancellationToken);

            if (preview.IsDimensionalSubset)
            {
                throw new FinancialStatementDomainException(
                    DimensionalPublishRejectedErrorCode,
                    "Published statutory financial statement packages must be full-company balanced statements; dimensional subsets cannot be published.");
            }

            expectedContentSha256 = preview.ContentSha256;

            var binding = BuildPackagePublishWorkflowBinding(preview.ContentSha256);
            var gateResult = await _workflowApprovalGate.CheckAsync(
                actor.CompanyId,
                PublishWorkflowPolicyKey,
                PublishWorkflowSubjectType,
                preview.FiscalYearId,
                binding,
                cancellationToken);

            if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                gateResult.Workflow is not null)
            {
                resolvedWorkflowRequestId = gateResult.Workflow.Id;
            }
            else if (isPolicyRequired)
            {
                throw new FinancialStatementDomainException(
                    WorkflowApprovalRequiredErrorCode,
                    gateResult.Message ?? "An approved workflow is required to publish this financial statement package.");
            }
        }

        return await _store.PublishPackageAsync(
            actor.CompanyId,
            command,
            resolvedWorkflowRequestId,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken,
            expectedContentSha256);
    }

    public Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
        FinancialStatementActor actor,
        string? packageCode,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ReportsView);

        if (fiscalYearId.HasValue)
        {
            EnsurePositiveId(fiscalYearId.Value, "FiscalYearId");
        }

        return _store.ListPublishedPackagesAsync(
            actor.CompanyId,
            packageCode,
            fiscalYearId,
            cancellationToken);
    }

    public Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
        FinancialStatementActor actor,
        long packageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ReportsView);
        EnsurePositiveId(packageId, "PackageId");

        return _store.GetPublishedPackageAsync(actor.CompanyId, packageId, cancellationToken);
    }

    private static void ValidateGenerateQuery(GenerateFinancialStatementQuery query)
    {
        if (query.FiscalYearId.HasValue)
        {
            EnsurePositiveId(query.FiscalYearId.Value, "FiscalYearId");
        }

        if (query.ComparativeFiscalYearId.HasValue)
        {
            EnsurePositiveId(query.ComparativeFiscalYearId.Value, "ComparativeFiscalYearId");
        }

        if (query.ReportMappingVersionId.HasValue)
        {
            EnsurePositiveId(query.ReportMappingVersionId.Value, "ReportMappingVersionId");
        }

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.ToDate.Value < query.FromDate.Value)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"ToDate ({query.ToDate.Value:yyyy-MM-dd}) cannot precede FromDate ({query.FromDate.Value:yyyy-MM-dd}).");
        }

        if (query.ComparativeFromDate.HasValue != query.ComparativeToDate.HasValue &&
            !query.ComparativeFiscalYearId.HasValue)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                "Both ComparativeFromDate and ComparativeToDate must be provided when ComparativeFiscalYearId is not specified.");
        }

        if (query.ComparativeFromDate.HasValue &&
            query.ComparativeToDate.HasValue &&
            query.ComparativeToDate.Value < query.ComparativeFromDate.Value)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"ComparativeToDate ({query.ComparativeToDate.Value:yyyy-MM-dd}) cannot precede ComparativeFromDate ({query.ComparativeFromDate.Value:yyyy-MM-dd}).");
        }

        ValidateDimensionFilter(query.DimensionKind, query.DimensionId);
    }

    private static void ValidateDimensionFilter(
        FinancialStatementDimensionKind dimensionKind,
        long? dimensionId)
    {
        if (!Enum.IsDefined(dimensionKind))
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"Financial statement dimension kind '{dimensionKind}' is invalid.");
        }

        if (dimensionKind == FinancialStatementDimensionKind.None)
        {
            if (dimensionId.HasValue)
            {
                throw new FinancialStatementDomainException(
                    FinancialStatementRules.InvalidInputErrorCode,
                    "DimensionId cannot be supplied when DimensionKind is None.");
            }

            return;
        }

        if (!dimensionId.HasValue || dimensionId.Value < 1)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"A positive DimensionId is required when DimensionKind is '{dimensionKind}'.");
        }
    }

    private static void EnsurePermission(FinancialStatementActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new FinancialStatementDomainException(
                PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this financial statement operation.");
        }
    }

    private static void EnsurePositiveId(long id, string name)
    {
        if (id < 1)
        {
            throw new FinancialStatementDomainException(
                InvalidCommandErrorCode,
                $"{name} must be a positive identifier.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new FinancialStatementDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required for idempotent financial statement publication.");
        }
    }
}
