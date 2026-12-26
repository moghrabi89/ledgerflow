namespace LedgerFlow.Domain.Treasury;

public sealed class TreasuryAccountRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Kind { get; set; }
    public long GlAccountId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string? BankName { get; set; }
    public string? AccountNumberOrIban { get; set; }
    public string? SwiftBic { get; set; }
    public decimal OverdraftLimit { get; set; }
    public decimal ImprestLimit { get; set; }
    public long? CustodianUserId { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BankStatementImportRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long TreasuryAccountId { get; set; }
    public long? InboxMessageId { get; set; }
    public string StatementReference { get; set; } = string.Empty;
    public string FingerprintSha256 { get; set; } = string.Empty;
    public DateOnly StatementStartDate { get; set; }
    public DateOnly StatementEndDate { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal ClosingBalance { get; set; }
    public int LineCount { get; set; }
    public DateTimeOffset ImportedAtUtc { get; set; }
    public long ImportedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BankStatementLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BankStatementImportId { get; set; }
    public int LineNumber { get; set; }
    public DateOnly BookingDate { get; set; }
    public DateOnly ValueDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public decimal SignedAmount { get; set; }
    public decimal? RunningBalance { get; set; }
    public int Status { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BankReconciliationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long TreasuryAccountId { get; set; }
    public long BankStatementImportId { get; set; }
    public DateOnly StatementDate { get; set; }
    public decimal BookBalance { get; set; }
    public decimal StatementClosingBalance { get; set; }
    public decimal OutstandingDepositsTotal { get; set; }
    public decimal UnpresentedChequesTotal { get; set; }
    public decimal Difference { get; set; }
    public int Status { get; set; }
    public DateTimeOffset? FinalizedAtUtc { get; set; }
    public long? FinalizedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BankReconciliationMatchRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BankReconciliationId { get; set; }
    public long BankStatementLineId { get; set; }
    public long JournalEntryLineId { get; set; }
    public decimal MatchedAmount { get; set; }
    public string MatchEvidence { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class ChequeRegisterRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long TreasuryAccountId { get; set; }
    public int Direction { get; set; }
    public string ChequeNumber { get; set; } = string.Empty;
    public long? PartyId { get; set; }
    public long? VoucherId { get; set; }
    public long? ClearingJournalEntryId { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? BounceReason { get; set; }
    public long? ReplacementChequeId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TreasuryTransferRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string TransferNumber { get; set; } = string.Empty;
    public long SourceTreasuryAccountId { get; set; }
    public long DestinationTreasuryAccountId { get; set; }
    public DateOnly TransferDate { get; set; }
    public decimal SourceAmount { get; set; }
    public string SourceCurrencyCode { get; set; } = string.Empty;
    public decimal ExchangeRate { get; set; }
    public decimal BaseAmount { get; set; }
    public long? JournalEntryId { get; set; }
    public int Status { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TreasuryAdjustmentRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string AdjustmentNumber { get; set; } = string.Empty;
    public long TreasuryAccountId { get; set; }
    public long OffsetAccountId { get; set; }
    public int Kind { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal ExchangeRate { get; set; }
    public decimal BaseAmount { get; set; }
    public long? JournalEntryId { get; set; }
    public int Status { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
