using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PaymentWorkspaceView : UserControl
{
    private readonly PaymentWorkspaceViewModel _viewModel;
    private bool _initialized;

    public PaymentWorkspaceView(PaymentWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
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

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.SaveAsync();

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
            _viewModel.Amount.ToString("N3", System.Globalization.CultureInfo.CurrentCulture),
            _viewModel.TotalAllocated.ToString("N3", System.Globalization.CultureInfo.CurrentCulture),
            _viewModel.PostingDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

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
            _viewModel.Amount.ToString("N3", System.Globalization.CultureInfo.CurrentCulture),
            _viewModel.ReversalPostingDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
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
