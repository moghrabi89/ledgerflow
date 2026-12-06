using System.Windows;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
