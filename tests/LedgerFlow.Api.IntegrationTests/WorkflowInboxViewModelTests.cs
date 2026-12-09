using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class WorkflowInboxViewModelTests
{
    [Fact]
    public async Task InboxLoadsAndApprovalUsesExactPayloadBinding()
    {
        var client = new RecordingWorkflowApiClient
        {
            Inbox =
            [
                Workflow(10, "Submitted")
            ]
        };
        var viewModel = new WorkflowInboxViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Single(viewModel.Items);
        Assert.Equal(10, viewModel.SelectedWorkflow?.Id);

        await viewModel.ApproveAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(client.LastDecision);
        Assert.Equal("Approve", client.LastDecision!.Decision);
        Assert.Equal(7, client.LastDecision.PayloadVersion);
        Assert.Equal(PayloadHash, client.LastDecision.PayloadHash);
        Assert.Equal(Convert.ToBase64String(BitConverter.GetBytes(1L)), client.LastDecision.RowVersion);
    }

    [Fact]
    public async Task ReturnRequiresReasonBeforeCallingServer()
    {
        var client = new RecordingWorkflowApiClient
        {
            Inbox = [Workflow(11, "Submitted")]
        };
        var viewModel = new WorkflowInboxViewModel(client);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        await viewModel.ReturnAsync(TestContext.Current.CancellationToken);

        Assert.Null(client.LastDecision);
        Assert.Contains("reason", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    private const string PayloadHash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static WorkflowResponse Workflow(long id, string state) =>
        new(
            id,
            "manual-journal",
            "ManualJournal",
            500,
            state,
            125.000m,
            10,
            7,
            PayloadHash,
            1,
            true,
            [
                new WorkflowStepResponse(
                    1,
                    "Workflow.Approve.Supervisor",
                    null,
                    null,
                    null,
                    null,
                    null)
            ],
            Convert.ToBase64String(BitConverter.GetBytes(1L)));

    private sealed class RecordingWorkflowApiClient : IWorkflowApiClient
    {
        public IReadOnlyList<WorkflowResponse> Inbox { get; init; } = [];
        public DecideWorkflowRequest? LastDecision { get; private set; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<IReadOnlyList<WorkflowResponse>> ListInboxAsync(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Inbox);
        }

        public Task<WorkflowResponse> DecideAsync(
            long workflowId,
            DecideWorkflowRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastDecision = request;
            return Task.FromResult(
                Workflow(workflowId, "Approved") with
                {
                    PayloadVersion = request.PayloadVersion,
                    PayloadHash = request.PayloadHash,
                    RowVersion = request.RowVersion
                });
        }
    }
}
