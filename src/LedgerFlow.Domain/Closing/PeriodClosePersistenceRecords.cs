namespace LedgerFlow.Domain.Closing;

public sealed class PeriodCloseRunRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public long AccountingPeriodId { get; set; }
    public byte Mode { get; set; }
    public byte Status { get; set; }
    public Guid CommandId { get; set; }
    public int BlockingCount { get; set; }
    public int WarningCount { get; set; }
    public long InitiatedByUserId { get; set; }
    public DateTimeOffset InitiatedAtUtc { get; set; }
    public long? CompletedByUserId { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public long? ReopenedByUserId { get; set; }
    public DateTimeOffset? ReopenedAtUtc { get; set; }
    public string? ReopenReason { get; set; }
    public long? ReopenWorkflowRequestId { get; set; }
    public string? Notes { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PeriodCloseChecklistItemRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PeriodCloseRunId { get; set; }
    public byte Category { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsMandatoryBlocker { get; set; }
    public byte Status { get; set; }
    public decimal VarianceAmount { get; set; }
    public int OpenExceptionCount { get; set; }
    public bool IsCompleted { get; set; }
    public string Summary { get; set; } = string.Empty;
    public DateTimeOffset EvaluatedAtUtc { get; set; }
}

public sealed class YearEndCloseRunRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public long RetainedEarningsAccountId { get; set; }
    public long? ClosingJournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public byte Status { get; set; }
    public decimal NetIncome { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public string SnapshotSha256 { get; set; } = string.Empty;
    public Guid CommandId { get; set; }
    public long ClosedByUserId { get; set; }
    public DateTimeOffset ClosedAtUtc { get; set; }
    public long? ReversedByUserId { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public string? ReversalReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FiscalYearOpeningBalanceSnapshotRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long YearEndCloseRunId { get; set; }
    public long FiscalYearId { get; set; }
    public long AccountId { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public byte AccountClass { get; set; }
    public decimal OpeningDebit { get; set; }
    public decimal OpeningCredit { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class PeriodCloseAuditEvidenceRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? PeriodCloseRunId { get; set; }
    public long? YearEndCloseRunId { get; set; }
    public byte EvidenceType { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public long CapturedByUserId { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
}
