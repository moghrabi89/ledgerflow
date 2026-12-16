using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Api.Integrations;

public sealed class IntegrationRuntimeEnvironmentContext
{
    public IntegrationRuntimeEnvironmentContext(
        IConfiguration configuration,
        IHostEnvironment hostEnvironment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(hostEnvironment);

        var configured = configuration["Integrations:Environment"];
        var value = string.IsNullOrWhiteSpace(configured)
            ? hostEnvironment.EnvironmentName
            : configured;

        Environment = value.Trim().ToUpperInvariant() switch
        {
            "DEVELOPMENT" => IntegrationEnvironment.Development,
            "TEST" or "TESTING" => IntegrationEnvironment.Test,
            "STAGING" => IntegrationEnvironment.Staging,
            "PRODUCTION" => IntegrationEnvironment.Production,
            _ => throw new InvalidOperationException(
                "Integration runtime environment configuration is invalid.")
        };
    }

    public IntegrationEnvironment Environment { get; }
}

public sealed class ConfiguredIntegrationEndpointResolver(
    IConfiguration configuration)
    : IIntegrationEndpointResolver
{
    public IntegrationEndpointDescriptor Resolve(
        string systemKey,
        IntegrationEnvironment environment)
    {
        var normalizedSystemKey =
            new CanonicalExternalReference(
                systemKey,
                "CONFIGURATION")
            .SystemKey;

        var systemSection = FindChild(
            configuration.GetSection("Integrations:Endpoints"),
            normalizedSystemKey);
        var environmentSection = systemSection is null
            ? null
            : FindChild(systemSection, environment.ToString());

        if (environmentSection is null)
        {
            throw new KeyNotFoundException(
                "Integration endpoint is not configured.");
        }

        var baseUriValue = environmentSection["BaseUri"];
        if (!Uri.TryCreate(
                baseUriValue,
                UriKind.Absolute,
                out var baseUri))
        {
            throw new InvalidOperationException(
                "Integration endpoint configuration is invalid.");
        }

        var timeoutSecondsValue =
            environmentSection["TimeoutSeconds"];
        var timeoutSeconds = 30;
        if (!string.IsNullOrWhiteSpace(timeoutSecondsValue) &&
            (!int.TryParse(
                timeoutSecondsValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out timeoutSeconds) ||
             timeoutSeconds < 1 ||
             timeoutSeconds > 300))
        {
            throw new InvalidOperationException(
                "Integration endpoint configuration is invalid.");
        }

        return new IntegrationEndpointDescriptor(
            normalizedSystemKey,
            environment,
            baseUri,
            environmentSection["CredentialReference"],
            TimeSpan.FromSeconds(timeoutSeconds));
    }

    internal static IConfigurationSection? FindChild(
        IConfigurationSection root,
        string key)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var matches = root
            .GetChildren()
            .Where(child => string.Equals(
                child.Key,
                key,
                StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();

        return matches.Length switch
        {
            0 => null,
            1 => matches[0],
            _ => throw new InvalidOperationException(
                "Integration configuration contains ambiguous keys.")
        };
    }
}

public sealed class ConfiguredIntegrationCredentialProvider(
    IConfiguration configuration)
    : IIntegrationCredentialProvider
{
    public ValueTask<IntegrationCredential?> GetAsync(
        IntegrationCredentialRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var section = ConfiguredIntegrationEndpointResolver.FindChild(
            configuration.GetSection("Integrations:Credentials"),
            request.CredentialReference);
        if (section is null)
        {
            return ValueTask.FromResult<IntegrationCredential?>(null);
        }

        var configuredSystem = section["SystemKey"];
        var configuredEnvironment = section["Environment"];
        var scheme = section["Scheme"];
        var secret = section["Secret"];

        if (string.IsNullOrWhiteSpace(configuredSystem) ||
            string.IsNullOrWhiteSpace(configuredEnvironment) ||
            string.IsNullOrWhiteSpace(scheme) ||
            string.IsNullOrEmpty(secret))
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }

        string normalizedSystem;
        try
        {
            normalizedSystem = new CanonicalExternalReference(
                configuredSystem,
                "CONFIGURATION")
                .SystemKey;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }

        if (!Enum.TryParse<IntegrationEnvironment>(
                configuredEnvironment,
                true,
                out var environment) ||
            !Enum.IsDefined(environment) ||
            !string.Equals(
                normalizedSystem,
                request.SystemKey,
                StringComparison.Ordinal) ||
            environment != request.Environment)
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }

        var resolvedSecret = ResolveSecret(secret);

        return ValueTask.FromResult<IntegrationCredential?>(
            new IntegrationCredential(
                scheme,
                resolvedSecret.AsSpan()));
    }

    private static string ResolveSecret(string configuredSecret)
    {
        const string dpapiPrefix = "dpapi:";
        if (!configuredSecret.StartsWith(dpapiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return configuredSecret;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException(
                "DPAPI-protected integration credentials are only supported on Windows.");
        }

        var payload = configuredSecret[dpapiPrefix.Length..];
        var scope = DataProtectionScope.CurrentUser;

        const string localMachinePrefix = "localmachine:";
        const string currentUserPrefix = "currentuser:";
        if (payload.StartsWith(localMachinePrefix, StringComparison.OrdinalIgnoreCase))
        {
            scope = DataProtectionScope.LocalMachine;
            payload = payload[localMachinePrefix.Length..];
        }
        else if (payload.StartsWith(currentUserPrefix, StringComparison.OrdinalIgnoreCase))
        {
            scope = DataProtectionScope.CurrentUser;
            payload = payload[currentUserPrefix.Length..];
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(payload.Trim());
            var unprotectedBytes = ProtectedData.Unprotect(protectedBytes, null, scope);
            var plaintext = Encoding.UTF8.GetString(unprotectedBytes);
            CryptographicOperations.ZeroMemory(unprotectedBytes);
            return plaintext;
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException(
                "Integration credential configuration is invalid.");
        }
    }
}

