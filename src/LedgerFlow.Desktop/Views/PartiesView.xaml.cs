using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class PartiesView : UserControl
{
    private readonly PartiesViewModel _viewModel;

    public PartiesView(PartiesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        ApplyFilters();
        await _viewModel.LoadAsync();
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PartyEditorDialog(null, _viewModel.Localization)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true && dialog.CreateRequest is not null)
        {
            await _viewModel.CreateAsync(dialog.CreateRequest);
        }
    }

    private async void SubmitApproval_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedParty is null)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("PartySelectFirst"),
                _viewModel.Localization.GetString("PartiesTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await _viewModel.SubmitSelectedForApprovalAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedParty is null)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("PartySelectFirst"),
                _viewModel.Localization.GetString("PartiesTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new PartyEditorDialog(_viewModel.SelectedParty, _viewModel.Localization)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true && dialog.UpdateRequest is not null)
        {
            await _viewModel.UpdateSelectedAsync(dialog.UpdateRequest);
        }
    }

    private async void Deactivate_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedParty is null)
        {
            return;
        }

        await _viewModel.DeactivateSelectedAsync();
    }

    private async void Reactivate_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedParty is null)
        {
            return;
        }

        await _viewModel.ReactivateSelectedAsync();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        ApplyFilters();
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        _viewModel.SearchText = SearchTextBox.Text;
    }

    private void ApplyFilters()
    {
        var selected = (PartyTypeFilterComboBox.SelectedItem as LocalizedOption)?.Value;
        _viewModel.PartyTypeFilter = string.Equals(selected, "All", StringComparison.Ordinal)
            ? null
            : selected;
        _viewModel.SearchText = SearchTextBox.Text;
    }
}
