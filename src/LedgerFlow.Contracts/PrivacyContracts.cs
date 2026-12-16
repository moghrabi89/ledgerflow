namespace LedgerFlow.Contracts.Privacy;

public sealed record DataGovernancePolicyContract(
    string PolicyKey,
    byte MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays);

public sealed record GovernedRecordPrivacyContract(
    string RecordType,
    byte Classification,
    string RetentionPolicyKey,
    DateOnly RetainUntil,
    bool LegalHoldActive,
    string DispositionState);
