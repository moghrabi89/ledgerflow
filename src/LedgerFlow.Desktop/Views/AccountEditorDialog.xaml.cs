using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Views;

public partial class AccountEditorDialog : Window
{
    private readonly AccountResponse? _existing;

    public AccountEditorDialog(AccountResponse? existing, long? defaultParentAccountId = null)
    {
        InitializeComponent();
        _existing = existing;

        AccountClassComboBox.ItemsSource = new[] { "Asset", "Liability", "Equity", "Revenue", "Expense" };
        NormalBalanceComboBox.ItemsSource = new[] { "Debit", "Credit" };
        PartyRoleComboBox.ItemsSource = new[] { "None", "CustomerOrBoth", "SupplierOrBoth", "AnyParty" };
        ControlTypeComboBox.ItemsSource = new[] { "None", "AccountsReceivable", "AccountsPayable" };

        if (existing is null)
        {
            AccountClassComboBox.SelectedItem = "Asset";
            NormalBalanceComboBox.SelectedItem = "Debit";
            PartyRoleComboBox.SelectedItem = "None";
            ControlTypeComboBox.SelectedItem = "None";
            ParentAccountIdTextBox.Text = defaultParentAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        }
        else
        {
            CodeTextBox.Text = existing.Code;
            NameEnTextBox.Text = existing.NameEn;
            NameArTextBox.Text = existing.NameAr ?? string.Empty;
            ParentAccountIdTextBox.Text = existing.ParentAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            AccountClassComboBox.SelectedItem = existing.AccountClass;
            NormalBalanceComboBox.SelectedItem = existing.NormalBalance;
            PostingCheckBox.IsChecked = existing.IsPostingAccount;
            RequiresPartyCheckBox.IsChecked = existing.RequiresParty;
            PartyRoleComboBox.SelectedItem = existing.PartyRoleRequirement;
            CashCheckBox.IsChecked = existing.IsCashAccount;
            BankCheckBox.IsChecked = existing.IsBankAccount;
            ControlCheckBox.IsChecked = existing.IsControlAccount;
            ControlTypeComboBox.SelectedItem = existing.ControlAccountType;
        }
    }

    public CreateAccountRequest? CreateRequest { get; private set; }

    public UpdateAccountRequest? UpdateRequest { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParentAccountId(out var parentAccountId))
        {
            MessageBox.Show(
                this,
                "Parent Account ID must be empty or a positive integer.",
                "Invalid account",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var code = CodeTextBox.Text.Trim();
        var nameEn = NameEnTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(nameEn))
        {
            MessageBox.Show(
                this,
                "Code and English name are required.",
                "Invalid account",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var nameAr = string.IsNullOrWhiteSpace(NameArTextBox.Text)
            ? null
            : NameArTextBox.Text.Trim();
        var accountClass = AccountClassComboBox.SelectedItem?.ToString() ?? "Asset";
        var normalBalance = NormalBalanceComboBox.SelectedItem?.ToString() ?? "Debit";
        var partyRole = PartyRoleComboBox.SelectedItem?.ToString() ?? "None";
        var controlType = ControlTypeComboBox.SelectedItem?.ToString() ?? "None";

        if (_existing is null)
        {
            CreateRequest = new CreateAccountRequest(
                code,
                nameEn,
                nameAr,
                parentAccountId,
                accountClass,
                normalBalance,
                PostingCheckBox.IsChecked == true,
                RequiresPartyCheckBox.IsChecked == true,
                partyRole,
                CashCheckBox.IsChecked == true,
                BankCheckBox.IsChecked == true,
                ControlCheckBox.IsChecked == true,
                controlType);
        }
        else
        {
            UpdateRequest = new UpdateAccountRequest(
                code,
                nameEn,
                nameAr,
                parentAccountId,
                accountClass,
                normalBalance,
                PostingCheckBox.IsChecked == true,
                RequiresPartyCheckBox.IsChecked == true,
                partyRole,
                CashCheckBox.IsChecked == true,
                BankCheckBox.IsChecked == true,
                ControlCheckBox.IsChecked == true,
                controlType,
                _existing.RowVersion);
        }

        DialogResult = true;
    }

    private bool TryParentAccountId(out long? parentAccountId)
    {
        var value = ParentAccountIdTextBox.Text.Trim();
        if (string.IsNullOrEmpty(value))
        {
            parentAccountId = null;
            return true;
        }

        if (long.TryParse(value, out var parsed) && parsed > 0)
        {
            parentAccountId = parsed;
            return true;
        }

        parentAccountId = null;
        return false;
    }
}
