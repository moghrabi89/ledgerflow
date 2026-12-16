using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.Views;

public partial class PartyEditorDialog : Window
{
    private readonly PartyResponse? _existing;
    private readonly LocalizationService _localization;

    public PartyEditorDialog(
        PartyResponse? existing,
        LocalizationService? localizationService = null)
    {
        InitializeComponent();
        _existing = existing;
        _localization = localizationService ??
            new LocalizationService(LocalizationService.DefaultCultureName);
        PartyTypeComboBox.ItemsSource = new LocalizedOption[]
        {
            new("Customer", _localization.GetString("UiCustomer")),
            new("Supplier", _localization.GetString("UiSupplier")),
            new("Both", _localization.GetString("UiBoth"))
        };
        PartyTypeComboBox.DisplayMemberPath = nameof(LocalizedOption.DisplayName);
        PartyTypeComboBox.SelectedValuePath = nameof(LocalizedOption.Value);

        if (existing is null)
        {
            PartyTypeComboBox.SelectedValue = "Customer";
            return;
        }

        PartyCodeTextBox.Text = existing.PartyCode;
        PartyTypeComboBox.SelectedValue = existing.PartyType;
        NameEnTextBox.Text = existing.NameEn;
        NameArTextBox.Text = existing.NameAr ?? string.Empty;
        TaxRegistrationTextBox.Text = existing.TaxRegistrationNo ?? string.Empty;
        NationalCompanyTextBox.Text = existing.NationalOrCompanyNo ?? string.Empty;
        AddressTextBox.Text = existing.Address ?? string.Empty;
        PhoneTextBox.Text = existing.Phone ?? string.Empty;
        EmailTextBox.Text = existing.Email ?? string.Empty;
        ReceivableAccountTextBox.Text =
            existing.DefaultReceivableAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        PayableAccountTextBox.Text =
            existing.DefaultPayableAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        NotesTextBox.Text = existing.Notes ?? string.Empty;
    }

    public CreatePartyRequest? CreateRequest { get; private set; }

    public UpdatePartyRequest? UpdateRequest { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryOptionalId(ReceivableAccountTextBox.Text, out var receivableAccountId) ||
            !TryOptionalId(PayableAccountTextBox.Text, out var payableAccountId))
        {
            MessageBox.Show(
                this,
                _localization.GetString("PartyDefaultAccountsInvalid"),
                _localization.GetString("PartyInvalidTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var partyCode = PartyCodeTextBox.Text.Trim();
        var nameEn = NameEnTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(partyCode) || string.IsNullOrWhiteSpace(nameEn))
        {
            MessageBox.Show(
                this,
                _localization.GetString("PartyCodeEnglishNameRequired"),
                _localization.GetString("PartyInvalidTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var partyType = PartyTypeComboBox.SelectedValue?.ToString() ?? "Customer";

        if (_existing is null)
        {
            CreateRequest = new CreatePartyRequest(
                partyCode,
                partyType,
                nameEn,
                Optional(NameArTextBox.Text),
                Optional(TaxRegistrationTextBox.Text),
                Optional(NationalCompanyTextBox.Text),
                Optional(AddressTextBox.Text),
                Optional(PhoneTextBox.Text),
                Optional(EmailTextBox.Text),
                receivableAccountId,
                payableAccountId,
                Optional(NotesTextBox.Text));
        }
        else
        {
            UpdateRequest = new UpdatePartyRequest(
                partyCode,
                partyType,
                nameEn,
                Optional(NameArTextBox.Text),
                Optional(TaxRegistrationTextBox.Text),
                Optional(NationalCompanyTextBox.Text),
                Optional(AddressTextBox.Text),
                Optional(PhoneTextBox.Text),
                Optional(EmailTextBox.Text),
                receivableAccountId,
                payableAccountId,
                Optional(NotesTextBox.Text),
                _existing.RowVersion);
        }

        DialogResult = true;
    }

    private static bool TryOptionalId(string value, out long? id)
    {
        var normalized = value.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            id = null;
            return true;
        }

        if (long.TryParse(
                normalized,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed) &&
            parsed > 0)
        {
            id = parsed;
            return true;
        }

        id = null;
        return false;
    }

    private static string? Optional(string value)
    {
        var normalized = value.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
