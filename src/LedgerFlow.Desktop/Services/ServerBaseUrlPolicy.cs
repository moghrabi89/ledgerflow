using Microsoft.Extensions.Configuration;

namespace LedgerFlow.Desktop.Services;

public static class ServerBaseUrlPolicy
{
    public const string DefaultBaseUrl = "https://localhost:7181";

    public static bool IsInsecureHttpAllowed(
        IConfiguration configuration,
        string? dotnetEnvironment = null,
        string? aspNetCoreEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var dotnetEnv = dotnetEnvironment ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var aspNetCoreEnv = aspNetCoreEnvironment ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

        var isDevelopmentOrTesting =
            IsDevelopmentOrTestingEnvironment(dotnetEnv) ||
            (string.IsNullOrWhiteSpace(dotnetEnv) && IsDevelopmentOrTestingEnvironment(aspNetCoreEnv));

        if (!isDevelopmentOrTesting)
        {
            return false;
        }

        return bool.TryParse(
                   configuration["Server:AllowInsecureHttpInDevelopment"],
                   out var allowInsecureHttp) &&
               allowInsecureHttp;
    }

    private static bool IsDevelopmentOrTestingEnvironment(string? environmentName) =>
        string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase);

    public static Uri Validate(string? rawUrl, bool allowInsecureHttp = false)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            throw new InvalidOperationException(
                "Server:BaseUrl must be configured as an absolute HTTPS URI.");
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException(
                $"Server:BaseUrl '{rawUrl}' is not a valid absolute URI.");
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        if (allowInsecureHttp &&
            string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        throw new InvalidOperationException(
            $"Server:BaseUrl '{uri}' must use HTTPS. Plaintext HTTP is rejected unless running in Development or Server:AllowInsecureHttpInDevelopment is explicitly enabled.");
    }
}
