using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Operations;

public sealed record ApplicationReleaseSnapshot(
    long Id,
    long CompanyId,
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    byte[] ArtifactSha256,
    DateTime InstalledAtUtc,
    long? InstalledByUserId,
    string? OperatorNotes);

public sealed record ApplicationReleaseActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record ApplicationReleaseExpectedIdentity(
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion);

public sealed record RecordApplicationReleaseCommand(
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256,
    string? OperatorNotes);

public sealed record ApplicationReleaseMutation(
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    byte[] ArtifactSha256,
    string? OperatorNotes);

public enum ApplicationReleaseStoreWriteStatus
{
    Recorded = 0,
    AlreadyRecorded = 1,
    CompanyNotFound = 2
}

public sealed record ApplicationReleaseStoreWriteResult(
    ApplicationReleaseStoreWriteStatus Status,
    ApplicationReleaseSnapshot? Release);

public enum ApplicationReleaseRecordStatus
{
    Recorded = 0,
    AlreadyRecorded = 1,
    NotFound = 2,
    Forbidden = 3,
    ValidationFailed = 4
}

public sealed record ApplicationReleaseRecordResult(
    ApplicationReleaseRecordStatus Status,
    ApplicationReleaseSnapshot? Release,
    IReadOnlyList<string> ValidationErrors);

public interface IApplicationReleaseStore
{
    Task<ApplicationReleaseSnapshot?> GetLatestAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<ApplicationReleaseStoreWriteResult> RecordAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        ApplicationReleaseMutation mutation,
        CancellationToken cancellationToken);
}

public sealed class ApplicationReleaseService(IApplicationReleaseStore store)
{
    public Task<ApplicationReleaseSnapshot?> GetLatestAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        store.GetLatestAsync(companyId, cancellationToken);

    public async Task<ApplicationReleaseRecordResult> RecordAsync(
        ApplicationReleaseActor actor,
        RecordApplicationReleaseCommand command,
        ApplicationReleaseExpectedIdentity expectedIdentity,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(expectedIdentity);

        if (!actor.Permissions.Contains(PermissionKeys.SettingsManage))
        {
            return new ApplicationReleaseRecordResult(
                ApplicationReleaseRecordStatus.Forbidden,
                null,
                []);
        }

        var errors = Validate(command, expectedIdentity);
        if (errors.Count > 0)
        {
            return new ApplicationReleaseRecordResult(
                ApplicationReleaseRecordStatus.ValidationFailed,
                null,
                errors);
        }

        var mutation = new ApplicationReleaseMutation(
            command.ApplicationVersion.Trim(),
            command.ApiVersion.Trim(),
            command.SchemaVersion.Trim(),
            command.GitCommitSha.Trim().ToLowerInvariant(),
            Convert.FromHexString(command.ArtifactSha256.Trim()),
            NormalizeOptional(command.OperatorNotes));

        var result = await store.RecordAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            mutation,
            cancellationToken);

        return result.Status switch
        {
            ApplicationReleaseStoreWriteStatus.Recorded => new ApplicationReleaseRecordResult(
                ApplicationReleaseRecordStatus.Recorded,
                result.Release,
                []),
            ApplicationReleaseStoreWriteStatus.AlreadyRecorded => new ApplicationReleaseRecordResult(
                ApplicationReleaseRecordStatus.AlreadyRecorded,
                result.Release,
                []),
            ApplicationReleaseStoreWriteStatus.CompanyNotFound => new ApplicationReleaseRecordResult(
                ApplicationReleaseRecordStatus.NotFound,
                null,
                []),
            _ => throw new InvalidOperationException("Unknown application release store result.")
        };
    }

    private static List<string> Validate(
        RecordApplicationReleaseCommand command,
        ApplicationReleaseExpectedIdentity expectedIdentity)
    {
        var errors = new List<string>();

        ValidateRequired(command.ApplicationVersion, 40, "ApplicationVersion", errors);
        ValidateRequired(command.ApiVersion, 20, "ApiVersion", errors);
        ValidateRequired(command.SchemaVersion, 80, "SchemaVersion", errors);

        if (!string.Equals(command.ApplicationVersion?.Trim(), expectedIdentity.ApplicationVersion, StringComparison.Ordinal))
        {
            errors.Add("ApplicationVersion does not match the running release.");
        }

        if (!string.Equals(command.ApiVersion?.Trim(), expectedIdentity.ApiVersion, StringComparison.Ordinal))
        {
            errors.Add("ApiVersion does not match the running API.");
        }

        if (!string.Equals(command.SchemaVersion?.Trim(), expectedIdentity.SchemaVersion, StringComparison.Ordinal))
        {
            errors.Add("SchemaVersion does not match the ready database schema.");
        }

        var gitSha = command.GitCommitSha?.Trim() ?? string.Empty;
        if (gitSha.Length != 40 || !IsHex(gitSha))
        {
            errors.Add("GitCommitSha must be a 40-character hexadecimal Git SHA.");
        }

        var artifactSha = command.ArtifactSha256?.Trim() ?? string.Empty;
        if (artifactSha.Length != 64 || !IsHex(artifactSha))
        {
            errors.Add("ArtifactSha256 must be a 64-character hexadecimal SHA-256 digest.");
        }

        if (command.OperatorNotes?.Trim().Length > 300)
        {
            errors.Add("OperatorNotes must not exceed 300 characters.");
        }

        return errors;
    }

    private static void ValidateRequired(
        string? value,
        int maximumLength,
        string field,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required.");
        }
        else if (value.Trim().Length > maximumLength)
        {
            errors.Add($"{field} must not exceed {maximumLength} characters.");
        }
    }

    private static bool IsHex(string value) =>
        value.All(character =>
            character is >= '0' and <= '9' or
            >= 'a' and <= 'f' or
            >= 'A' and <= 'F');

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
