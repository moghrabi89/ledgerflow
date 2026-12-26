namespace LedgerFlow.Application.EInvoicing;

public interface IJoFotaraGatewayClient
{
    Task<JoFotaraGatewayResponse> SubmitAsync(
        JoFotaraGatewayRequest request,
        CancellationToken cancellationToken);

    Task<JoFotaraGatewayResponse> ReadbackAsync(
        JoFotaraGatewayRequest request,
        CancellationToken cancellationToken);
}
