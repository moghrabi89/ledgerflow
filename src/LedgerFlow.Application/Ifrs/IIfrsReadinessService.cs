using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Application.Ifrs;

public interface IIfrsReadinessService
{
    Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
        IfrsReadinessActor actor,
        long? fiscalYearId,
        DateOnly? asOfDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
        IfrsReadinessActor actor,
        string? policyCode,
        IfrsEntityReportingProfile? entityProfile,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
        IfrsReadinessActor actor,
        long policyVersionId,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
        IfrsReadinessActor actor,
        CreatePolicyVersionDraftCommand command,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
        IfrsReadinessActor actor,
        UpdatePolicyVersionDraftCommand command,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
        IfrsReadinessActor actor,
        ActivatePolicyVersionCommand command,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
        IfrsReadinessActor actor,
        string policyCode,
        IfrsEntityReportingProfile entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
        IfrsReadinessActor actor,
        string? mappingCode,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
        IfrsReadinessActor actor,
        long reportMappingVersionId,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
        IfrsReadinessActor actor,
        CreateReportMappingVersionDraftCommand command,
        CancellationToken cancellationToken);

    Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
        IfrsReadinessActor actor,
        long reportMappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
        IfrsReadinessActor actor,
        ActivateReportMappingVersionCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
        IfrsReadinessActor actor,
        DateOnly? asOfDate,
        string? authorityCode,
        CancellationToken cancellationToken);

    Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
        IfrsReadinessActor actor,
        RecordAuthorityVerificationCommand command,
        CancellationToken cancellationToken);

    Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
        IfrsReadinessActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
        IfrsReadinessActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
        IfrsReadinessActor actor,
        SaveIfrs18ReadinessAssessmentCommand command,
        CancellationToken cancellationToken);
}
