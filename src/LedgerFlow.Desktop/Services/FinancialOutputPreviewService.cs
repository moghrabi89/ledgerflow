using System.Reflection;
using System.Windows;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Desktop.Services;

public sealed class FinancialOutputPreviewService(
    IJournalsApiClient journals,
    IReceiptsApiClient receipts,
    IPaymentsApiClient payments,
    LocalizationService localization)
{
    public async Task ShowJournalAsync(
        long journalId,
        Window? owner,
        CancellationToken cancellationToken = default)
    {
        var model = await journals.GetPrintModelAsync(journalId, cancellationToken);
        Show(
            AccountingDocumentPrintTemplates.Journal(
                model,
                ApplicationVersion(),
                localization.CurrentCultureName),
            owner);
    }

    public async Task ShowReceiptAsync(
        long voucherId,
        Window? owner,
        CancellationToken cancellationToken = default)
    {
        var model = await receipts.GetPrintModelAsync(voucherId, cancellationToken);
        Show(
            AccountingDocumentPrintTemplates.Voucher(
                model,
                ApplicationVersion(),
                localization.CurrentCultureName),
            owner);
    }

    public async Task ShowPaymentAsync(
        long voucherId,
        Window? owner,
        CancellationToken cancellationToken = default)
    {
        var model = await payments.GetPrintModelAsync(voucherId, cancellationToken);
        Show(
            AccountingDocumentPrintTemplates.Voucher(
                model,
                ApplicationVersion(),
                localization.CurrentCultureName),
            owner);
    }

    private void Show(PrintLayoutDocument layout, Window? owner)
    {
        var host = new PrintPreviewHost();
        host.Load(layout);

        var window = new Window
        {
            Title = localization.GetString("UiPrintPreview"),
            Width = 1100d,
            Height = 800d,
            MinWidth = 760d,
            MinHeight = 540d,
            Content = host,
            FlowDirection = layout.ContentFlowDirection,
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner
        };

        if (owner is not null)
        {
            window.Owner = owner;
        }

        window.ShowDialog();
    }

    private static string ApplicationVersion() =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ??
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ??
        "0.0.0";
}
