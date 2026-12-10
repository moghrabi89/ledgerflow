using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PaymentWorkspaceView : UserControl
{
    private readonly PaymentWorkspaceViewModel _viewModel;
    private readonly FinancialOutputPreviewService? _previewService;
    private bool _initialized;

    public PaymentWorkspaceView(
        PaymentWorkspaceViewModel viewModel,
        FinancialOutputPreviewService? previewService = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _previewService = previewService;
        DataContext = viewModel;
    }

    private async void PaymentWorkspaceView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await _viewModel.InitializeAsync();
    }

    private void NewDraft_Click(object sender, RoutedEventArgs e) =>
        _viewModel.NewDraft();

    private async void RefreshLookups_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.RefreshLookupsAsync(
            AccountSearchTextBox.Text,
            PartySearchTextBox.Text);

    private void AddLine_Click(object sender, RoutedEventArgs e) =>
        _viewModel.AddLine();

    private void RemoveLine_Click(object sender, RoutedEventArgs e) =>
        _viewModel.RemoveSelectedLine();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.SaveAsync();
        FocusValidationSummaryIfNeeded();
    }

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.VoucherId is not null &&
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("PaymentDiscardConfirmation"),
                _viewModel.Localization.GetString("PaymentDiscardTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.DiscardAsync();
    }

    private async void Post_Click(object sender, RoutedEventArgs e)
    {
        var confirmation = _viewModel.Localization.Format(
            "PaymentPostConfirmation",
            _viewModel.Localization.FormatNumber(_viewModel.Amount),
            _viewModel.Localization.FormatNumber(_viewModel.TotalAllocated),
            _viewModel.Localization.FormatDate(DateOnly.FromDateTime(_viewModel.PostingDate)));

        if (MessageBox.Show(
                Window.GetWindow(this),
                confirmation,
                _viewModel.Localization.GetString("PaymentPostTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.PostAsync();
        FocusValidationSummaryIfNeeded();
    }

    private async void Reverse_Click(object sender, RoutedEventArgs e)
    {
        var reason = _viewModel.ReversalReason.Trim();
        if (reason.Length == 0)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("PaymentReverseReasonRequired"),
                _viewModel.Localization.GetString("PaymentReverseTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirmation = _viewModel.Localization.Format(
            "PaymentReverseConfirmation",
            _viewModel.OfficialNumberDisplay,
            _viewModel.Localization.FormatNumber(_viewModel.Amount),
            _viewModel.Localization.FormatDate(DateOnly.FromDateTime(_viewModel.ReversalPostingDate)),
            reason);

        if (MessageBox.Show(
                Window.GetWindow(this),
                confirmation,
                _viewModel.Localization.GetString("PaymentReverseTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.ReverseAsync();
    }

    private void ReviewChanges_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ReviewMyChanges();

    private async void PaymentWorkspaceView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var action = AccountingKeyboardShortcutRouter.Resolve(e.Key, Keyboard.Modifiers);
        switch (action)
        {
            case AccountingShortcutAction.NewDraft:
                _viewModel.NewDraft();
                AccountSearchTextBox.Focus();
                e.Handled = true;
                break;

            case AccountingShortcutAction.SaveDraft:
                await _viewModel.SaveAsync();
                FocusValidationSummaryIfNeeded();
                e.Handled = true;
                break;

            case AccountingShortcutAction.Search:
                AccountSearchTextBox.Focus();
                AccountSearchTextBox.SelectAll();
                e.Handled = true;
                break;

            case AccountingShortcutAction.PrintPreview:
                if (_previewService is null ||
                    _viewModel.VoucherId is not { } outputId ||
                    string.Equals(_viewModel.Status, "Draft", StringComparison.Ordinal))
                {
                    _viewModel.AnnouncePrintPreviewRequiresPostedDocument();
                    StatusMessageTextBlock.Focus();
                    e.Handled = true;
                    break;
                }

                try
                {
                    await _previewService.ShowPaymentAsync(
                        outputId,
                        Window.GetWindow(this));
                    _viewModel.AnnouncePrintPreviewOpened();
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _viewModel.AnnouncePrintPreviewFailed();
                    StatusMessageTextBlock.Focus();
                }

                e.Handled = true;
                break;

            case AccountingShortcutAction.Refresh:
                await _viewModel.RefreshLookupsAsync(
                    AccountSearchTextBox.Text,
                    PartySearchTextBox.Text);
                e.Handled = true;
                break;

            case AccountingShortcutAction.Cancel:
                Keyboard.ClearFocus();
                e.Handled = true;
                break;

            case AccountingShortcutAction.None:
            default:
                break;
        }
    }

    private void FocusValidationSummaryIfNeeded()
    {
        if (!_viewModel.HasValidationSummary)
        {
            return;
        }

        StatusMessageTextBlock.Focus();
        StatusMessageTextBlock.BringIntoView();
    }
}
