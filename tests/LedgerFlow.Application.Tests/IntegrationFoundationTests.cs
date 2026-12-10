using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Application.Tests;

public sealed class IntegrationFoundationTests
{
    [Fact]
    public void CanonicalExternalReferenceNormalizesSystemAndProtectsLogRendering()
    {
        var first = new CanonicalExternalReference(" bank.api ", " Remote-42 ");
        var same = new CanonicalExternalReference("BANK.API", "Remote-42");
        var differentCase = new CanonicalExternalReference("bank.api", "remote-42");

        Assert.Equal("BANK.API", first.SystemKey);
        Assert.Equal("Remote-42", first.ExternalId);
        Assert.Equal(first.IdentityKeySha256, same.IdentityKeySha256);
        Assert.NotEqual(first.IdentityKeySha256, differentCase.IdentityKeySha256);
        Assert.Equal(64, first.IdentityKeySha256.Length);
        Assert.DoesNotContain("Remote-42", first.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.1", 0, 1)]
    [InlineData("1.0", 1, 0)]
    [InlineData("12.34", 12, 34)]
    public void ContractVersionParsingAcceptsStrictMajorMinor(
        string value,
        int major,
        int minor)
    {
        var parsed = IntegrationContractVersion.Parse(value);

        Assert.Equal(major, parsed.Major);
        Assert.Equal(minor, parsed.Minor);
        Assert.Equal(value, parsed.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2.3")]
    [InlineData("-1.0")]
    [InlineData("1.-1")]
    [InlineData("x.y")]
    public void ContractVersionParsingRejectsAmbiguousValues(string value)
    {
        Assert.False(IntegrationContractVersion.TryParse(value, out _));
    }

    [Fact]
    public void EndpointDescriptorRequiresSecureProductionTransportAndNoEmbeddedSecrets()
    {
        Assert.Throws<ArgumentException>(() =>
            new IntegrationEndpointDescriptor(
                "bank",
                IntegrationEnvironment.Production,
                new Uri("http://bank.example.test/api"),
                "bank-prod",
                TimeSpan.FromSeconds(30)));

        Assert.Throws<ArgumentException>(() =>
            new IntegrationEndpointDescriptor(
                "bank",
                IntegrationEnvironment.Production,
                new Uri("https://user:password@bank.example.test/api"),
                "bank-prod",
                TimeSpan.FromSeconds(30)));

        Assert.Throws<ArgumentException>(() =>
            new IntegrationEndpointDescriptor(
                "bank",
                IntegrationEnvironment.Production,
                new Uri("https://bank.example.test/api?token=secret"),
                "bank-prod",
                TimeSpan.FromSeconds(30)));

        var development = new IntegrationEndpointDescriptor(
            "bank",
            IntegrationEnvironment.Development,
            new Uri("http://localhost:5005/api/"),
            "bank-dev",
            TimeSpan.FromSeconds(10));

        Assert.Equal("BANK", development.SystemKey);
        Assert.DoesNotContain("bank-dev", development.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void RetryPolicyRetriesOnlyTransientFailuresAndCapsBackoff()
    {
        var policy = new IntegrationRetryPolicy(
            4,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(3),
            2);

        Assert.True(policy.ShouldRetry(IntegrationFailureKind.Timeout, 1));
        Assert.True(policy.ShouldRetry(IntegrationFailureKind.TransientTransport, 2));
        Assert.True(policy.ShouldRetry(IntegrationFailureKind.RateLimited, 3));
        Assert.False(policy.ShouldRetry(IntegrationFailureKind.Authentication, 1));
        Assert.False(policy.ShouldRetry(IntegrationFailureKind.ContractMismatch, 1));
        Assert.False(policy.ShouldRetry(IntegrationFailureKind.Timeout, 4));

        Assert.Equal(TimeSpan.FromSeconds(1), policy.DelayBeforeAttempt(2));
        Assert.Equal(TimeSpan.FromSeconds(2), policy.DelayBeforeAttempt(3));
        Assert.Equal(TimeSpan.FromSeconds(3), policy.DelayBeforeAttempt(4));
    }

    [Fact]
    public void ConnectorRequestRejectsSensitiveMetadataAndEmptyCorrelation()
    {
        var version = new IntegrationContractVersion(1, 0);

        Assert.Throws<ArgumentException>(() =>
            new IntegrationConnectorRequest(
                "submit",
                Guid.Empty,
                version,
                null,
                null,
                ReadOnlyMemory<byte>.Empty));

        Assert.Throws<ArgumentException>(() =>
            new IntegrationConnectorRequest(
                "submit",
                Guid.NewGuid(),
                version,
                null,
                new Dictionary<string, string>
                {
                    ["Authorization"] = "Bearer do-not-store"
                },
                ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public void CredentialAndRedactionBoundariesDoNotExposeSecretMaterial()
    {
        using var credential = new IntegrationCredential(
            "Bearer",
            "super-secret-token".AsSpan());

        Assert.DoesNotContain("super-secret-token", credential.ToString(), StringComparison.Ordinal);

        var fields = IntegrationSecretRedactor.RedactFields(
            new Dictionary<string, string?>
            {
                ["Authorization"] = "Bearer super-secret-token",
                ["ClientSecret"] = "abc123",
                ["Status"] = "ready"
            });

        Assert.Equal(IntegrationSecretRedactor.RedactedValue, fields["Authorization"]);
        Assert.Equal(IntegrationSecretRedactor.RedactedValue, fields["ClientSecret"]);
        Assert.Equal("ready", fields["Status"]);

        var diagnostic = IntegrationSecretRedactor.RedactKnownSecrets(
            "request failed with super-secret-token",
            [credential.Secret]);

        Assert.DoesNotContain("super-secret-token", diagnostic, StringComparison.Ordinal);
        Assert.Contains(IntegrationSecretRedactor.RedactedValue, diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void DisposingCredentialClearsOwnedSecretBuffer()
    {
        var credential = new IntegrationCredential(
            "ApiKey",
            "temporary-secret".AsSpan());

        credential.Dispose();

        Assert.All(credential.Secret.ToArray(), character => Assert.Equal('\0', character));
    }

    [Fact]
    public void ResponseStateAndCompatibilityPoliciesFailClosed()
    {
        var required = new IntegrationContractVersion(1, 2);
        var exact = new ExactIntegrationContractCompatibilityPolicy();

        Assert.True(exact.IsCompatible(required, new IntegrationContractVersion(1, 2)));
        Assert.False(exact.IsCompatible(required, new IntegrationContractVersion(1, 3)));
        Assert.False(exact.IsCompatible(required, new IntegrationContractVersion(2, 0)));

        var success = IntegrationConnectorResponse.Success();
        Assert.True(success.Succeeded);
        Assert.Equal(IntegrationFailureKind.None, success.FailureKind);

        var failure = IntegrationConnectorResponse.Failure(
            IntegrationFailureKind.ContractMismatch,
            "CONTRACT_MISMATCH",
            "Remote contract was not accepted.");

        Assert.False(failure.Succeeded);
        Assert.Equal(IntegrationFailureKind.ContractMismatch, failure.FailureKind);
        Assert.DoesNotContain("Remote contract was not accepted.", failure.ToString(), StringComparison.Ordinal);
    }
}
