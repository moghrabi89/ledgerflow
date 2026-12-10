using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class DimensionsViewModel : LocalizedViewModelBase
{
    private readonly IOrganizationalDimensionsApiClient _client;

    public DimensionsViewModel(
        IOrganizationalDimensionsApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }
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

    public IReadOnlyList<LocalizedOption> DimensionTypes =>
        [
            new("CostCenter", T("OptionDimensionCostCenter")),
            new("Department", T("OptionDimensionDepartment")),
            new("Branch", T("OptionDimensionBranch")),
            new("Project", T("OptionDimensionProject")),
            new("ProfitCenter", T("OptionDimensionProfitCenter"))
        ];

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
    public async Task LoadAsync(
            CancellationToken cancellationToken = default) =>
            await ExecuteAsync(async () =>
            {
                var response = await _client.SearchAsync(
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

                SetStatus("DimensionsLoaded", response.TotalCount, DimensionType);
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
        SetStatus("DimensionsNew", DimensionType);
    }

    public async Task SaveAsync(
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(Code) ||
            string.IsNullOrWhiteSpace(NameEn))
        {
            SetStatus("DimensionsCodeEnglishNameRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            OrganizationalDimensionResponse saved;
            if (IsNew)
            {
                saved = await _client.CreateAsync(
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

                saved = await _client.UpdateAsync(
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
            SetStatus("DimensionsSaved", saved.DimensionType, saved.Code);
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
            ?? throw new InvalidOperationException(T("DimensionsSelectBeforeStateChange"));

        await ExecuteAsync(async () =>
        {
            var updated = active
                ? await _client.ReactivateAsync(
                    DimensionType,
                    selected.Id,
                    selected.RowVersion,
                    cancellationToken)
                : await _client.DeactivateAsync(
                    DimensionType,
                    selected.Id,
                    selected.RowVersion,
                    cancellationToken);

            await ReloadAndSelectAsync(updated.Id, cancellationToken);

            SetStatus(
                active ? "DimensionsReactivated" : "DimensionsDeactivated",
                updated.Code);
        });
    }

    private async Task ReloadAndSelectAsync(
        long id,
        CancellationToken cancellationToken)
    {
        var response = await _client.SearchAsync(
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
    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(DimensionTypes));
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
            SetStatus("DimensionsServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException)
        {
            SetStatus("DimensionsOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
