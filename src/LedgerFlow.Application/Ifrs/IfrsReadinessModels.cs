using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Application.Ifrs;

public sealed record IfrsReadinessActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record AccountingPolicyVersionDto(
    long Id,
    long CompanyId,
    string PolicyCode,
    string Title,
    AccountingPolicyScope Scope,
    IfrsEntityReportingProfile EntityProfile,
    string StandardReference,
    string StandardVersion,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference,
    PolicyVersionStatus Status,
    long? WorkflowApprovalRequestId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string RowVersion);

public sealed record ReportMappingLineDto(
    long Id,
    long ReportMappingVersionId,
    string LineCode,
    ReportStatementKind StatementKind,
    string SectionCode,
    int DisplayOrder,
    string NameEn,
    string NameAr,
    AccountClass ExpectedAccountClass,
    bool IsContraAllowed,
    string LinkedPolicyCode);

public sealed record ReportAccountMappingDto(
    long Id,
    long ReportMappingVersionId,
    long ReportMappingLineId,
    string LineCode,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    AccountClass AccountClass,
    bool IsPostingAccount,
    long MappedByUserId,
    DateTimeOffset MappedAtUtc);

public sealed record ReportMappingVersionDto(
    long Id,
    long CompanyId,
    string MappingCode,
    string NameEn,
    string NameAr,
    IfrsEntityReportingProfile EntityProfile,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    ReportMappingVersionStatus Status,
    string? CompletenessSha256,
    string? ReviewerReference,
    long? WorkflowApprovalRequestId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    string RowVersion,
    IReadOnlyList<ReportMappingLineDto> Lines,
    IReadOnlyList<ReportAccountMappingDto> AccountMappings);

public sealed record ReportMappingCompletenessResultDto(
    long ReportMappingVersionId,
    string MappingCode,
    int VersionNumber,
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly FiscalYearStartDate,
    DateOnly FiscalYearEndDate,
    bool IsComplete,
    int MappedAccountCount,
    int UnmappedNonZeroAccountCount,
    int DuplicateAccountCount,
    decimal TotalMappedDebit,
    decimal TotalMappedCredit,
    string ContentSha256,
    IReadOnlyList<MappingCompletenessIssue> Issues,
    IReadOnlyDictionary<string, decimal> LineSignedBalances);

public sealed record IfrsAuthorityVerificationDto(
    long Id,
    long CompanyId,
    string AuthorityCode,
    string SourceTitle,
    string SourceReference,
    DateTimeOffset VerifiedAtUtc,
    DateOnly NextReviewDueDate,
    bool HasConflict,
    string EvidenceReference,
    bool PrIfrsApproved,
    string? PrIfrsReviewerReference,
    AuthorityVerificationStatus EvaluatedStatus,
    long RecordedByUserId,
    DateTimeOffset RecordedAtUtc);

public sealed record ProductionActivationGateDto(
    DateOnly EvaluationDate,
    ProductionActivationGateStatus Status,
    bool HasPrIfrsSignOff,
    string? PrIfrsReviewerReference,
    bool HasActivePolicies,
    bool HasCompleteActiveMapping,
    IReadOnlyList<string> StaleOrMissingAuthorities,
    IReadOnlyList<string> BlockingReasons);

public sealed record Ifrs18ReadinessAssessmentDto(
    long Id,
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly FiscalYearStartDate,
    DateOnly FiscalYearEndDate,
    IfrsEntityReportingProfile EntityProfile,
    Ifrs18ReadinessStatus Status,
    bool PresentationStructureReviewed,
    bool MpmInventoryReviewed,
    bool MappingDeltaReviewed,
    bool ComparativeImpactReviewed,
    bool TransitionPlanReviewed,
    string? ReviewerReference,
    string? Notes,
    long AssessedByUserId,
    DateTimeOffset AssessedAtUtc,
    string RowVersion,
    Ifrs18ReadinessEvaluation Evaluation);

