using System.Globalization;
using LedgerFlow.Application.EInvoicing;

namespace LedgerFlow.Api.EInvoicing;

public sealed partial class EInvoicingOfflineQueueWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<EInvoicingOfflineQueueWorker> logger) : BackgroundService
{
    private const int DefaultPollSeconds = 30;
    private const int DefaultBatchSize = 25;

    private readonly IServiceScopeFactory _scopeFactory =
        scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IConfiguration _configuration =
        configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly ILogger<EInvoicingOfflineQueueWorker> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsEnabled())
        {
            return;
        }

        var pollInterval = TimeSpan.FromSeconds(ReadPollSeconds());
        using var timer = new PeriodicTimer(pollInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                await using var scope = _scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<IEInvoicingService>();
                var drained = await service.DrainOfflineQueueAsync(DefaultBatchSize, stoppingToken);
                if (drained > 0)
                {
                    LogDrained(_logger, drained);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogDrainFailed(_logger, ex);
            }
        }
    }

    private bool IsEnabled()
    {
        var configuredEnabled = _configuration["EInvoicing:OfflineQueueWorkerEnabled"];
        if (bool.TryParse(configuredEnabled, out var explicitEnabled))
        {
            return explicitEnabled;
        }

        return !string.IsNullOrWhiteSpace(_configuration.GetConnectionString("LedgerFlow"));
    }

    private int ReadPollSeconds()
    {
        var raw = _configuration["EInvoicing:OfflineQueuePollSeconds"];
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : DefaultPollSeconds;
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "E-invoicing offline queue worker processed {DrainedCount} queued submission(s).")]
    private static partial void LogDrained(ILogger logger, int drainedCount);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "E-invoicing offline queue worker encountered an error while draining due submissions.")]
    private static partial void LogDrainFailed(ILogger logger, Exception exception);
}
