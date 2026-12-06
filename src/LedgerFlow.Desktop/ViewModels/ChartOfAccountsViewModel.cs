using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ChartOfAccountsViewModel : ObservableObject
{
    private readonly IAccountsApiClient _accountsApiClient;
    private AccountTreeItemViewModel? _selectedAccount;
    private string _statusMessage = "Not loaded";
    private bool _isBusy;

    public ChartOfAccountsViewModel(IAccountsApiClient accountsApiClient)
    {
        _accountsApiClient = accountsApiClient;
    }

    public ObservableCollection<AccountTreeItemViewModel> Roots { get; } = [];

    public AccountTreeItemViewModel? SelectedAccount
    {
        get => _selectedAccount;
        set => SetProperty(ref _selectedAccount, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(
            async () =>
            {
                var tree = await _accountsApiClient.GetTreeAsync(cancellationToken);
                Roots.Clear();
                foreach (var root in tree)
                {
                    Roots.Add(AccountTreeItemViewModel.FromContract(root));
                }

                StatusMessage = $"Loaded {Count(Roots)} account(s).";
            });
    }

    public async Task CreateAsync(
        CreateAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await ExecuteAsync(
            async () =>
            {
                var created = await _accountsApiClient.CreateAsync(request, cancellationToken);
                StatusMessage = $"Created account {created.Code}.";
                await ReloadPreservingSelectionAsync(created.Id, cancellationToken);
            });
    }

    public async Task UpdateSelectedAsync(
        UpdateAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var selected = SelectedAccount
            ?? throw new InvalidOperationException("Select an account before editing.");

        await ExecuteAsync(
            async () =>
            {
                var updated = await _accountsApiClient.UpdateAsync(
                    selected.Account.Id,
                    request,
                    cancellationToken);
                StatusMessage = $"Updated account {updated.Code}.";
                await ReloadPreservingSelectionAsync(updated.Id, cancellationToken);
            });
    }

    public async Task DeactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedAccount
            ?? throw new InvalidOperationException("Select an account before deactivation.");

        await ExecuteAsync(
            async () =>
            {
                var updated = await _accountsApiClient.DeactivateAsync(
                    selected.Account.Id,
                    cancellationToken);
                StatusMessage = $"Deactivated account {updated.Code}.";
                await ReloadPreservingSelectionAsync(updated.Id, cancellationToken);
            });
    }

    public async Task ReactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedAccount
            ?? throw new InvalidOperationException("Select an account before reactivation.");

        await ExecuteAsync(
            async () =>
            {
                var updated = await _accountsApiClient.ReactivateAsync(
                    selected.Account.Id,
                    cancellationToken);
                StatusMessage = $"Reactivated account {updated.Code}.";
                await ReloadPreservingSelectionAsync(updated.Id, cancellationToken);
            });
    }

    private async Task ReloadPreservingSelectionAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        var tree = await _accountsApiClient.GetTreeAsync(cancellationToken);
        Roots.Clear();
        foreach (var root in tree)
        {
            Roots.Add(AccountTreeItemViewModel.FromContract(root));
        }

        SelectedAccount = Find(Roots, accountId);
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (AccountApiException exception)
        {
            StatusMessage = $"Server rejected the account operation ({(int)exception.StatusCode}).";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Account operation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static int Count(IEnumerable<AccountTreeItemViewModel> nodes) =>
        nodes.Sum(node => 1 + Count(node.Children));

    private static AccountTreeItemViewModel? Find(
        IEnumerable<AccountTreeItemViewModel> nodes,
        long accountId)
    {
        foreach (var node in nodes)
        {
            if (node.Account.Id == accountId)
            {
                return node;
            }

            var child = Find(node.Children, accountId);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }
}

public sealed class AccountTreeItemViewModel
{
    private AccountTreeItemViewModel(
        AccountResponse account,
        IEnumerable<AccountTreeItemViewModel> children)
    {
        Account = account;
        Children = new ObservableCollection<AccountTreeItemViewModel>(children);
    }

    public AccountResponse Account { get; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Account.NameAr)
            ? $"{Account.Code} — {Account.NameEn}"
            : $"{Account.Code} — {Account.NameEn} / {Account.NameAr}";

    public ObservableCollection<AccountTreeItemViewModel> Children { get; }

    public static AccountTreeItemViewModel FromContract(AccountTreeNodeResponse node) =>
        new(
            node.Account,
            node.Children.Select(FromContract));
}
