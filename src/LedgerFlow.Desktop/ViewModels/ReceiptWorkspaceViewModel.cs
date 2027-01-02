using System.Collections.ObjectModel;
using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ReceiptWorkspaceViewModel : VoucherWorkspaceViewModelBase
{
    private readonly IReceiptsApiClient _receiptsApiClient;

    public ReceiptWorkspaceViewModel(
        IReceiptsApiClient receiptsApiClient,
        IAccountsApiClient accountsApiClient,
        IPartiesApiClient partiesApiClient,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(
            "Receipt",
            accountsApiClient,
            partiesApiClient,
            documentEvidenceApiClient,
            localizationService)
    {
        _receiptsApiClient = receiptsApiClient;
    }

    public ObservableCollection<VoucherPartyLookupItem> CustomerParties => PrimaryParties;

    protected override bool IsEligiblePrimaryParty(VoucherPartyLookupItem party) =>
        party.IsCustomer;

    protected override Task<VoucherResponse> GetCoreAsync(
        long voucherId,
        CancellationToken cancellationToken) =>
        _receiptsApiClient.GetAsync(voucherId, cancellationToken);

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
        _receiptsApiClient.CreateDraftAsync(
            new CreateReceiptDraftRequest(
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
        _receiptsApiClient.ReplaceDraftAsync(voucherId, request, cancellationToken);

    protected override Task DiscardDraftCoreAsync(
        long voucherId,
        VoucherDraftDiscardRequest request,
        CancellationToken cancellationToken) =>
        _receiptsApiClient.DiscardDraftAsync(voucherId, request, cancellationToken);

    protected override Task<VoucherPostResponse> PostCoreAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken) =>
        _receiptsApiClient.PostAsync(voucherId, request, cancellationToken);

    protected override Task<VoucherReversalResponse> ReverseCoreAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken) =>
        _receiptsApiClient.ReverseAsync(voucherId, request, cancellationToken);

    protected override bool TryExtractApiError(
        Exception exception,
        out HttpStatusCode statusCode,
        out string? problemCode,
        out string? correlationId)
    {
        if (exception is ReceiptApiException apiException)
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
        if (exception is ReceiptOutcomeUnknownException unknownException)
        {
            commandId = unknownException.CommandId;
            return true;
        }

        commandId = default;
        return false;
    }
}
