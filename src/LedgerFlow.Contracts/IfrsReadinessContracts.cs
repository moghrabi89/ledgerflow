namespace LedgerFlow.Contracts;

public sealed record CreateAccountingPolicyVersionRequest(
    Guid CommandId,
    string PolicyCode,
    string Title,
    string Scope,
    string EntityProfile,
    string StandardReference,
    string StandardVersion,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference = null);

public sealed record UpdateAccountingPolicyVersionRequest(
    Guid CommandId,
    string RowVersion,
    string Title,
    string Scope,
    string EntityProfile,
    string StandardReference,
    string StandardVersion,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference = null);

public sealed record ActivateAccountingPolicyVersionRequest(
    Guid CommandId,
    string RowVersion,
    bool SupersedePriorActiveVersion = true,
    string? ReviewerReference = null,
    long? WorkflowApprovalRequestId = null);

public sealed record AccountingPolicyVersionResponse(
    long Id,
    long CompanyId,
    string PolicyCode,
    string Title,
    string Scope,
    string EntityProfile,
    string StandardReference,
    string StandardVersion,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact,
    string? ReviewerReference,
    string Status,
    long? WorkflowApprovalRequestId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string RowVersion);

public sealed record ReportMappingLineRequest(
    string LineCode,
    string StatementKind,
    string SectionCode,
    int DisplayOrder,
    string NameEn,
    string? NameAr,
    string ExpectedAccountClass,
    bool IsContraAllowed,
    string? LinkedPolicyCode = null);

public sealed record ReportAccountMappingRequest(
    long AccountId,
    string LineCode);

public sealed record CreateReportMappingVersionRequest(
    Guid CommandId,
    string MappingCode,
    string NameEn,
    string NameAr,
    string EntityProfile,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<ReportMappingLineRequest> Lines,
    IReadOnlyList<ReportAccountMappingRequest> AccountMappings,
    string? ReviewerReference = null);

public sealed record ActivateReportMappingVersionRequest(
    long FiscalYearId,
    Guid CommandId,
    string RowVersion,
    bool SupersedePriorActiveVersion = true,
    string? ReviewerReference = null,
    long? WorkflowApprovalRequestId = null);

public sealed record ReportMappingLineResponse(
    long Id,
    long ReportMappingVersionId,
    string LineCode,
    string StatementKind,
    string SectionCode,
    int DisplayOrder,
    string NameEn,
    string NameAr,
    string ExpectedAccountClass,
    bool IsContraAllowed,
    string LinkedPolicyCode);

public sealed record ReportAccountMappingResponse(
    long Id,
    long ReportMappingVersionId,
    long ReportMappingLineId,
    string LineCode,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountClass,
    bool IsPostingAccount,
    long MappedByUserId,
    DateTimeOffset MappedAtUtc);

public sealed record ReportMappingVersionResponse(
    long Id,
    long CompanyId,
    string MappingCode,
    string NameEn,
    string NameAr,
    string EntityProfile,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string Status,
    string? CompletenessSha256,
    string? ReviewerReference,
    long? WorkflowApprovalRequestId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ActivatedByUserId,
    DateTimeOffset? ActivatedAtUtc,
    string RowVersion,
    IReadOnlyList<ReportMappingLineResponse> Lines,
    IReadOnlyList<ReportAccountMappingResponse> AccountMappings);

public sealed record ReportMappingCompletenessIssueResponse(
    string Code,
    long? AccountId,
    string? AccountCode,
    string? LineCode,
    string Message,
    bool IsBlocker);

public sealed record ReportMappingCompletenessResponse(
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
    IReadOnlyList<ReportMappingCompletenessIssueResponse> Issues,
    IReadOnlyDictionary<string, decimal> LineSignedBalances);

public sealed record RecordIfrsAuthorityVerificationRequest(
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

public sealed record IfrsAuthorityVerificationResponse(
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
    string EvaluatedStatus,
    long RecordedByUserId,
    DateTimeOffset RecordedAtUtc);

public sealed record ProductionActivationGateResponse(
    DateOnly EvaluationDate,
    string Status,
    bool HasPrIfrsSignOff,
    string? PrIfrsReviewerReference,
    bool HasActivePolicies,
    bool HasCompleteActiveMapping,
    IReadOnlyList<string> StaleOrMissingAuthorities,
    IReadOnlyList<string> BlockingReasons);

public sealed record SaveIfrs18ReadinessAssessmentRequest(
    long FiscalYearId,
    Guid CommandId,
    string EntityProfile,
    bool PresentationStructureReviewed,
    bool MpmInventoryReviewed,
    bool MappingDeltaReviewed,
    bool ComparativeImpactReviewed,
    bool TransitionPlanReviewed,
    string? ReviewerReference = null,
    string? Notes = null,
    string? RowVersion = null);

public sealed record Ifrs18ReadinessEvaluationResponse(
    bool IsIfrs18EffectiveForPeriod,
    bool IsJscSupervisedProfile,
    int CompletedDimensions,
    int TotalDimensions,
    string RecommendedStatus,
    IReadOnlyList<string> MissingItems);

public sealed record Ifrs18ReadinessAssessmentResponse(
    long Id,
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly FiscalYearStartDate,
    DateOnly FiscalYearEndDate,
    string EntityProfile,
    string Status,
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
    Ifrs18ReadinessEvaluationResponse Evaluation);

public sealed record IfrsWorkspaceSummaryResponse(
    long CompanyId,
    DateOnly AsOfDate,
    long? FiscalYearId,
    string? FiscalYearCode,
    string LegalClaimDisclaimer,
    IReadOnlyList<AccountingPolicyVersionResponse> Policies,
    IReadOnlyList<ReportMappingVersionResponse> ReportMappings,
    IReadOnlyList<IfrsAuthorityVerificationResponse> LatestAuthorityVerifications,
    ProductionActivationGateResponse ProductionActivationGate,
    Ifrs18ReadinessAssessmentResponse? Ifrs18Assessment);
