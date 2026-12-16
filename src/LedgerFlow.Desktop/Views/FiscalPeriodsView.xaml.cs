using System.Windows;
using System.Windows.Controls;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Desktop.Views;

public partial class FiscalPeriodsView : UserControl
{
    private readonly FiscalPeriodsViewModel _viewModel;

    public FiscalPeriodsView(FiscalPeriodsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        var today = DateTime.Today;
        var start = new DateTime(today.Year, 1, 1);
        FiscalYearStartDatePicker.SelectedDate = start;
        FiscalYearEndDatePicker.SelectedDate = start.AddYears(1).AddDays(-1);
        FiscalYearCodeTextBox.Text = today.Year.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadFiscalYearsAsync();
    }

    private async void CreateYear_Click(object sender, RoutedEventArgs e)
    {
        var code = FiscalYearCodeTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code) ||
            FiscalYearStartDatePicker.SelectedDate is not { } start ||
            FiscalYearEndDatePicker.SelectedDate is not { } end)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("FiscalCodeDatesRequired"),
                _viewModel.Localization.GetString("FiscalYearTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        await _viewModel.CreateFiscalYearAsync(new CreateFiscalYearRequest(
            code,
            DateOnly.FromDateTime(start),
            DateOnly.FromDateTime(end),
            IsCurrentCheckBox.IsChecked == true));
    }

    private async void FiscalYearsGrid_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!IsInitialized || _viewModel.SelectedFiscalYear is null)
        {
            return;
        }

        await _viewModel.LoadSelectedPeriodsAsync();
    }

    private async void GeneratePeriods_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedFiscalYear is null)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("FiscalSelectYearFirst"),
                _viewModel.Localization.GetString("FiscalPeriodsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        await _viewModel.GeneratePeriodsAsync();
    }

    private async void LockPeriod_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangePeriodState(out var reason))
        {
            return;
        }

        await _viewModel.LockSelectedPeriodAsync(reason);
    }

    private async void ReopenPeriod_Click(object sender, RoutedEventArgs e)
    {
        if (!CanChangePeriodState(out var reason))
        {
            return;
        }

        await _viewModel.ReopenSelectedPeriodAsync(reason);
    }

    private bool CanChangePeriodState(out string reason)
    {
        reason = ReasonTextBox.Text.Trim();

        if (_viewModel.SelectedPeriod is null)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("FiscalSelectPeriodFirst"),
                _viewModel.Localization.GetString("FiscalPeriodsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            MessageBox.Show(
                Window.GetWindow(this),
                _viewModel.Localization.GetString("FiscalReasonRequired"),
                _viewModel.Localization.GetString("FiscalPeriodsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        return true;
    }
}
