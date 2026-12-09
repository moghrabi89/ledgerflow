using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PartiesViewModel : ObservableObject
{
    private readonly IPartiesApiClient _client;
    private PartyResponse? _selectedParty;
    private string? _partyTypeFilter;
    private string? _searchText;
    private string _statusMessage = "Not loaded";
    private bool _isBusy;

    public PartiesViewModel(IPartiesApiClient client)
    {
        _client = client;
    }

    public ObservableCollection<PartyResponse> Parties { get; } = [];

    public PartyResponse? SelectedParty
    {
        get => _selectedParty;
        set => SetProperty(ref _selectedParty, value);
    }

    public string? PartyTypeFilter
    {
        get => _partyTypeFilter;
        set => SetProperty(ref _partyTypeFilter, value);
    }

    public string? SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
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
        await ExecuteAsync(async () =>
        {
            var result = await _client.SearchAsync(
                PartyTypeFilter,
                SearchText,
                1,
                500,
                cancellationToken);

            Parties.Clear();
            foreach (var party in result.Items)
            {
                Parties.Add(party);
            }

            StatusMessage = $"Loaded {result.TotalCount} Party record(s), including inactive history.";
        });
    }

    public async Task CreateAsync(
        CreatePartyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateAsync(request, cancellationToken);
            StatusMessage = $"Created Party {created.PartyCode}.";
            await ReloadAndSelectAsync(created.Id, cancellationToken);
        });
    }

    public async Task SubmitSelectedForApprovalAsync(
        CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException("Select a Party before submitting approval.");

        if (!selected.IsPendingApproval)
        {
            StatusMessage = "The selected Party is not pending creation approval.";
            return;
        }

        await ExecuteAsync(async () =>
        {
            var workflow = await _client.SubmitForApprovalAsync(
                selected.Id,
                cancellationToken);
            StatusMessage =
                $"Submitted Party {selected.PartyCode} as Workflow #{workflow.Id} ({workflow.State}).";
        });
    }

    public async Task UpdateSelectedAsync(
        UpdatePartyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selected = SelectedParty
            ?? throw new InvalidOperationException("Select a Party before editing.");

        await ExecuteAsync(async () =>
        {
            var updated = await _client.UpdateAsync(selected.Id, request, cancellationToken);
            StatusMessage = $"Updated Party {updated.PartyCode}.";
            await ReloadAndSelectAsync(updated.Id, cancellationToken);
        });
    }

    public async Task DeactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException("Select a Party before deactivation.");

        await ExecuteAsync(async () =>
        {
            var updated = await _client.DeactivateAsync(
                selected.Id,
                selected.RowVersion,
                cancellationToken);
            StatusMessage = $"Deactivated Party {updated.PartyCode}.";
            await ReloadAndSelectAsync(updated.Id, cancellationToken);
        });
    }

    public async Task ReactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException("Select a Party before reactivation.");

        await ExecuteAsync(async () =>
        {
            var updated = await _client.ReactivateAsync(
                selected.Id,
                selected.RowVersion,
                cancellationToken);
            StatusMessage = $"Reactivated Party {updated.PartyCode}.";
            await ReloadAndSelectAsync(updated.Id, cancellationToken);
        });
    }

    private async Task ReloadAndSelectAsync(long partyId, CancellationToken cancellationToken)
    {
        var result = await _client.SearchAsync(
            PartyTypeFilter,
            SearchText,
            1,
            500,
            cancellationToken);

        Parties.Clear();
        foreach (var party in result.Items)
        {
            Parties.Add(party);
        }

        SelectedParty = Parties.SingleOrDefault(party => party.Id == partyId);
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
        catch (PartyApiException exception)
        {
            StatusMessage = $"Server rejected the Party operation ({(int)exception.StatusCode}).";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Party operation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
