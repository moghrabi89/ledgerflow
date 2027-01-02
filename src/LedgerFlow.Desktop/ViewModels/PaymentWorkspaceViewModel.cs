using System.Collections.ObjectModel;
using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PaymentWorkspaceViewModel : VoucherWorkspaceViewModelBase
{
    private readonly IPaymentsApiClient _paymentsApiClient;

    public PaymentWorkspaceViewModel(
        IPaymentsApiClient paymentsApiClient,
        IAccountsApiClient accountsApiClient,
        IPartiesApiClient partiesApiClient,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(
            "Payment",
            accountsApiClient,
            partiesApiClient,
            documentEvidenceApiClient,
            localizationService)
    {
        _paymentsApiClient = paymentsApiClient;
    }

    public ObservableCollection<VoucherPartyLookupItem> SupplierParties => PrimaryParties;

    protected override bool IsEligiblePrimaryParty(VoucherPartyLookupItem party) =>
        party.IsSupplier;

    protected override Task<VoucherResponse> GetCoreAsync(
        long voucherId,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.GetAsync(voucherId, cancellationToken);

    protected override Task<VoucherResponse> CreateDraftCoreAsync(
        DateOnly voucherDate,
        DateOnly postingDate,
        long cashBankAccountId,
        long? primaryPartyId,
        string? counterpartyName,
        string? referenceNo,
        string paymentMethod,
        string description,
        VoucherLineRequest[] lines,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.CreateDraftAsync(
            new CreatePaymentDraftRequest(
                voucherDate,
                postingDate,
                cashBankAccountId,
                primaryPartyId,
                counterpartyName,
                referenceNo,
                paymentMethod,
                description,
                lines),
            cancellationToken);

    protected override Task<VoucherResponse> ReplaceDraftCoreAsync(
        long voucherId,
        ReplaceVoucherDraftRequest request,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.ReplaceDraftAsync(voucherId, request, cancellationToken);

    protected override Task DiscardDraftCoreAsync(
        long voucherId,
        VoucherDraftDiscardRequest request,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.DiscardDraftAsync(voucherId, request, cancellationToken);

    protected override Task<VoucherPostResponse> PostCoreAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.PostAsync(voucherId, request, cancellationToken);

    protected override Task<VoucherReversalResponse> ReverseCoreAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken) =>
        _paymentsApiClient.ReverseAsync(voucherId, request, cancellationToken);

    protected override bool TryExtractApiError(
        Exception exception,
        out HttpStatusCode statusCode,
        out string? problemCode,
        out string? correlationId)
    {
        if (exception is PaymentApiException apiException)
        {
            statusCode = apiException.StatusCode;
            problemCode = apiException.ProblemCode;
            correlationId = apiException.CorrelationId;
            return true;
        }

        statusCode = default;
        problemCode = null;
        correlationId = null;
        return false;
    }

    protected override bool TryExtractOutcomeUnknownCommandId(
        Exception exception,
        out Guid commandId)
    {
        if (exception is PaymentOutcomeUnknownException unknownException)
        {
            commandId = unknownException.CommandId;
            return true;
        }

        commandId = default;
        return false;
    }
}
