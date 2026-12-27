using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Domain.Ifrs;

public enum IfrsEntityReportingProfile : byte
{
    GeneralCommercialSme = 1,
    PublicShareholdingJsc = 2,
    RegulatedFinancialInstitution = 3,
    NonProfitEntity = 4
}

public enum AccountingPolicyScope : byte
{
    PresentationOfFinancialStatements = 1,
    Inventories = 2,
    PropertyPlantAndEquipment = 3,
    ImpairmentOfAssets = 4,
    ForeignCurrency = 5,
    RevenueFromContracts = 6,
    TaxesAndLevies = 7,
    AccountingPoliciesAndEstimates = 8
}

public enum PolicyVersionStatus : byte
{
    Draft = 1,
    Active = 2,
    Superseded = 3,
    Retired = 4
}

public enum ReportStatementKind : byte
{
    StatementOfFinancialPosition = 1,
    StatementOfProfitOrLossAndOci = 2,
    StatementOfChangesInEquity = 3,
    StatementOfCashFlows = 4
}

public enum ReportMappingVersionStatus : byte
{
    Draft = 1,
    Active = 2,
    Superseded = 3,
    Retired = 4
}

public enum AuthorityVerificationStatus : byte
{
    Verified = 1,
    Stale = 2,
    Missing = 3,
    Conflicted = 4
}

public enum Ifrs18ReadinessStatus : byte
{
    NotStarted = 1,
    InAssessment = 2,
    ReadyForReview = 3,
    ProfessionallyReviewed = 4
}

public enum ProductionActivationGateStatus : byte
{
    Blocked = 1,
    EligibleForProduction = 2
}

public sealed record AccountingPolicyVersionSpec(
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
    string? ReviewerReference,
    PolicyVersionStatus Status,
    int VersionNumber);

public sealed record ExistingPolicyInterval(
    long PolicyVersionId,
    string PolicyCode,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    PolicyVersionStatus Status,
    IfrsEntityReportingProfile? EntityProfile = null);

public sealed record ReportMappingLineSpec(
    string LineCode,
    ReportStatementKind StatementKind,
    string SectionCode,
    int DisplayOrder,
    string NameEn,
    string? NameAr,
    AccountClass ExpectedAccountClass,
    bool IsContraAllowed,
    string? LinkedPolicyCode);

public sealed record ReportAccountMappingSpec(
    long AccountId,
    string AccountCode,
    AccountClass AccountClass,
    bool IsPostingAccount,
    string LineCode,
    decimal NetDebit,
    decimal NetCredit);

public sealed record AccountBalanceSnapshotForMapping(
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    bool IsPostingAccount,
    decimal NetDebit,
    decimal NetCredit);

public sealed record MappingCompletenessIssue(
    string Code,
    long? AccountId,
    string? AccountCode,
    string? LineCode,
    string Message,
    bool IsBlocker);

public sealed record MappingCompletenessEvaluation(
    bool IsComplete,
    int MappedAccountCount,
    int UnmappedNonZeroAccountCount,
    int DuplicateAccountCount,
    decimal TotalMappedDebit,
    decimal TotalMappedCredit,
    IReadOnlyList<MappingCompletenessIssue> Issues,
    string ContentSha256,
    IReadOnlyDictionary<string, decimal>? LineSignedBalances = null);

public sealed record AuthorityVerificationInput(
    string AuthorityCode,
    string SourceTitle,
    DateTimeOffset? VerifiedAtUtc,
    DateOnly? NextReviewDueDate,
    string? EvidenceReference,
    bool HasConflict);

public sealed record ProductionActivationEvaluation(
    ProductionActivationGateStatus Status,
    bool HasPrIfrsSignOff,
    IReadOnlyList<string> StaleOrMissingAuthorities,
    IReadOnlyList<string> BlockingReasons);

public sealed record Ifrs18ReadinessInput(
    IfrsEntityReportingProfile EntityProfile,
    DateOnly FiscalYearStartDate,
    bool PresentationStructureReviewed,
    bool MpmInventoryReviewed,
    bool MappingDeltaReviewed,
    bool ComparativeImpactReviewed,
    bool TransitionPlanReviewed,
    string? ReviewerReference);

public sealed record Ifrs18ReadinessEvaluation(
    bool IsIfrs18EffectiveForPeriod,
    bool IsJscSupervisedProfile,
    int CompletedDimensions,
    int TotalDimensions,
    Ifrs18ReadinessStatus RecommendedStatus,
    IReadOnlyList<string> MissingItems);