public sealed class ConfiguredIntegrationWebhookDefinitionResolver(
    IConfiguration configuration)
    : IIntegrationWebhookDefinitionResolver
{
    public IntegrationWebhookDefinition? Resolve(
        string systemKey,
        IntegrationEnvironment environment)
    {
        var normalizedSystemKey =
            new CanonicalExternalReference(
                systemKey,
                "CONFIGURATION")
            .SystemKey;

        var systemSection = ConfiguredIntegrationEndpointResolver.FindChild(
            configuration.GetSection("Integrations:Webhooks"),
            normalizedSystemKey);
        var environmentSection = systemSection is null
            ? null
            : ConfiguredIntegrationEndpointResolver.FindChild(
                systemSection,
                environment.ToString());

        if (environmentSection is null)
        {
            return null;
        }

        if (!long.TryParse(
                environmentSection["CompanyId"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) ||
            companyId < 1 ||
            !IntegrationContractVersion.TryParse(
                environmentSection["ContractVersion"],
                out var contractVersion))
        {
            throw new InvalidOperationException(
                "Integration webhook configuration is invalid.");
        }

        var maxPayloadBytes = ParseBoundedInt(
            environmentSection["MaxPayloadBytes"],
            defaultValue: 1024 * 1024,
            minimum: 1,
            maximum: 5 * 1024 * 1024);
        var clockSkewSeconds = ParseBoundedInt(
            environmentSection["AllowedClockSkewSeconds"],
            defaultValue: 300,
            minimum: 1,
            maximum: 900);
        var credentialReference =
            environmentSection["CredentialReference"];
        if (string.IsNullOrWhiteSpace(credentialReference))
        {
            throw new InvalidOperationException(
                "Integration webhook configuration is invalid.");
        }

        return new IntegrationWebhookDefinition(
            companyId,
            normalizedSystemKey,
            environment,
            contractVersion,
            credentialReference,
            maxPayloadBytes,
            TimeSpan.FromSeconds(clockSkewSeconds));
    }

    private static int ParseBoundedInt(
        string? value,
        int defaultValue,
        int minimum,
        int maximum)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        if (!int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed < minimum ||
            parsed > maximum)
        {
            throw new InvalidOperationException(
                "Integration webhook configuration is invalid.");
        }

        return parsed;
    }
}
