namespace LedgerFlow.Contracts;

public sealed record CompanyResponse(
    long Id,
    string Code,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string BaseCurrencyCode,
    byte CurrencyScale,
    bool IsActive,
    string RowVersion);

public sealed record CompanySettingsResponse(
    byte DefaultFiscalStartMonth,
    byte DefaultFiscalStartDay,
    short RetentionYears,
    bool LegalHoldEnabled,
    bool AllowSoftClose,
    bool RequireReversalReason,
    string TimeZoneId,
    string RowVersion,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record UpdateCompanySettingsRequest(
    byte DefaultFiscalStartMonth,
    byte DefaultFiscalStartDay,
    short RetentionYears,
    bool LegalHoldEnabled,
    bool AllowSoftClose,
    bool RequireReversalReason,
    string TimeZoneId,
    string RowVersion,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);
