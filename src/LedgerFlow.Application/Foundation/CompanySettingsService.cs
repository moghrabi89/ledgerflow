using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Foundation;

public sealed record CompanyProfileSnapshot(
    long Id,
    string Code,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string BaseCurrencyCode,
    byte CurrencyScale,
    bool IsActive,
    byte[] RowVersion,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record CompanySettingsSnapshot(
    long CompanyId,
    byte DefaultFiscalStartMonth,
    byte DefaultFiscalStartDay,
    short RetentionYears,
    bool LegalHoldEnabled,
    bool AllowSoftClose,
    bool RequireReversalReason,
    string TimeZoneId,
    byte[] RowVersion,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record CompanySettingsActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record UpdateCompanySettingsCommand(
    byte DefaultFiscalStartMonth,
    byte DefaultFiscalStartDay,
    short RetentionYears,
    bool LegalHoldEnabled,
    bool AllowSoftClose,
    bool RequireReversalReason,
    string TimeZoneId,
    byte[] RowVersion,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record CompanySettingsMutation(
    byte DefaultFiscalStartMonth,
    byte DefaultFiscalStartDay,
    short RetentionYears,
    bool LegalHoldEnabled,
    bool AllowSoftClose,
    bool RequireReversalReason,
    string TimeZoneId,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public enum CompanySettingsStoreUpdateStatus
{
    Updated = 0,
    NotFound = 1,
    ConcurrencyConflict = 2
}

public sealed record CompanySettingsStoreUpdateResult(
    CompanySettingsStoreUpdateStatus Status,
    CompanySettingsSnapshot? Settings);

public enum CompanySettingsUpdateStatus
{
    Updated = 0,
    NotFound = 1,
    Forbidden = 2,
    ConcurrencyConflict = 3,
    ValidationFailed = 4
}

public sealed record CompanySettingsUpdateResult(
    CompanySettingsUpdateStatus Status,
    CompanySettingsSnapshot? Settings,
    IReadOnlyList<string> ValidationErrors);

public interface ICompanySettingsStore
{
    Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<CompanySettingsSnapshot?> GetSettingsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CompanySettingsMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public sealed class CompanySettingsService(ICompanySettingsStore store)
{
    public Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        store.GetCompanyAsync(companyId, cancellationToken);

    public Task<CompanySettingsSnapshot?> GetSettingsAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        store.GetSettingsAsync(companyId, cancellationToken);

    public async Task<CompanySettingsUpdateResult> UpdateSettingsAsync(
        CompanySettingsActor actor,
        UpdateCompanySettingsCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.SettingsManage))
        {
            return new CompanySettingsUpdateResult(
                CompanySettingsUpdateStatus.Forbidden,
                null,
                []);
        }

        var errors = Validate(command);
        if (errors.Count > 0)
        {
            return new CompanySettingsUpdateResult(
                CompanySettingsUpdateStatus.ValidationFailed,
                null,
                errors);
        }

        var mutation = new CompanySettingsMutation(
            command.DefaultFiscalStartMonth,
            command.DefaultFiscalStartDay,
            command.RetentionYears,
            command.LegalHoldEnabled,
            command.AllowSoftClose,
            command.RequireReversalReason,
            command.TimeZoneId.Trim(),
            NormalizeOptional(command.ReportHeaderEn),
            NormalizeOptional(command.ReportHeaderAr),
            NormalizeOptional(command.ReportLogoAssetName));

        var storeResult = await store.UpdateSettingsAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            mutation,
            command.RowVersion,
            cancellationToken);

        return storeResult.Status switch
        {
            CompanySettingsStoreUpdateStatus.Updated => new CompanySettingsUpdateResult(
                CompanySettingsUpdateStatus.Updated,
                storeResult.Settings,
                []),
            CompanySettingsStoreUpdateStatus.NotFound => new CompanySettingsUpdateResult(
                CompanySettingsUpdateStatus.NotFound,
                null,
                []),
            CompanySettingsStoreUpdateStatus.ConcurrencyConflict => new CompanySettingsUpdateResult(
                CompanySettingsUpdateStatus.ConcurrencyConflict,
                null,
                []),
            _ => throw new InvalidOperationException("Unknown company settings store result.")
        };
    }

    private static List<string> Validate(UpdateCompanySettingsCommand command)
    {
        var errors = new List<string>();

        if (command.DefaultFiscalStartMonth is < 1 or > 12)
        {
            errors.Add("DefaultFiscalStartMonth must be between 1 and 12.");
        }

        if (command.DefaultFiscalStartDay < 1)
        {
            errors.Add("DefaultFiscalStartDay must be at least 1.");
        }
        else if (command.DefaultFiscalStartMonth is >= 1 and <= 12)
        {
            var maximumDay = DateTime.DaysInMonth(2000, command.DefaultFiscalStartMonth);
            if (command.DefaultFiscalStartDay > maximumDay)
            {
                errors.Add("DefaultFiscalStartDay is not valid for DefaultFiscalStartMonth.");
            }
        }
        else if (command.DefaultFiscalStartDay > 31)
        {
            errors.Add("DefaultFiscalStartDay must not exceed 31.");
        }

        if (command.RetentionYears < 0)
        {
            errors.Add("RetentionYears cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(command.TimeZoneId))
        {
            errors.Add("TimeZoneId is required.");
        }
        else if (command.TimeZoneId.Trim().Length > 100)
        {
            errors.Add("TimeZoneId must not exceed 100 characters.");
        }

        ValidateOptionalLength(command.ReportHeaderEn, 200, "ReportHeaderEn", errors);
        ValidateOptionalLength(command.ReportHeaderAr, 200, "ReportHeaderAr", errors);

        var logoAssetName = NormalizeOptional(command.ReportLogoAssetName);
        if (logoAssetName is not null && !IsSafeLogoAssetName(logoAssetName))
        {
            errors.Add("ReportLogoAssetName must be a safe PNG/JPG/JPEG file name without path separators.");
        }

        if (command.RowVersion is not { Length: 8 })
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static void ValidateOptionalLength(
        string? value,
        int maximumLength,
        string fieldName,
        List<string> errors)
    {
        var normalized = NormalizeOptional(value);
        if (normalized is not null && normalized.Length > maximumLength)
        {
            errors.Add($"{fieldName} must not exceed {maximumLength} characters.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static bool IsSafeLogoAssetName(string value)
    {
        if (value.Length > 128 ||
            value.Contains('/') ||
            value.Contains('\\') ||
            value.Contains(':') ||
            value is "." or ".." ||
            value.Any(character =>
                !char.IsLetterOrDigit(character) &&
                character is not '.' and not '-' and not '_'))
        {
            return false;
        }

        var extension = System.IO.Path.GetExtension(value);
        return string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase);
    }
}
