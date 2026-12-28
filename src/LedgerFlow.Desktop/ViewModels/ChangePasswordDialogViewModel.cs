using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Markup;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ChangePasswordDialogViewModel : LocalizedViewModelBase
{
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private bool _isBusy;
    private bool _hasError;

    public ChangePasswordDialogViewModel(
        IAuthenticationApiClient authenticationApiClient,
        LocalizationService? localizationService = null)
        : base(localizationService, "AuthChangePasswordPrompt")
    {
        ArgumentNullException.ThrowIfNull(authenticationApiClient);
        _authenticationApiClient = authenticationApiClient;
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanSubmit));
            }
        }
    }

    public bool CanSubmit => !IsBusy;

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public bool PasswordChanged { get; private set; }

    public FlowDirection LayoutDirection => Localization.FlowDirection;

    public XmlLanguage UiLanguage =>
        XmlLanguage.GetLanguage(Localization.CurrentCultureName);

    public async Task<bool> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        string confirmPassword,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        if (string.IsNullOrEmpty(currentPassword))
        {
            HasError = true;
            SetStatus("AuthCurrentPasswordRequired");
            return false;
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length is < 12 or > 256)
        {
            HasError = true;
            SetStatus("AuthNewPasswordPolicyInvalid");
            return false;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            HasError = true;
            SetStatus("AuthPasswordMismatch");
            return false;
        }

        IsBusy = true;
        HasError = false;
        SetStatus("AuthChangingPassword");

        try
        {
            await _authenticationApiClient.ChangePasswordAsync(
                currentPassword,
                newPassword,
                cancellationToken);
            PasswordChanged = true;
            SetStatus("AuthPasswordChangedSuccess");
            return true;
        }
        catch (AuthenticationApiException exception)
        {
            HasError = true;
            ApplyChangePasswordFailure(exception);
            return false;
        }
        catch (HttpRequestException)
        {
            HasError = true;
            SetStatus("AuthErrorServerUnavailable");
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            HasError = true;
            SetStatus("AuthErrorServerUnavailable");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(LayoutDirection), nameof(UiLanguage));
    }

    private void ApplyChangePasswordFailure(AuthenticationApiException exception)
    {
        if (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            SetStatus("AuthSessionExpiredPrompt");
            return;
        }

        switch (exception.ProblemCode)
        {
            case "AUTH_INVALID_CURRENT_PASSWORD":
                SetStatus("AuthErrorInvalidCurrentPassword");
                break;
            case "AUTH_PASSWORD_POLICY_VIOLATION":
                SetStatus("AuthNewPasswordPolicyInvalid");
                break;
            default:
                SetStatus(
                    "AuthErrorServerRejected",
                    (int)exception.StatusCode,
                    exception.ProblemCode ?? "UNKNOWN");
                break;
        }
    }
}
