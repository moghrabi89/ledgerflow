namespace LedgerFlow.Domain.Currencies;

public sealed class CurrencyMaster
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public byte Scale { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ExchangeRateRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string TransactionCurrencyCode { get; set; } = string.Empty;
    public string BaseCurrencyCode { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? SourceReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class JournalLineCurrencyFact
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long JournalEntryLineId { get; set; }
    public string TransactionCurrencyCode { get; set; } = string.Empty;
    public decimal TransactionAmount { get; set; }
    public string BaseCurrencyCode { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public DateOnly RateEffectiveDate { get; set; }
    public string RateSource { get; set; } = string.Empty;
    public string? RateSourceReference { get; set; }
    public long? ExchangeRateRecordId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}


public sealed class FxRevaluationRun
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RunKey { get; set; } = string.Empty;
    public DateOnly RevaluationDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public string TransactionCurrencyCode { get; set; } = string.Empty;
    public string BaseCurrencyCode { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public DateOnly RateEffectiveDate { get; set; }
    public string RateSource { get; set; } = string.Empty;
    public string? RateSourceReference { get; set; }
    public long? ExchangeRateRecordId { get; set; }
    public long UnrealizedGainAccountId { get; set; }
    public long UnrealizedLossAccountId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public byte Status { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTime? ReversedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FxRevaluationLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FxRevaluationRunId { get; set; }
    public long SourceJournalLineCurrencyFactId { get; set; }
    public byte ExposureKind { get; set; }
    public decimal OpenTransactionAmount { get; set; }
    public decimal PriorBaseCarryingAmount { get; set; }
    public decimal RevaluedBaseAmount { get; set; }
    public decimal SignedGainLossAmount { get; set; }
    public bool IsActiveEffect { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
