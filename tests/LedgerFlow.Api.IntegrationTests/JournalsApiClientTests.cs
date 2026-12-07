using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class JournalsApiClientTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task NetworkLossRecoversSucceededOutcomeWithoutSecondPosting()
    {
        var commandId = Guid.Parse("0ac5af3f-bbed-4886-99aa-48e9013a1b86");
        var request = new PostJournalRequest(commandId, Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                throw new HttpRequestException("Simulated response loss.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostManualJournal",
                    "Succeeded",
                    "JournalEntry",
                    expected.JournalEntryId,
                    JsonSerializer.SerializeToElement(
                        expected,
                        WebJsonOptions),
                    expected.PostedAtUtc))
            });
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.test") };
        var client = new JournalsApiClient(httpClient);

        var actual = await client.PostAsync(1001, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task TimeoutRecoversSucceededOutcomeWithoutSecondPosting()
    {
        var commandId = Guid.Parse("3cebc0db-921b-4b26-8cd8-7d8996e0064e");
        var request = new PostJournalRequest(commandId, Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                throw new TaskCanceledException("Simulated HTTP timeout after dispatch.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostManualJournal",
                    "Succeeded",
                    "JournalEntry",
                    expected.JournalEntryId,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.PostedAtUtc))
            });
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.test") };
        var client = new JournalsApiClient(httpClient);

        var actual = await client.PostAsync(1001, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task CallerCancellationDoesNotStartOutcomeRecovery()
    {
        var commandId = Guid.Parse("894c127f-67d7-487c-8393-02d1908d508f");
        var request = new PostJournalRequest(commandId, Convert.ToBase64String(BitConverter.GetBytes(7L)));
        using var cancellation = new CancellationTokenSource();
        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            Assert.Equal(1, call);
            Assert.Equal(HttpMethod.Post, message.Method);
            cancellation.Cancel();
            throw new OperationCanceledException(cancellationToken);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.test") };
        var client = new JournalsApiClient(httpClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PostAsync(1001, request, cancellation.Token));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task MissingOutcomeResubmitsExactSameCommandMaterialOnce()
    {
        var commandId = Guid.Parse("b5480f44-ee58-4469-bc00-b9985910bf2c");
        var request = new PostJournalRequest(commandId, Convert.ToBase64String(BitConverter.GetBytes(8L)));
        var expected = PostedResponse();
        string? firstBody = null;
        var handler = new ScriptedHandler(async (message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                firstBody = await message.Content!.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException("Simulated response loss before outcome visibility.");
            }

            if (call == 2)
            {
                Assert.Equal(HttpMethod.Get, message.Method);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Assert.Equal(HttpMethod.Post, message.Method);
            var retryBody = await message.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, retryBody);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.test") };
        var client = new JournalsApiClient(httpClient);

        var actual = await client.PostAsync(1001, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(3, handler.CallCount);
    }

    private static JournalPostResponse PostedResponse() =>
        new(
            1001,
            "JV-2026-000001",
            "Posted",
            new DateOnly(2026, 12, 6),
            100.000m,
            100.000m,
            new DateTime(2026, 12, 6, 18, 0, 0, DateTimeKind.Utc),
            Convert.ToBase64String(BitConverter.GetBytes(9L)));

    private sealed class ScriptedHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> script)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return script(request, CallCount, cancellationToken);
        }
    }
}
