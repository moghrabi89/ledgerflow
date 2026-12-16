namespace LedgerFlow.Contracts;

public sealed record RecordApplicationReleaseRequest(
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256,
    string? OperatorNotes);

public sealed record ApplicationReleaseResponse(
    long Id,
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256,
    DateTime InstalledAtUtc,
    long? InstalledByUserId,
    string? OperatorNotes);
