using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class JournalWorkspaceView : UserControl
{
    private readonly JournalWorkspaceViewModel _viewModel;
    private readonly FinancialOutputPreviewService? _previewService;
    private bool _initialized;

    public JournalWorkspaceView(
        JournalWorkspaceViewModel viewModel,
        FinancialOutputPreviewService? previewService = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _previewService = previewService;
        DataContext = viewModel;
    }

    private async void JournalWorkspaceView_Loaded(object sender, RoutedEventArgs e)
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

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(
                JournalIdTextBox.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var journalId) ||
            journalId <= 0)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("JournalIdPositiveRequired"),
                _viewModel.Localization.GetString("JournalsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await _viewModel.LoadAsync(journalId);
    }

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
        if (_viewModel.JournalId is not null &&
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("JournalDiscardConfirmation"),
                _viewModel.Localization.GetString("JournalDiscardTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.DiscardAsync();
    }

    private async void SubmitApproval_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SubmitForApprovalAsync();

    private async void Post_Click(object sender, RoutedEventArgs e)
    {
        var confirmation = _viewModel.Localization.Format(
            "JournalPostConfirmation",
            _viewModel.Localization.FormatNumber(_viewModel.TotalDebit),
            _viewModel.Localization.FormatNumber(_viewModel.TotalCredit),
            _viewModel.Localization.FormatDate(
                DateOnly.FromDateTime(_viewModel.PostingDate)));

        if (MessageBox.Show(
                Window.GetWindow(this),
                confirmation,
                _viewModel.Localization.GetString("JournalPostTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.PostAsync();
        FocusValidationSummaryIfNeeded();
    }

    private async void ReloadLatest_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReloadLatestAsync();

    private void ReviewChanges_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ReviewMyChanges();

    private async void JournalWorkspaceView_PreviewKeyDown(object sender, KeyEventArgs e)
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
                    _viewModel.JournalId is not { } outputId ||
                    string.Equals(_viewModel.Status, "Draft", StringComparison.Ordinal))
                {
                    _viewModel.AnnouncePrintPreviewRequiresPostedDocument();
                    StatusMessageTextBlock.Focus();
                    e.Handled = true;
                    break;
                }

                try
                {
                    await _previewService.ShowJournalAsync(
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
                if (_viewModel.JournalId is not null)
                {
                    await _viewModel.ReloadLatestAsync();
                }
                else
                {
                    await _viewModel.RefreshLookupsAsync(
                        AccountSearchTextBox.Text,
                        PartySearchTextBox.Text);
                }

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
