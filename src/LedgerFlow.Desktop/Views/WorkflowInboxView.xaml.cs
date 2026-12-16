using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class WorkflowInboxView : UserControl
{
    private readonly WorkflowInboxViewModel _viewModel;
    private bool _initialized;

    public WorkflowInboxView(WorkflowInboxViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void WorkflowInboxView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await _viewModel.LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.LoadAsync();

    private async void Approve_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ApproveAsync();

    private async void Return_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.ReturnAsync();

    private async void Reject_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.RejectAsync();
}
