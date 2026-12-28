using System.Windows;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class LoginDialog : Window
{
    private readonly LoginDialogViewModel _viewModel;

    public LoginDialog(LoginDialogViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_viewModel.Username))
            {
                UsernameTextBox.Focus();
            }
            else
            {
                PasswordInput.Focus();
            }
        };

        Closed += (_, _) => PasswordInput.Clear();
    }

    public LoginResponse? AuthenticatedSession => _viewModel.AuthenticatedSession;

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var enteredSecret = PasswordInput.Password;
        var succeeded = await _viewModel.SignInAsync(enteredSecret);
        if (succeeded)
        {
            PasswordInput.Clear();
            DialogResult = true;
            return;
        }

        if (_viewModel.HasError)
        {
            PasswordInput.Focus();
            PasswordInput.SelectAll();
        }
    }
}
