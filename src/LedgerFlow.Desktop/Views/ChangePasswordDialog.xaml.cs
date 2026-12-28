using System.Windows;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class ChangePasswordDialog : Window
{
    private readonly ChangePasswordDialogViewModel _viewModel;

    public ChangePasswordDialog(ChangePasswordDialogViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += (_, _) => CurrentPasswordInput.Focus();
        Closed += (_, _) => ClearInputs();
    }

    private async void UpdatePassword_Click(object sender, RoutedEventArgs e)
    {
        var succeeded = await _viewModel.ChangePasswordAsync(
            CurrentPasswordInput.Password,
            NewPasswordInput.Password,
            ConfirmPasswordInput.Password);
        if (succeeded)
        {
            ClearInputs();
            DialogResult = true;
            return;
        }

        if (_viewModel.HasError)
        {
            CurrentPasswordInput.Focus();
            CurrentPasswordInput.SelectAll();
        }
    }

    private void ClearInputs()
    {
        CurrentPasswordInput.Clear();
        NewPasswordInput.Clear();
        ConfirmPasswordInput.Clear();
    }
}
