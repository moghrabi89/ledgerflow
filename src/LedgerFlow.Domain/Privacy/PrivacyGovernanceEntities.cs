namespace LedgerFlow.Domain.Privacy;

public sealed class PrivacyRetentionPolicy
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PolicyKey { get; set; } = string.Empty;
    public byte MinimumClassification { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public int RetentionDays { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyGovernedRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public long RecordId { get; set; }
    public byte Classification { get; set; }
    public long RetentionPolicyId { get; set; }
    public DateOnly RecordDate { get; set; }
    public DateOnly RetentionUntil { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyLegalHold
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PrivacyGovernedRecordId { get; set; }
    public string HoldKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime PlacedAtUtc { get; set; }
    public long PlacedByUserId { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public long? ReleasedByUserId { get; set; }
    public string? ReleaseReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
