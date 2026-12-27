using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Application.Ifrs;

public interface IIfrsReadinessStore
{
    Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
        long companyId,
        long? fiscalYearId,
        DateOnly asOfDate,
        string legalClaimDisclaimer,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
        long companyId,
        string? policyCode,
        IfrsEntityReportingProfile? entityProfile,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken);

    Task<PolicyActivationWorkflowContext?> GetPolicyActivationWorkflowContextAsync(
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
        long companyId,
        CreatePolicyVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
        long companyId,
        UpdatePolicyVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
        long companyId,
        ActivatePolicyVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
        long companyId,
        string policyCode,
        IfrsEntityReportingProfile entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
        long companyId,
        string? mappingCode,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken);

    Task<MappingActivationWorkflowContext?> GetMappingActivationWorkflowContextAsync(
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
        long companyId,
        CreateReportMappingVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
        long companyId,
        long reportMappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
        long companyId,
        ActivateReportMappingVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
        long companyId,
        DateOnly evaluationDate,
        string? authorityCode,
        CancellationToken cancellationToken);

    Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
        long companyId,
        RecordAuthorityVerificationCommand command,
        DateOnly evaluationDate,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken);

    Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
        long companyId,
        SaveIfrs18ReadinessAssessmentCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);
}
