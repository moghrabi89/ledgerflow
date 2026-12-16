using LedgerFlow.Api.IntegrationTests;

[assembly: AssemblyFixture(typeof(WpfApplicationAssemblyFixture))]

namespace LedgerFlow.Api.IntegrationTests;

/// <summary>
/// Starts the shared WPF test application once, before any test in this assembly runs.
/// Desktop view models load pack-URI resource dictionaries, which require a running
/// WPF application; without this fixture those tests depended on execution order.
/// </summary>
public sealed class WpfApplicationAssemblyFixture : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        var started = await WpfTestApplicationHost.EnsureStartedAsync();
        if (!started)
        {
            throw new InvalidOperationException(
                "The shared WPF test application could not be started.");
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
