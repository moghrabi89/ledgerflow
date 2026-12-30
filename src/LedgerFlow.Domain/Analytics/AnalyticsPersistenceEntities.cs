namespace LedgerFlow.Domain.Analytics;

public sealed class AnalyticsKpiTarget
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? FiscalYearId { get; set; }
    public string KpiCode { get; set; } = string.Empty;
    public byte Direction { get; set; }
    public decimal TargetValue { get; set; }
    public decimal WarningThreshold { get; set; }
    public decimal CriticalThreshold { get; set; }
    public byte Status { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid CommandId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AnalyticsSavedReport
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ReportCode { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public byte Kind { get; set; }
    public byte Status { get; set; }
    public string DefinitionJson { get; set; } = string.Empty;
    public bool IsShared { get; set; }
    public string? Description { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid CommandId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AnalyticsManagementPack
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PackCode { get; set; } = string.Empty;
    public long FiscalYearId { get; set; }
    public long? AccountingPeriodId { get; set; }
    public DateOnly AsOfDate { get; set; }
    public string TitleEn { get; set; } = string.Empty;
    public string TitleAr { get; set; } = string.Empty;
    public int KpiCount { get; set; }
    public int WarningCount { get; set; }
    public int CriticalCount { get; set; }
    public string ManifestJson { get; set; } = string.Empty;
    public byte[] ManifestSha256 { get; set; } = [];
    public long GeneratedByUserId { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
    public string? Notes { get; set; }
    public Guid CommandId { get; set; }
}
