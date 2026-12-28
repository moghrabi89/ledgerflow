namespace LedgerFlow.Domain.FinancialStatements;

public sealed class FinancialStatementPackageRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PackageCode { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public long FiscalYearId { get; set; }
    public long? ComparativeFiscalYearId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public DateOnly? ComparativeFromDate { get; set; }
    public DateOnly? ComparativeToDate { get; set; }
    public long ReportMappingVersionId { get; set; }
    public string MappingCompletenessSha256 { get; set; } = string.Empty;
    public byte EntityProfile { get; set; }
    public byte DimensionKind { get; set; }
    public long? DimensionId { get; set; }
    public byte Status { get; set; }
    public bool IsYearClosed { get; set; }
    public decimal TotalAssets { get; set; }
    public decimal TotalLiabilities { get; set; }
    public decimal TotalEquity { get; set; }
    public decimal NetIncome { get; set; }
    public decimal ClosingCash { get; set; }
    public string ContentSha256 { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string LegalClaimDisclaimer { get; set; } = string.Empty;
    public long? WorkflowApprovalRequestId { get; set; }
    public Guid CommandId { get; set; }
    public long PublishedByUserId { get; set; }
    public DateTimeOffset PublishedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class FinancialStatementPackageLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FinancialStatementPackageId { get; set; }
    public byte StatementKind { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public string LineCode { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public string? LinkedPolicyCode { get; set; }
    public decimal CurrentAmount { get; set; }
    public decimal? ComparativeAmount { get; set; }
    public decimal? VarianceAmount { get; set; }
    public decimal? VariancePercent { get; set; }
    public bool IsComputedTotal { get; set; }
}
