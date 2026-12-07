using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class ReceiptWorkspaceView : UserControl
{
    private readonly ReceiptWorkspaceViewModel _viewModel;
    private bool _initialized;

    public ReceiptWorkspaceView(ReceiptWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void ReceiptWorkspaceView_Loaded(object sender, RoutedEventArgs e)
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

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SaveAsync();

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.VoucherId is not null &&
            MessageBox.Show(
                Window.GetWindow(this),
                "Discard this Receipt Draft? This removes the unposted Draft.",
                "Discard Receipt Draft",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.DiscardAsync();
    }

    private async void Post_Click(object sender, RoutedEventArgs e)
    {
        var confirmation =
            $"Post Receipt Voucher?{Environment.NewLine}{Environment.NewLine}" +
            $"Receipt Amount: {_viewModel.Amount:N3} JOD{Environment.NewLine}" +
            $"Allocated: {_viewModel.TotalAllocated:N3} JOD{Environment.NewLine}" +
            $"Posting Date: {_viewModel.PostingDate:yyyy-MM-dd}{Environment.NewLine}{Environment.NewLine}" +
            "Posting creates one immutable Receipt Journal with JournalNo equal to VoucherNo. Corrections require reversal.";

        if (MessageBox.Show(
                Window.GetWindow(this),
                confirmation,
                "Post Receipt Voucher",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.PostAsync();
    }

    private async void Reverse_Click(object sender, RoutedEventArgs e)
    {
        var reason = _viewModel.ReversalReason.Trim();
        if (reason.Length == 0)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                "Enter a reversal reason before reversing the Receipt.",
                "Reverse Receipt Voucher",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirmation =
            $"Reverse Receipt {_viewModel.OfficialNumberDisplay}?{Environment.NewLine}{Environment.NewLine}" +
            $"Amount: {_viewModel.Amount:N3} JOD{Environment.NewLine}" +
            $"Reversal Date: {_viewModel.ReversalPostingDate:yyyy-MM-dd}{Environment.NewLine}" +
            $"Reason: {reason}{Environment.NewLine}{Environment.NewLine}" +
            "The original Receipt and Journal remain immutable. A separate RX reversal Journal will be posted.";

        if (MessageBox.Show(
                Window.GetWindow(this),
                confirmation,
                "Reverse Receipt Voucher",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await _viewModel.ReverseAsync();
    }

    private void ReviewChanges_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ReviewMyChanges();

    private async void ReceiptWorkspaceView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            _viewModel.NewDraft();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            await _viewModel.SaveAsync();
            e.Handled = true;
        }
    }
}
