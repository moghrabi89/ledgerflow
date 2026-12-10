using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PartiesViewModel : LocalizedViewModelBase
{
    private readonly IPartiesApiClient _client;
    private PartyResponse? _selectedParty;
    private string? _partyTypeFilter;
    private string? _searchText;
    private bool _isBusy;

    public PartiesViewModel(
        IPartiesApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<PartyResponse> Parties { get; } = [];

    public IReadOnlyList<LocalizedOption> PartyTypeOptions =>
        [
            new("All", T("UiAll")),
            new("Customer", T("UiCustomer")),
            new("Supplier", T("UiSupplier")),
            new("Both", T("UiBoth"))
        ];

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

            SetStatus("PartiesLoaded", result.TotalCount);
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
            SetStatus("PartyCreated", created.PartyCode);
            await ReloadAndSelectAsync(created.Id, cancellationToken);
        });
    }

    public async Task SubmitSelectedForApprovalAsync(
        CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException(T("PartySelectBeforeApproval"));

        if (!selected.IsPendingApproval)
        {
            SetStatus("PartyNotPendingApproval");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var workflow = await _client.SubmitForApprovalAsync(
                selected.Id,
                cancellationToken);
            SetStatus("PartySubmittedApproval", selected.PartyCode, workflow.Id, workflow.State);
        });
    }

    public async Task UpdateSelectedAsync(
        UpdatePartyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selected = SelectedParty
            ?? throw new InvalidOperationException(T("PartySelectBeforeEditing"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.UpdateAsync(selected.Id, request, cancellationToken);
            SetStatus("PartyUpdated", updated.PartyCode);
            await ReloadAndSelectAsync(updated.Id, cancellationToken);
        });
    }

    public async Task DeactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException(T("PartySelectBeforeDeactivation"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.DeactivateAsync(
                selected.Id,
                selected.RowVersion,
                cancellationToken);
            SetStatus("PartyDeactivated", updated.PartyCode);
            await ReloadAndSelectAsync(updated.Id, cancellationToken);
        });
    }

    public async Task ReactivateSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedParty
            ?? throw new InvalidOperationException(T("PartySelectBeforeReactivation"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.ReactivateAsync(
                selected.Id,
                selected.RowVersion,
                cancellationToken);
            SetStatus("PartyReactivated", updated.PartyCode);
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
    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(PartyTypeOptions));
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
            SetStatus("PartyServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("PartyOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
