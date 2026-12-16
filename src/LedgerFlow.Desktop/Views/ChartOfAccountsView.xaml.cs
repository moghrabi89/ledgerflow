using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class ChartOfAccountsView : UserControl
{
    private readonly ChartOfAccountsViewModel _viewModel;

    public ChartOfAccountsView(ChartOfAccountsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadAsync();
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        long? defaultParentId = _viewModel.SelectedAccount?.Account.IsPostingAccount == false
            ? _viewModel.SelectedAccount.Account.Id
            : null;

        var dialog = new AccountEditorDialog(null, defaultParentId, _viewModel.Localization)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true && dialog.CreateRequest is not null)
        {
            await _viewModel.CreateAsync(dialog.CreateRequest);
        }
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedAccount is null)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("AccountsSelectFirst"),
                _viewModel.Localization.GetString("AccountsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new AccountEditorDialog(_viewModel.SelectedAccount.Account, localizationService: _viewModel.Localization)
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
        if (_viewModel.SelectedAccount is null)
        {
            return;
        }

        await _viewModel.DeactivateSelectedAsync();
    }

    private async void Reactivate_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedAccount is null)
        {
            return;
        }

        await _viewModel.ReactivateSelectedAsync();
    }

    private void AccountsTree_SelectedItemChanged(
        object sender,
        RoutedPropertyChangedEventArgs<object> e)
    {
        _viewModel.SelectedAccount = e.NewValue as AccountTreeItemViewModel;
    }
}
