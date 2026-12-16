using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class WorkflowInboxViewModel : LocalizedViewModelBase
{
    private readonly IWorkflowApiClient _client;

    public WorkflowInboxViewModel(
        IWorkflowApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }
    private WorkflowResponse? _selectedWorkflow;
    private string _reason = string.Empty;
    private bool _isBusy;

    public ObservableCollection<WorkflowResponse> Items { get; } = [];

    public WorkflowResponse? SelectedWorkflow
    {
        get => _selectedWorkflow;
        set
        {
            if (SetProperty(ref _selectedWorkflow, value))
            {
                OnPropertyChanged(nameof(CanDecide));
            }
        }
    }

    public string Reason
    {
        get => _reason;
        set => SetProperty(ref _reason, value ?? string.Empty);
    }
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanDecide));
            }
        }
    }

    public bool CanDecide => SelectedWorkflow is not null && !IsBusy;

    public async Task LoadAsync(CancellationToken cancellationToken = default) =>
        await ExecuteAsync(async () =>
        {
            var workflows = await _client.ListInboxAsync(cancellationToken);
            Items.Clear();
            foreach (var workflow in workflows)
            {
                Items.Add(workflow);
            }

            SelectedWorkflow = Items.FirstOrDefault();
            SetStatus("WorkflowLoaded", Items.Count);
        });

    public Task ApproveAsync(CancellationToken cancellationToken = default) =>
        DecideAsync("Approve", null, cancellationToken);

    public Task ReturnAsync(CancellationToken cancellationToken = default) =>
        DecideWithRequiredReasonAsync("Return", "return", cancellationToken);

    public Task RejectAsync(CancellationToken cancellationToken = default) =>
        DecideWithRequiredReasonAsync("Reject", "reject", cancellationToken);

    private async Task DecideAsync(
        string decision,
        string? reason,
        CancellationToken cancellationToken)
    {
        var selected = SelectedWorkflow
            ?? throw new InvalidOperationException(T("WorkflowSelectBeforeDecision"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.DecideAsync(
                selected.Id,
                new DecideWorkflowRequest(
                    decision,
                    selected.PayloadVersion,
                    selected.PayloadHash,
                    selected.RowVersion,
                    reason),
                cancellationToken);

            SetStatus("WorkflowDecisionRecorded", decision, updated.SubjectType, updated.SubjectId);
            Reason = string.Empty;
            await ReloadAfterDecisionAsync(updated.Id, cancellationToken);
        });
    }

    private async Task DecideWithRequiredReasonAsync(
        string decision,
        string action,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Reason))
        {
            SetStatus("WorkflowReasonRequired", action);
            return;
        }

        await DecideAsync(decision, Reason.Trim(), cancellationToken);
    }

    private async Task ReloadAfterDecisionAsync(
        long completedWorkflowId,
        CancellationToken cancellationToken)
    {
        var workflows = await _client.ListInboxAsync(cancellationToken);
        Items.Clear();
        foreach (var workflow in workflows)
        {
            Items.Add(workflow);
        }

        SelectedWorkflow = Items.FirstOrDefault(
            workflow => workflow.Id != completedWorkflowId) ?? Items.FirstOrDefault();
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
        catch (WorkflowApiException exception)
        {
            SetStatus("WorkflowServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("WorkflowOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
