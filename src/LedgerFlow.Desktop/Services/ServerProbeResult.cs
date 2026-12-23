using LedgerFlow.Application;

namespace LedgerFlow.Desktop.Services;

public sealed record ServerProbeResult(
    bool IsReachable,
    ServerCompatibilityResult Compatibility,
    string Message,
    bool RequiresAuthentication = false);
