using LedgerFlow.Desktop.Services;
using Microsoft.Extensions.Configuration;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ServerBaseUrlPolicyTests
{
    [Fact]
    public void ProductionRejectsPlaintextHttpEvenWhenAllowInsecureHttpInDevelopmentIsTrue()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Server:AllowInsecureHttpInDevelopment"] = "true"
            })
            .Build();

        var allowInsecureHttp = ServerBaseUrlPolicy.IsInsecureHttpAllowed(
            configuration,
            dotnetEnvironment: "Production",
            aspNetCoreEnvironment: "Production");

        Assert.False(allowInsecureHttp);
        Assert.Throws<InvalidOperationException>(() =>
            ServerBaseUrlPolicy.Validate("http://localhost:5000", allowInsecureHttp));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void DevelopmentAndTestingAllowPlaintextHttpWhenExplicitlyEnabled(string environmentName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Server:AllowInsecureHttpInDevelopment"] = "true"
            })
            .Build();

        var allowInsecureHttp = ServerBaseUrlPolicy.IsInsecureHttpAllowed(
            configuration,
            dotnetEnvironment: environmentName,
            aspNetCoreEnvironment: environmentName);

        Assert.True(allowInsecureHttp);
        var validated = ServerBaseUrlPolicy.Validate("http://localhost:5000", allowInsecureHttp);
        Assert.Equal("http://localhost:5000/", validated.AbsoluteUri);
    }

    [Fact]
    public void DevelopmentRejectsPlaintextHttpWhenFlagIsFalse()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Server:AllowInsecureHttpInDevelopment"] = "false"
            })
            .Build();

        var allowInsecureHttp = ServerBaseUrlPolicy.IsInsecureHttpAllowed(
            configuration,
            dotnetEnvironment: "Development",
            aspNetCoreEnvironment: "Development");

        Assert.False(allowInsecureHttp);
        Assert.Throws<InvalidOperationException>(() =>
            ServerBaseUrlPolicy.Validate("http://localhost:5000", allowInsecureHttp));
    }
}
