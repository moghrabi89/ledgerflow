using System.Net.Http;
using System.Windows;
using System.Windows.Markup;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class LoginDialogViewModel : LocalizedViewModelBase
{
    private readonly IAuthenticationApiClient _authenticationApiClient;
    private readonly bool _openedFromSessionExpiry;
    private string _username = string.Empty;
    private string _companyCode = string.Empty;
    private bool _isBusy;
    private bool _hasError;

    public LoginDialogViewModel(
        IAuthenticationApiClient authenticationApiClient,
        LocalizationService? localizationService = null,
        bool sessionExpired = false)
        : base(
            localizationService,
            sessionExpired ? "AuthSessionExpiredPrompt" : "AuthLoginPrompt")
    {
        ArgumentNullException.ThrowIfNull(authenticationApiClient);
        _authenticationApiClient = authenticationApiClient;
        _openedFromSessionExpiry = sessionExpired;
    }

    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value))
            {
                if (_hasError)
                {
                    HasError = false;
                }
            }
        }
    }

    public string CompanyCode
    {
        get => _companyCode;
        set => SetProperty(ref _companyCode, value);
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
        private set
        {
            if (SetProperty(ref _hasError, value))
            {
                OnPropertyChanged(nameof(IsSessionExpiredNoticeVisible));
            }
        }
    }

    public bool IsSessionExpiredNoticeVisible => _openedFromSessionExpiry && !HasError;

    public LoginResponse? AuthenticatedSession { get; private set; }

    public FlowDirection LayoutDirection => Localization.FlowDirection;

    public XmlLanguage UiLanguage =>
        XmlLanguage.GetLanguage(Localization.CurrentCultureName);

    public async Task<bool> SignInAsync(
        string password,
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return false;
        }

        var normalizedUsername = Username?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedUsername))
        {
            HasError = true;
            SetStatus("AuthUsernameRequired");
            return false;
        }

        if (string.IsNullOrEmpty(password))
        {
            HasError = true;
            SetStatus("AuthPasswordRequired");
            return false;
        }

        IsBusy = true;
        HasError = false;
        SetStatus("AuthSigningIn");

        try
        {
            var response = await _authenticationApiClient.LoginAsync(
                normalizedUsername,
                password,
                CompanyCode,
                cancellationToken);
            AuthenticatedSession = response;
            SetStatus("AuthSignInSucceeded", response.User.DisplayName);
            return true;
        }
        catch (AuthenticationApiException exception)
        {
            HasError = true;
            ApplyAuthenticationFailure(exception);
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

    private void ApplyAuthenticationFailure(AuthenticationApiException exception)
    {
        switch (exception.ProblemCode)
        {
            case "AUTH_INVALID_CREDENTIALS":
                SetStatus("AuthErrorInvalidCredentials");
                break;
            case "AUTH_ACCOUNT_LOCKED":
                if (exception.RetryAfterSeconds is > 0)
                {
                    SetStatus(
                        "AuthErrorAccountLockedWithRetry",
                        exception.RetryAfterSeconds.Value);
                }
                else
                {
                    SetStatus("AuthErrorAccountLocked");
                }

                break;
            case "AUTH_ACCOUNT_DISABLED":
                SetStatus("AuthErrorAccountDisabled");
                break;
            case "AUTH_REQUEST_INVALID":
                SetStatus("AuthErrorRequestInvalid");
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
