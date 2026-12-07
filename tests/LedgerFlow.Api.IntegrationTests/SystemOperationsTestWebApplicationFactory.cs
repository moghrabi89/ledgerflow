using LedgerFlow.Application.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SystemOperationsTestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ISystemReadinessProbe>();
            services.AddSingleton<ISystemReadinessProbe>(new TestSystemReadinessProbe());
        });
    }
}

public sealed class TestSystemReadinessProbe : ISystemReadinessProbe
{
    public const string SchemaVersion = "20261206102910_InitialLedgerSchema";

    public SystemReadinessSnapshot Snapshot { get; set; } =
        new(true, true, SchemaVersion, SchemaVersion);

    public Task<SystemReadinessSnapshot> CheckAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Snapshot);
    }
}
