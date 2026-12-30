using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class SecurityAdministrationView : UserControl
{
    private readonly SecurityAdministrationViewModel _viewModel;
    private bool _syncingPassword;

    public SecurityAdministrationView(SecurityAdministrationViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void NewUserPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword || sender is not PasswordBox box)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            _viewModel.NewUserPasswordInput = box.Password;
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    private void ResetPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword || sender is not PasswordBox box)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            _viewModel.ResetPasswordInput = box.Password;
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingPassword)
        {
            return;
        }

        if (e.PropertyName == nameof(SecurityAdministrationViewModel.NewUserPasswordInput) &&
            string.IsNullOrEmpty(_viewModel.NewUserPasswordInput) &&
            !string.IsNullOrEmpty(NewUserPasswordBox.Password))
        {
            _syncingPassword = true;
            try
            {
                NewUserPasswordBox.Clear();
            }
            finally
            {
                _syncingPassword = false;
            }
        }
        else if (e.PropertyName == nameof(SecurityAdministrationViewModel.ResetPasswordInput) &&
                 string.IsNullOrEmpty(_viewModel.ResetPasswordInput) &&
                 !string.IsNullOrEmpty(ResetPasswordBox.Password))
        {
            _syncingPassword = true;
            try
            {
                ResetPasswordBox.Clear();
            }
            finally
            {
                _syncingPassword = false;
            }
        }
    }
}
