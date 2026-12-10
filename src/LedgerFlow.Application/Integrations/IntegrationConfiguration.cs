namespace LedgerFlow.Application.Integrations;

public enum IntegrationEnvironment : byte
{
    Development = 0,
    Test = 1,
    Staging = 2,
    Production = 3
}

public sealed class IntegrationEndpointDescriptor
{
    public IntegrationEndpointDescriptor(
        string systemKey,
        IntegrationEnvironment environment,
        Uri baseUri,
        string? credentialReference,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(baseUri);

        SystemKey = IntegrationIdentifiers.NormalizeSystemKey(systemKey);
        Environment = environment;
        BaseUri = ValidateBaseUri(baseUri, environment);
        CredentialReference = NormalizeCredentialReference(credentialReference);

        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                "Integration timeout must be greater than zero and no more than five minutes.");
        }

        Timeout = timeout;
    }

    public string SystemKey { get; }

    public IntegrationEnvironment Environment { get; }

    public Uri BaseUri { get; }

    public string? CredentialReference { get; }

    public TimeSpan Timeout { get; }

    public override string ToString() =>
        $"IntegrationEndpointDescriptor {{ SystemKey = {SystemKey}, Environment = {Environment}, BaseUri = {BaseUri.GetLeftPart(UriPartial.Path)}, CredentialReference = {(CredentialReference is null ? "<none>" : "[CONFIGURED]")}, Timeout = {Timeout} }}";

    private static Uri ValidateBaseUri(Uri value, IntegrationEnvironment environment)
    {
        if (!value.IsAbsoluteUri)
        {
            throw new ArgumentException("Integration base URI must be absolute.", nameof(value));
        }

        if (!string.IsNullOrEmpty(value.UserInfo) ||
            !string.IsNullOrEmpty(value.Query) ||
            !string.IsNullOrEmpty(value.Fragment))
        {
            throw new ArgumentException(
                "Integration base URI may not embed credentials, query parameters or fragments.",
                nameof(value));
        }

        var https = string.Equals(value.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var developmentLoopbackHttp =
            (environment is IntegrationEnvironment.Development or IntegrationEnvironment.Test) &&
            value.IsLoopback &&
            string.Equals(value.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

        if (!https && !developmentLoopbackHttp)
        {
            throw new ArgumentException(
                "Integration endpoints require HTTPS except loopback Development/Test endpoints.",
                nameof(value));
        }

        return value;
    }

    private static string? NormalizeCredentialReference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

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

public interface IIntegrationEndpointResolver
{
    IntegrationEndpointDescriptor Resolve(
        string systemKey,
        IntegrationEnvironment environment);
}

public sealed class IntegrationRetryPolicy
{
    public IntegrationRetryPolicy(
        int maxAttempts,
        TimeSpan initialDelay,
        TimeSpan maximumDelay,
        int backoffMultiplier)
    {
        if (maxAttempts is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxAttempts),
                "Integration attempts must be between 1 and 10.");
        }

        if (initialDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(initialDelay));
        }

        if (maximumDelay < initialDelay || maximumDelay > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumDelay),
                "Maximum delay must be at least the initial delay and no more than fifteen minutes.");
        }

        if (backoffMultiplier is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(
                nameof(backoffMultiplier),
                "Backoff multiplier must be between 1 and 10.");
        }

        MaxAttempts = maxAttempts;
        InitialDelay = initialDelay;
        MaximumDelay = maximumDelay;
        BackoffMultiplier = backoffMultiplier;
    }

    public int MaxAttempts { get; }

    public TimeSpan InitialDelay { get; }

    public TimeSpan MaximumDelay { get; }

    public int BackoffMultiplier { get; }

    public bool ShouldRetry(
        IntegrationFailureKind failureKind,
        int completedAttempts)
    {
        if (completedAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(completedAttempts));
        }

        if (completedAttempts >= MaxAttempts)
        {
            return false;
        }

        return failureKind is IntegrationFailureKind.Timeout or
            IntegrationFailureKind.TransientTransport or
            IntegrationFailureKind.RemoteUnavailable or
            IntegrationFailureKind.RateLimited;
    }

    public TimeSpan DelayBeforeAttempt(int attemptNumber)
    {
        if (attemptNumber < 2 || attemptNumber > MaxAttempts)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNumber));
        }

        var ticks = InitialDelay.Ticks;
        for (var currentAttempt = 3; currentAttempt <= attemptNumber; currentAttempt++)
        {
            if (ticks == 0)
            {
                break;
            }

            if (ticks >= MaximumDelay.Ticks ||
                ticks > MaximumDelay.Ticks / BackoffMultiplier)
            {
                ticks = MaximumDelay.Ticks;
                break;
            }

            ticks *= BackoffMultiplier;
        }

        return TimeSpan.FromTicks(Math.Min(ticks, MaximumDelay.Ticks));
    }
}
