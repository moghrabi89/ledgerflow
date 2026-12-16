using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AuditViewerViewModelTests
{
    [Fact]
    public async Task LoadAndNextAppendReadOnlyAuditPages()
    {
        var client = new RecordingAuditViewerApiClient();
        var viewModel = new AuditViewerViewModel(client)
        {
            EventTypeFilter = "PERIOD_LOCKED"
        };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, viewModel.Events.Count);
        Assert.True(viewModel.HasNextPage);
        Assert.Equal("PERIOD_LOCKED", client.Queries[0].EventType);

        await viewModel.LoadNextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, viewModel.Events.Count);
        Assert.False(viewModel.HasNextPage);
        Assert.Equal(20, client.Queries[1].BeforeId);
    }

    [Fact]
    public async Task InvalidUserFilterDoesNotCallServer()
    {
        var client = new RecordingAuditViewerApiClient();
        var viewModel = new AuditViewerViewModel(client)
        {
            UserIdFilter = "-4"
        };

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Empty(client.Queries);
        Assert.Contains("positive", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerFailureIsRepresentedAsUiStatus()
    {
        var client = new RecordingAuditViewerApiClient { Fail = true };
        var viewModel = new AuditViewerViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private sealed class RecordingAuditViewerApiClient : IAuditViewerApiClient
    {
        public List<AuditViewerQuery> Queries { get; } = [];

        public bool Fail { get; init; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<AuditEventPageResponse> QueryAsync(
            AuditViewerQuery query,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Queries.Add(query);

            if (Fail)
            {
                throw new AuditViewerApiException(HttpStatusCode.Forbidden, "{}");
            }

            return Task.FromResult(query.BeforeId is null
                ? new AuditEventPageResponse(
                    [
                        Event(21, "PERIOD_REOPENED"),
                        Event(20, "PERIOD_LOCKED")
                    ],
                    20)
                : new AuditEventPageResponse(
                    [Event(19, "USER_CREATED")],
                    null));
        }

        private static AuditEventResponse Event(long id, string eventType) =>
            new(
                id,
                13,
                eventType,
                "AccountingPeriod",
                20,
                null,
                new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc),
                "TEST-PC",
                Guid.NewGuid(),
                "Evidence",
                "{}",
                "{}");
    }
}
