using System.Threading;
using System.Windows;
using System.Windows.Threading;
using WpfApplication = System.Windows.Application;
using WpfShutdownMode = System.Windows.ShutdownMode;

namespace LedgerFlow.Api.IntegrationTests;

internal static class WpfTestApplicationHost
{
    private static readonly object Gate = new();
    private static Task<bool>? _startupTask;

    public static Task<bool> EnsureStartedAsync()
    {
        if (WpfApplication.Current is not null)
        {
            return Task.FromResult(true);
        }

        lock (Gate)
        {
            if (WpfApplication.Current is not null)
            {
                return Task.FromResult(true);
            }

            return _startupTask ??= StartAsync();
        }
    }

    private static Task<bool> StartAsync()
    {
        var ready = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                if (WpfApplication.Current is not null)
                {
                    ready.TrySetResult(true);
                    return;
                }

                var app = new WpfApplication
                {
                    ShutdownMode = WpfShutdownMode.OnExplicitShutdown
                };

                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri(
                        "/LedgerFlow.Desktop;component/Resources/Themes/Theme.xaml",
                        UriKind.RelativeOrAbsolute)
                });

                ready.TrySetResult(true);
                Dispatcher.Run();
            }
            catch (Exception exception)
            {
                ready.TrySetException(exception);
            }
        })
        {
            IsBackground = true,
            Name = "LedgerFlow WPF Test Application Host"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }
}
