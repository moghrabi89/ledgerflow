namespace LedgerFlow.Contracts;

public sealed record LoginRequest(
    string Username,
    string Password,
    string? ClientMachine,
    string? CompanyCode = null);

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword);

public sealed record AuthenticatedUserResponse(
    long Id,
    string Username,
    string DisplayName,
    IReadOnlyList<string> Permissions);

public sealed record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    AuthenticatedUserResponse User);
