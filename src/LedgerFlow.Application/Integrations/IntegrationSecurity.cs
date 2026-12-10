using System.Collections.ObjectModel;

namespace LedgerFlow.Application.Integrations;

public sealed class IntegrationCredential : IDisposable
{
    private readonly char[] secret;

    public IntegrationCredential(string scheme, ReadOnlySpan<char> secret)
    {
        Scheme = IntegrationIdentifiers.NormalizeToken(scheme, nameof(scheme), 32);
        if (secret.IsEmpty)
        {
            throw new ArgumentException("Credential secret may not be empty.", nameof(secret));
        }

        this.secret = secret.ToArray();
    }

    public string Scheme { get; }

    public ReadOnlyMemory<char> Secret => secret;

    public void Dispose()
    {
        Array.Clear(secret);
        GC.SuppressFinalize(this);
    }

    public override string ToString() => $"{Scheme} [REDACTED]";
}

public sealed class IntegrationCredentialRequest
{
    public IntegrationCredentialRequest(
        string systemKey,
        string credentialReference,
        IntegrationEnvironment environment)
    {
        SystemKey = IntegrationIdentifiers.NormalizeSystemKey(systemKey);
        CredentialReference = NormalizeCredentialReference(credentialReference);
        Environment = environment;
    }

    public string SystemKey { get; }

    public string CredentialReference { get; }

    public IntegrationEnvironment Environment { get; }

    public override string ToString() =>
        $"IntegrationCredentialRequest {{ SystemKey = {SystemKey}, Environment = {Environment}, CredentialReference = [REDACTED_REFERENCE] }}";

    private static string NormalizeCredentialReference(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var normalized = value.Trim();
        if (normalized.Length > 256)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                "Credential references may not exceed 256 characters.");
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Credential references may not contain control characters.",
                nameof(value));
        }

        return normalized;
    }
}

public interface IIntegrationCredentialProvider
{
    ValueTask<IntegrationCredential?> GetAsync(
        IntegrationCredentialRequest request,
        CancellationToken cancellationToken);
}

public static class IntegrationSecretRedactor
{
    public const string RedactedValue = "[REDACTED]";

    public static bool IsSensitiveKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var normalized = new string(
            key.Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());

        return normalized.Contains("authorization", StringComparison.Ordinal) ||
            normalized.Contains("password", StringComparison.Ordinal) ||
            normalized.Contains("secret", StringComparison.Ordinal) ||
            normalized.Contains("token", StringComparison.Ordinal) ||
            normalized.Contains("credential", StringComparison.Ordinal) ||
            normalized.Contains("apikey", StringComparison.Ordinal) ||
            normalized.Contains("privatekey", StringComparison.Ordinal) ||
            normalized.Contains("connectionstring", StringComparison.Ordinal) ||
            normalized.Contains("cookie", StringComparison.Ordinal);
    }

    public static IReadOnlyDictionary<string, string?> RedactFields(
        IEnumerable<KeyValuePair<string, string?>> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var pair in fields)
        {
            result[pair.Key] = IsSensitiveKey(pair.Key)
                ? RedactedValue
                : pair.Value;
        }

        return new ReadOnlyDictionary<string, string?>(result);
    }

    public static string RedactKnownSecrets(
        string text,
        IEnumerable<ReadOnlyMemory<char>> secrets)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(secrets);

        var result = text;
        foreach (var secretValue in secrets)
        {
            if (secretValue.IsEmpty)
            {
                continue;
            }

            var sensitiveValue = new string(secretValue.Span);
            result = result.Replace(
                sensitiveValue,
                RedactedValue,
                StringComparison.Ordinal);
        }

        return result;
    }
}
