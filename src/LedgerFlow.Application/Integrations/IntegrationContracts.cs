using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Application.Integrations;

public enum IntegrationFailureKind : byte
{
    None = 0,
    Timeout = 1,
    TransientTransport = 2,
    RemoteUnavailable = 3,
    RateLimited = 4,
    Authentication = 5,
    Authorization = 6,
    ContractMismatch = 7,
    MalformedResponse = 8,
    Rejected = 9,
    Duplicate = 10,
    Permanent = 11
}

public readonly record struct IntegrationContractVersion
{
    public IntegrationContractVersion(int major, int minor)
    {
        if (major < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(major));
        }

        if (minor < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minor));
        }

        Major = major;
        Minor = minor;
    }

    public int Major { get; }

    public int Minor { get; }

    public static IntegrationContractVersion Parse(string value)
    {
        if (!TryParse(value, out var version))
        {
            throw new FormatException("Integration contract version must use non-negative 'major.minor' form.");
        }

        return version;
    }

    public static bool TryParse(string? value, out IntegrationContractVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split('.', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            major < 0 ||
            minor < 0)
        {
            return false;
        }

        version = new IntegrationContractVersion(major, minor);
        return true;
    }

    public override string ToString() =>
        $"{Major.ToString(CultureInfo.InvariantCulture)}.{Minor.ToString(CultureInfo.InvariantCulture)}";
}

public sealed class CanonicalExternalReference
{
    public CanonicalExternalReference(string systemKey, string externalId)
    {
        SystemKey = IntegrationIdentifiers.NormalizeSystemKey(systemKey);
        ExternalId = NormalizeExternalId(externalId);
        IdentityKeySha256 = ComputeIdentityKey(SystemKey, ExternalId);
    }

    public string SystemKey { get; }

    public string ExternalId { get; }

    public string IdentityKeySha256 { get; }

    public override string ToString() => $"{SystemKey}:[EXTERNAL_REFERENCE]";

    private static string NormalizeExternalId(string externalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        var normalized = externalId.Trim();
        if (normalized.Length > 512)
        {
            throw new ArgumentOutOfRangeException(
                nameof(externalId),
                "External identifiers may not exceed 512 characters.");
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "External identifiers may not contain control characters.",
                nameof(externalId));
        }

        return normalized;
    }

    private static string ComputeIdentityKey(string systemKey, string externalId)
    {
        var canonical = Encoding.UTF8.GetBytes($"{systemKey}\u001F{externalId}");
        return Convert.ToHexString(SHA256.HashData(canonical));
    }
}

public sealed class IntegrationConnectorRequest
{
    public IntegrationConnectorRequest(
        string operation,
        Guid correlationId,
        IntegrationContractVersion contractVersion,
        CanonicalExternalReference? externalReference,
        IReadOnlyDictionary<string, string>? metadata,
        ReadOnlyMemory<byte> payload)
    {
        Operation = IntegrationIdentifiers.NormalizeToken(operation, nameof(operation), 64);
        if (correlationId == Guid.Empty)
        {
            throw new ArgumentException("Correlation ID may not be empty.", nameof(correlationId));
        }

        CorrelationId = correlationId;
        ContractVersion = contractVersion;
        ExternalReference = externalReference;
        Metadata = CopyMetadata(metadata);
        Payload = payload;
    }

    public string Operation { get; }

    public Guid CorrelationId { get; }

    public IntegrationContractVersion ContractVersion { get; }

    public CanonicalExternalReference? ExternalReference { get; }

    public IReadOnlyDictionary<string, string> Metadata { get; }

    public ReadOnlyMemory<byte> Payload { get; }

    public override string ToString() =>
        $"IntegrationConnectorRequest {{ Operation = {Operation}, CorrelationId = {CorrelationId}, ContractVersion = {ContractVersion}, PayloadBytes = {Payload.Length} }}";

