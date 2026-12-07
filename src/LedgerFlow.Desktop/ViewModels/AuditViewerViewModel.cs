using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class AuditViewerViewModel : ObservableObject
{
    private readonly IAuditViewerApiClient _client;
    private AuditEventResponse? _selectedEvent;
    private string _eventTypeFilter = string.Empty;
    private string _entityTypeFilter = string.Empty;
    private string _userIdFilter = string.Empty;
    private string _statusMessage = "Not loaded";
    private bool _isBusy;
    private long? _nextBeforeId;

    public AuditViewerViewModel(IAuditViewerApiClient client)
    {
        _client = client;
    }

    public ObservableCollection<AuditEventResponse> Events { get; } = [];

    public AuditEventResponse? SelectedEvent
    {
        get => _selectedEvent;
        set => SetProperty(ref _selectedEvent, value);
    }

    public string EventTypeFilter
    {
        get => _eventTypeFilter;
        set => SetProperty(ref _eventTypeFilter, value);
    }

    public string EntityTypeFilter
    {
        get => _entityTypeFilter;
        set => SetProperty(ref _entityTypeFilter, value);
    }

    public string UserIdFilter
    {
        get => _userIdFilter;
        set => SetProperty(ref _userIdFilter, value);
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

    public bool HasNextPage => _nextBeforeId.HasValue;

    public Task LoadAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(reset: true, cancellationToken);

    public Task LoadNextAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(reset: false, cancellationToken);

    private async Task QueryAsync(bool reset, CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        if (!TryParseUserId(UserIdFilter, out var userId))
        {
            StatusMessage = "User ID filter must be a positive whole number.";
            return;
        }

        if (!reset && !_nextBeforeId.HasValue)
        {
            StatusMessage = "No additional audit records are available.";
            return;
        }

        IsBusy = true;
        try
        {
            var page = await _client.QueryAsync(
                new AuditViewerQuery(
                    reset ? null : _nextBeforeId,
                    userId,
                    EventTypeFilter,
                    EntityTypeFilter),
                cancellationToken);

            if (reset)
            {
                Events.Clear();
            }

            foreach (var item in page.Items)
            {
                Events.Add(item);
            }

            _nextBeforeId = page.NextBeforeId;
            OnPropertyChanged(nameof(HasNextPage));
            SelectedEvent = Events.FirstOrDefault();
            StatusMessage = _nextBeforeId.HasValue
                ? $"Loaded {Events.Count} audit record(s). More records are available."
                : $"Loaded {Events.Count} audit record(s).";
        }
        catch (AuditViewerApiException exception)
        {
            StatusMessage = $"Server rejected the audit query ({(int)exception.StatusCode}).";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Audit query failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParseUserId(string? value, out long? userId)
    {
        userId = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (long.TryParse(
                value.Trim(),
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out var parsed) &&
            parsed > 0)
        {
            userId = parsed;
            return true;
        }

        return false;
    }
}
