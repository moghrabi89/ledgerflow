using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.Views;

public partial class AccountEditorDialog : Window
{
    private readonly AccountResponse? _existing;
    private readonly LocalizationService _localization;

    public AccountEditorDialog(
        AccountResponse? existing,
        long? defaultParentAccountId = null,
        LocalizationService? localizationService = null)
    {
        InitializeComponent();
        _existing = existing;
        _localization = localizationService ??
            new LocalizationService(LocalizationService.DefaultCultureName);

        ConfigureOptions(
            AccountClassComboBox,
            [
                new("Asset", _localization.GetString("OptionAccountClassAsset")),
                new("Liability", _localization.GetString("OptionAccountClassLiability")),
                new("Equity", _localization.GetString("OptionAccountClassEquity")),
                new("Revenue", _localization.GetString("OptionAccountClassRevenue")),
                new("Expense", _localization.GetString("OptionAccountClassExpense"))
            ]);
        ConfigureOptions(
            NormalBalanceComboBox,
            [
                new("Debit", _localization.GetString("OptionNormalBalanceDebit")),
                new("Credit", _localization.GetString("OptionNormalBalanceCredit"))
            ]);
        ConfigureOptions(
            PartyRoleComboBox,
            [
                new("None", _localization.GetString("OptionPartyRoleNone")),
                new("CustomerOrBoth", _localization.GetString("OptionPartyRoleCustomerOrBoth")),
                new("SupplierOrBoth", _localization.GetString("OptionPartyRoleSupplierOrBoth")),
                new("AnyParty", _localization.GetString("OptionPartyRoleAny"))
            ]);
        ConfigureOptions(
            ControlTypeComboBox,
            [
                new("None", _localization.GetString("OptionControlTypeNone")),
                new("AccountsReceivable", _localization.GetString("OptionControlTypeAccountsReceivable")),
                new("AccountsPayable", _localization.GetString("OptionControlTypeAccountsPayable"))
            ]);

        if (existing is null)
        {
            AccountClassComboBox.SelectedValue = "Asset";
            NormalBalanceComboBox.SelectedValue = "Debit";
            PartyRoleComboBox.SelectedValue = "None";
            ControlTypeComboBox.SelectedValue = "None";
            ParentAccountIdTextBox.Text = defaultParentAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        }
        else
        {
            CodeTextBox.Text = existing.Code;
            NameEnTextBox.Text = existing.NameEn;
            NameArTextBox.Text = existing.NameAr ?? string.Empty;
            ParentAccountIdTextBox.Text = existing.ParentAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            AccountClassComboBox.SelectedValue = existing.AccountClass;
            NormalBalanceComboBox.SelectedValue = existing.NormalBalance;
            PostingCheckBox.IsChecked = existing.IsPostingAccount;
            RequiresPartyCheckBox.IsChecked = existing.RequiresParty;
            PartyRoleComboBox.SelectedValue = existing.PartyRoleRequirement;
            CashCheckBox.IsChecked = existing.IsCashAccount;
            BankCheckBox.IsChecked = existing.IsBankAccount;
            ControlCheckBox.IsChecked = existing.IsControlAccount;
            ControlTypeComboBox.SelectedValue = existing.ControlAccountType;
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
                _localization.GetString("AccountParentIdInvalid"),
                _localization.GetString("AccountInvalidTitle"),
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
                _localization.GetString("AccountCodeEnglishNameRequired"),
                _localization.GetString("AccountInvalidTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var nameAr = string.IsNullOrWhiteSpace(NameArTextBox.Text)
            ? null
            : NameArTextBox.Text.Trim();
        var accountClass = AccountClassComboBox.SelectedValue?.ToString() ?? "Asset";
        var normalBalance = NormalBalanceComboBox.SelectedValue?.ToString() ?? "Debit";
        var partyRole = PartyRoleComboBox.SelectedValue?.ToString() ?? "None";
        var controlType = ControlTypeComboBox.SelectedValue?.ToString() ?? "None";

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
    private static void ConfigureOptions(
        System.Windows.Controls.ComboBox comboBox,
        IReadOnlyList<LocalizedOption> options)
    {
        comboBox.ItemsSource = options;
        comboBox.DisplayMemberPath = nameof(LocalizedOption.DisplayName);
        comboBox.SelectedValuePath = nameof(LocalizedOption.Value);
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