public sealed record IfrsWorkspaceSummaryDto(
    long CompanyId,
    DateOnly AsOfDate,
    long? FiscalYearId,
    string? FiscalYearCode,
    string LegalClaimDisclaimer,
    IReadOnlyList<AccountingPolicyVersionDto> Policies,
    IReadOnlyList<ReportMappingVersionDto> ReportMappings,
    IReadOnlyList<IfrsAuthorityVerificationDto> LatestAuthorityVerifications,
    ProductionActivationGateDto ProductionActivationGate,
    Ifrs18ReadinessAssessmentDto? Ifrs18Assessment);

public sealed record CreatePolicyVersionDraftCommand(
    Guid CommandId,
    string PolicyCode,
    string Title,
    AccountingPolicyScope Scope,
    IfrsEntityReportingProfile EntityProfile,
    string StandardReference,
    string StandardVersion,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference = null);

public sealed record UpdatePolicyVersionDraftCommand(
    long PolicyVersionId,
    Guid CommandId,
    string RowVersion,
    string Title,
    AccountingPolicyScope Scope,
    IfrsEntityReportingProfile EntityProfile,
    string StandardReference,
    string StandardVersion,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference = null);

public sealed record ActivatePolicyVersionCommand(
    long PolicyVersionId,
    Guid CommandId,
    string RowVersion,
    bool SupersedePriorActiveVersion = true,
    string? ReviewerReference = null,
    long? WorkflowApprovalRequestId = null);

public sealed record ReportMappingLineInput(
    string LineCode,
    ReportStatementKind StatementKind,
    string SectionCode,
    int DisplayOrder,
    string NameEn,
    string? NameAr,
    AccountClass ExpectedAccountClass,
    bool IsContraAllowed,
    string? LinkedPolicyCode);

public sealed record ReportAccountMappingInput(
    long AccountId,
    string LineCode);

public sealed record CreateReportMappingVersionDraftCommand(
    Guid CommandId,
    string MappingCode,
    string NameEn,
    string NameAr,
    IfrsEntityReportingProfile EntityProfile,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<ReportMappingLineInput> Lines,
    IReadOnlyList<ReportAccountMappingInput> AccountMappings,
    string? ReviewerReference = null);

public sealed record ActivateReportMappingVersionCommand(
    long ReportMappingVersionId,
    long FiscalYearId,
    Guid CommandId,
    string RowVersion,
    bool SupersedePriorActiveVersion = true,
    string? ReviewerReference = null,
    long? WorkflowApprovalRequestId = null);

public sealed record RecordAuthorityVerificationCommand(
    Guid CommandId,
    string AuthorityCode,
    string SourceTitle,
    string SourceReference,
    DateTimeOffset VerifiedAtUtc,
    DateOnly NextReviewDueDate,
    bool HasConflict,
    string EvidenceReference,
    bool PrIfrsApproved = false,
    string? PrIfrsReviewerReference = null);

public sealed record SaveIfrs18ReadinessAssessmentCommand(
    long FiscalYearId,
    Guid CommandId,
    IfrsEntityReportingProfile EntityProfile,
    bool PresentationStructureReviewed,
    bool MpmInventoryReviewed,
    bool MappingDeltaReviewed,
    bool ComparativeImpactReviewed,
    bool TransitionPlanReviewed,
    string? ReviewerReference = null,
    string? Notes = null,
    string? RowVersion = null);

public sealed record PolicyActivationWorkflowContext(
    long PolicyVersionId,
    string PolicyCode,
    IfrsEntityReportingProfile EntityProfile,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    PolicyVersionStatus Status,
    byte[] RowVersion);

public sealed record MappingActivationWorkflowContext(
    long ReportMappingVersionId,
    string MappingCode,
    IfrsEntityReportingProfile EntityProfile,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    ReportMappingVersionStatus Status,
    byte[] RowVersion);