    private static IReadOnlyDictionary<string, string> CopyMetadata(
        IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is null || metadata.Count == 0)
        {
            return new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(StringComparer.Ordinal));
        }

        if (metadata.Count > 32)
        {
            throw new ArgumentOutOfRangeException(
                nameof(metadata),
                "Integration metadata may not exceed 32 entries.");
        }

        var copy = new Dictionary<string, string>(metadata.Count, StringComparer.Ordinal);
        foreach (var pair in metadata)
        {
            var key = IntegrationIdentifiers.NormalizeToken(pair.Key, nameof(metadata), 64);
            if (IntegrationSecretRedactor.IsSensitiveKey(key))
            {
                throw new ArgumentException(
                    $"Sensitive metadata key '{key}' must use the credential-provider boundary instead.",
                    nameof(metadata));
            }

            if (pair.Value is null)
            {
                throw new ArgumentException("Integration metadata values may not be null.", nameof(metadata));
            }

            if (pair.Value.Length > 1024)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(metadata),
                    "Integration metadata values may not exceed 1024 characters.");
            }

            if (!copy.TryAdd(key, pair.Value))
            {
                throw new ArgumentException(
                    $"Duplicate integration metadata key '{key}'.",
                    nameof(metadata));
            }
        }

        return new ReadOnlyDictionary<string, string>(copy);
    }
}

public sealed class IntegrationConnectorResponse
{
    private IntegrationConnectorResponse(
        bool succeeded,
        bool remoteAcknowledged,
        CanonicalExternalReference? externalReference,
        IntegrationFailureKind failureKind,
        string? failureCode,
        string? safeMessage)
    {
        if (succeeded && failureKind != IntegrationFailureKind.None)
        {
            throw new ArgumentException("Successful responses cannot carry a failure kind.", nameof(failureKind));
        }

        if (!succeeded && failureKind == IntegrationFailureKind.None)
        {
            throw new ArgumentException("Failed responses require a failure kind.", nameof(failureKind));
        }

        Succeeded = succeeded;
        RemoteAcknowledged = remoteAcknowledged;
        ExternalReference = externalReference;
        FailureKind = failureKind;
        FailureCode = NormalizeOptionalCode(failureCode);
        SafeMessage = safeMessage;
    }

    public bool Succeeded { get; }

    public bool RemoteAcknowledged { get; }

    public CanonicalExternalReference? ExternalReference { get; }

    public IntegrationFailureKind FailureKind { get; }

    public string? FailureCode { get; }

    public string? SafeMessage { get; }

    public static IntegrationConnectorResponse Success(
        CanonicalExternalReference? externalReference = null,
        bool remoteAcknowledged = true) =>
        new(
            true,
            remoteAcknowledged,
            externalReference,
            IntegrationFailureKind.None,
            null,
            null);

    public static IntegrationConnectorResponse Failure(
        IntegrationFailureKind failureKind,
        string? failureCode = null,
        string? safeMessage = null,
        bool remoteAcknowledged = false,
        CanonicalExternalReference? externalReference = null) =>
        new(
            false,
            remoteAcknowledged,
            externalReference,
            failureKind,
            failureCode,
            safeMessage);

    public override string ToString() =>
        $"IntegrationConnectorResponse {{ Succeeded = {Succeeded}, RemoteAcknowledged = {RemoteAcknowledged}, FailureKind = {FailureKind}, FailureCode = {FailureCode ?? "<none>"} }}";

    private static string? NormalizeOptionalCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return IntegrationIdentifiers.NormalizeToken(value, nameof(value), 64);
    }
}

public interface IExternalSystemConnector
{
    string SystemKey { get; }

    IntegrationContractVersion ContractVersion { get; }

    Task<IntegrationConnectorResponse> SendAsync(
        IntegrationConnectorRequest request,
        IntegrationEndpointDescriptor endpoint,
        IntegrationCredential? credential,
        CancellationToken cancellationToken);
}

public interface IIntegrationContractCompatibilityPolicy
{
    bool IsCompatible(
        IntegrationContractVersion required,
        IntegrationContractVersion offered);
}

public sealed class ExactIntegrationContractCompatibilityPolicy : IIntegrationContractCompatibilityPolicy
{
    public bool IsCompatible(
        IntegrationContractVersion required,
        IntegrationContractVersion offered) =>
        required == offered;
}

internal static class IntegrationIdentifiers
{
    public static string NormalizeSystemKey(string value) =>
        NormalizeToken(value, nameof(value), 64).ToUpperInvariant();

    public static string NormalizeToken(string value, string parameterName, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var normalized = value.Trim();
        if (normalized.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Value may not exceed {maxLength} characters.");
        }

        foreach (var character in normalized)
        {
            if (!char.IsLetterOrDigit(character) &&
                character != '-' &&
                character != '_' &&
                character != '.')
            {
                throw new ArgumentException(
                    "Value may contain only letters, digits, '-', '_' or '.'.",
                    parameterName);
            }
        }

        return normalized;
    }
}
