namespace LedgerFlow.Contracts;

public sealed record LoginRequest(
    string Username,
    string Password,
    string? ClientMachine);

public sealed record AuthenticatedUserResponse(
    long Id,
    string Username,
    string DisplayName,
    IReadOnlyList<string> Permissions);

public sealed record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    AuthenticatedUserResponse User);
