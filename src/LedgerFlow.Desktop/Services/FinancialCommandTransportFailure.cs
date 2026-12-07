using System.Net.Http;

namespace LedgerFlow.Desktop.Services;

internal static class FinancialCommandTransportFailure
{
    public static bool IsAmbiguous(
        Exception exception,
        CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        exception is HttpRequestException or OperationCanceledException;
}
