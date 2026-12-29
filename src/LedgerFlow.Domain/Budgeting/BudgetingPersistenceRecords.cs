namespace LedgerFlow.Domain.Budgeting;

public sealed class BudgetVersionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public string BudgetCode { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public byte Kind { get; set; }
    public int VersionNumber { get; set; }
    public byte Status { get; set; }
    public decimal WarningThresholdPercent { get; set; } = 85.00m;
    public decimal ExceededThresholdPercent { get; set; } = 100.00m;
    public decimal TotalPlannedAmount { get; set; }
    public string? ContentSha256 { get; set; }
    public string? Notes { get; set; }
    public long? WorkflowApprovalRequestId { get; set; }
    public Guid CommandId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public long? LockedByUserId { get; set; }
    public DateTimeOffset? LockedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BudgetLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BudgetVersionId { get; set; }
    public long AccountId { get; set; }
    public long AccountingPeriodId { get; set; }
    public long? BranchId { get; set; }
    public long? DepartmentId { get; set; }
    public long? CostCenterId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProfitCenterId { get; set; }
    public string DimensionKey { get; set; } = string.Empty;
    public decimal PlannedAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class BudgetRevisionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BudgetVersionId { get; set; }
    public int RevisionNo { get; set; }
    public byte Kind { get; set; }
    public byte Status { get; set; }
    public decimal NetDeltaAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long? WorkflowApprovalRequestId { get; set; }
    public Guid CommandId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BudgetRevisionLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BudgetRevisionId { get; set; }
    public long AccountId { get; set; }
    public long AccountingPeriodId { get; set; }
    public long? BranchId { get; set; }
    public long? DepartmentId { get; set; }
    public long? CostCenterId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProfitCenterId { get; set; }
    public string DimensionKey { get; set; } = string.Empty;
    public decimal PreviousAmount { get; set; }
    public decimal DeltaAmount { get; set; }
    public decimal NewAmount { get; set; }
}
