using LedgerFlow.Application.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class MaintenanceModeTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMaintenanceModeState>();
            services.AddSingleton<IMaintenanceModeState>(
                new MaintenanceModeState(true));
        });
    }
}
