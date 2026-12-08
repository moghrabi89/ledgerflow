using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class DimensionsViewModel(
    IOrganizationalDimensionsApiClient client) : ObservableObject
{
    private string _dimensionType = "CostCenter";
    private string? _searchText;
    private bool _activeOnly;
    private OrganizationalDimensionResponse? _selectedDimension;
    private string _code = string.Empty;
    private string _nameEn = string.Empty;
    private string? _nameAr;
    private DateTime _effectiveFrom = DateTime.Today;
    private DateTime? _effectiveTo;
    private bool _isNew = true;
    private bool _isBusy;
    private string _statusMessage = "Not loaded";

    public IReadOnlyList<string> DimensionTypes { get; } =
        ["CostCenter", "Department", "Branch", "Project", "ProfitCenter"];

    public ObservableCollection<OrganizationalDimensionResponse> Dimensions { get; } = [];

    public string DimensionType
    {
        get => _dimensionType;
        set
        {
            if (SetProperty(ref _dimensionType, value))
            {
                BeginNew();
            }
        }
    }

    public string? SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public bool ActiveOnly
    {
        get => _activeOnly;
        set => SetProperty(ref _activeOnly, value);
    }

    public OrganizationalDimensionResponse? SelectedDimension
    {
        get => _selectedDimension;
        set
        {
            if (SetProperty(ref _selectedDimension, value) &&
                value is not null)
            {
                LoadEditor(value);
            }
        }
    }

    public string Code
    {
        get => _code;
        set => SetProperty(ref _code, value ?? string.Empty);
    }

    public string NameEn
    {
        get => _nameEn;
        set => SetProperty(ref _nameEn, value ?? string.Empty);
    }

    public string? NameAr
    {
        get => _nameAr;
        set => SetProperty(ref _nameAr, value);
    }

    public DateTime EffectiveFrom
    {
        get => _effectiveFrom;
        set => SetProperty(ref _effectiveFrom, value.Date);
    }

    public DateTime? EffectiveTo
    {
        get => _effectiveTo;
        set => SetProperty(ref _effectiveTo, value?.Date);
    }

    public bool IsNew
    {
        get => _isNew;
        private set => SetProperty(ref _isNew, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public async Task LoadAsync(
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(async () =>
        {
            var response = await client.SearchAsync(
                DimensionType,
                SearchText,
                ActiveOnly,
                null,
                1,
                500,
                cancellationToken);

            Dimensions.Clear();
            foreach (var item in response.Items)
            {
                Dimensions.Add(item);
            }

            StatusMessage =
                $"Loaded {response.TotalCount} {DimensionType} record(s).";
        });

    public void BeginNew()
    {
        SelectedDimension = null;
        IsNew = true;
        Code = string.Empty;
        NameEn = string.Empty;
        NameAr = null;
        EffectiveFrom = DateTime.Today;
        EffectiveTo = null;
        StatusMessage = $"New {DimensionType}.";
    }

    public async Task SaveAsync(
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(Code) ||
            string.IsNullOrWhiteSpace(NameEn))
        {
            StatusMessage = "Code and English name are required.";
            return;
        }

        await ExecuteAsync(async () =>
        {
            OrganizationalDimensionResponse saved;
            if (IsNew)
            {
                saved = await client.CreateAsync(
                    new CreateOrganizationalDimensionRequest(
                        DimensionType,
                        Code,
                        NameEn,
                        NameAr,
                        DateOnly.FromDateTime(EffectiveFrom),
                        EffectiveTo is { } effectiveTo
                            ? DateOnly.FromDateTime(effectiveTo)
                            : null),
                    cancellationToken);
            }
            else
            {
                var selected = SelectedDimension
                    ?? throw new InvalidOperationException(
                        "Select a dimension before editing.");

                saved = await client.UpdateAsync(
                    DimensionType,
                    selected.Id,
                    new UpdateOrganizationalDimensionRequest(
                        DimensionType,
                        Code,
                        NameEn,
                        NameAr,
                        DateOnly.FromDateTime(EffectiveFrom),
                        EffectiveTo is { } effectiveTo
                            ? DateOnly.FromDateTime(effectiveTo)
                            : null,
                        selected.RowVersion),
                    cancellationToken);
            }

            await ReloadAndSelectAsync(saved.Id, cancellationToken);
            StatusMessage = $"Saved {saved.DimensionType} {saved.Code}.";
        });
    }

    public Task DeactivateSelectedAsync(
        CancellationToken cancellationToken = default) =>
        ChangeStateAsync(false, cancellationToken);

    public Task ReactivateSelectedAsync(
        CancellationToken cancellationToken = default) =>
        ChangeStateAsync(true, cancellationToken);

    private async Task ChangeStateAsync(
        bool active,
        CancellationToken cancellationToken)
    {
        var selected = SelectedDimension
            ?? throw new InvalidOperationException(
                "Select a dimension before changing its state.");

        await ExecuteAsync(async () =>
        {
            var updated = active
                ? await client.ReactivateAsync(
                    DimensionType,
                    selected.Id,
                    selected.RowVersion,
                    cancellationToken)
                : await client.DeactivateAsync(
                    DimensionType,
                    selected.Id,
                    selected.RowVersion,
                    cancellationToken);

            await ReloadAndSelectAsync(updated.Id, cancellationToken);

            StatusMessage = active
                ? $"Reactivated {updated.Code}."
                : $"Deactivated {updated.Code}. Historical assignments remain readable.";
        });
    }

    private async Task ReloadAndSelectAsync(
        long id,
        CancellationToken cancellationToken)
    {
        var response = await client.SearchAsync(
            DimensionType,
            null,
            false,
            null,
            1,
            500,
            cancellationToken);

        Dimensions.Clear();
        foreach (var item in response.Items)
        {
            Dimensions.Add(item);
        }

        SelectedDimension =
            Dimensions.SingleOrDefault(item => item.Id == id);
    }

    private void LoadEditor(
        OrganizationalDimensionResponse item)
    {
        IsNew = false;
        Code = item.Code;
        NameEn = item.NameEn;
        NameAr = item.NameAr;
        EffectiveFrom =
            item.EffectiveFrom.ToDateTime(TimeOnly.MinValue);
        EffectiveTo =
            item.EffectiveTo?.ToDateTime(TimeOnly.MinValue);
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
        catch (OrganizationalDimensionApiException exception)
        {
            StatusMessage =
                $"Server rejected the dimension operation ({(int)exception.StatusCode}).";
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            StatusMessage =
                $"Dimension operation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
