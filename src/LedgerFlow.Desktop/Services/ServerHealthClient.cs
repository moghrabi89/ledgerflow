using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using LedgerFlow.Application;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed class ServerHealthClient
{
    private static readonly string DesktopVersion =
        typeof(ServerHealthClient).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private readonly HttpClient _httpClient;

    public ServerHealthClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ServerProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var live = await _httpClient.GetAsync("/health/live", cancellationToken);
            if (!live.IsSuccessStatusCode)
            {
                return Unreachable($"Live health check returned {(int)live.StatusCode}.");
            }

            using var ready = await _httpClient.GetAsync("/health/ready", cancellationToken);
            if (!ready.IsSuccessStatusCode)
            {
                return new ServerProbeResult(
                    true,
                    new ServerCompatibilityResult(false, "Server is live but not ready."),
                    $"Ready health check returned {(int)ready.StatusCode}.");
            }

            using var versionResponse = await _httpClient.GetAsync(
                "/api/v1/system/version",
                cancellationToken);

            if (versionResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new ServerProbeResult(
                    true,
                    new ServerCompatibilityResult(false, "Authentication required."),
                    "Server is live and ready; sign in to verify compatibility.",
                    RequiresAuthentication: true);
            }

            if (!versionResponse.IsSuccessStatusCode)
            {
                return Unreachable($"Version check returned {(int)versionResponse.StatusCode}.");
            }

            var version = await versionResponse.Content.ReadFromJsonAsync<SystemVersionResponse>(
                cancellationToken);

            if (version is null)
            {
                return Unreachable("The server version response was empty.");
            }

            var compatibility = ServerCompatibility.Evaluate(1, DesktopVersion, version);
            if (!compatibility.IsCompatible)
            {
                return new ServerProbeResult(true, compatibility, compatibility.Message);
            }

            return new ServerProbeResult(true, compatibility, compatibility.Message);
        }
        catch (HttpRequestException exception)
        {
            return Unreachable(exception.Message);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Unreachable(exception.Message);
        }
    }

    private static ServerProbeResult Unreachable(string message) =>
        new(
            false,
            new ServerCompatibilityResult(false, "Server is unavailable."),
            message);
}
