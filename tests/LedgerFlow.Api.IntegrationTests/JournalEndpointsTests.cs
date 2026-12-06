using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class JournalEndpointsTests : IClassFixture<JournalTestWebApplicationFactory>
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly JournalTestWebApplicationFactory _factory;

    public JournalEndpointsTests(JournalTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DraftLifecycleAndPostingFollowJournalContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/journals",
            BalancedDraft("Original draft"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<JournalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal create response was empty.");
        Assert.Null(created.JournalNo);
        Assert.Equal("Draft", created.Status);
        Assert.Equal(100.000m, created.TotalDebit);
        Assert.Equal(100.000m, created.TotalCredit);
        Assert.Equal(2, created.Lines.Count);

        var loaded = await client.GetFromJsonAsync<JournalResponse>(
            $"/api/v1/journals/{created.Id}",
            cancellationToken);
        Assert.NotNull(loaded);
        Assert.Equal(created.RowVersion, loaded.RowVersion);

        var replaceRequest = new ReplaceJournalDraftRequest(
            "General",
            created.DocumentDate,
            created.PostingDate,
            "ADJ-1206",
            "Updated draft",
            BalancedLines(),
            created.RowVersion);

        using var replaceResponse = await client.PutAsJsonAsync(
            $"/api/v1/journals/{created.Id}",
            replaceRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, replaceResponse.StatusCode);

        var updated = await replaceResponse.Content.ReadFromJsonAsync<JournalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal replace response was empty.");
        Assert.NotEqual(created.RowVersion, updated.RowVersion);
        Assert.Equal("Updated draft", updated.Description);

        using var postResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{updated.Id}/post",
            new PostJournalRequest(
                Guid.NewGuid(),
                updated.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var posted = await postResponse.Content.ReadFromJsonAsync<JournalPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal post response was empty.");
        Assert.Equal(updated.Id, posted.JournalEntryId);
        Assert.StartsWith("JV-2026-", posted.JournalNo, StringComparison.Ordinal);
        Assert.Equal("Posted", posted.Status);
        Assert.Equal(100.000m, posted.TotalDebit);
        Assert.Equal(100.000m, posted.TotalCredit);
        Assert.NotEqual(updated.RowVersion, posted.RowVersion);

        var postedDetail = await client.GetFromJsonAsync<JournalResponse>(
            $"/api/v1/journals/{updated.Id}",
            cancellationToken);
        Assert.NotNull(postedDetail);
        Assert.Equal("Posted", postedDetail.Status);
        Assert.Equal(posted.JournalNo, postedDetail.JournalNo);
    }

    [Fact]
    public async Task SamePostingCommandRecoversOriginalOutcomeAndDifferentMaterialIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var draft = await CreateDraftAsync(client, "Idempotent post", cancellationToken);
        var commandId = Guid.Parse("77b12c43-3436-43f8-85fa-a00f38d5b703");
        var request = new PostJournalRequest(commandId, draft.RowVersion);

        using var firstResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<JournalPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("First Journal post response was empty.");

        using var retryResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<JournalPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal retry response was empty.");
        Assert.Equal(first, retry);

        using var outcomeResponse = await client.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Financial command outcome response was empty.");
        Assert.Equal("PostManualJournal", outcome.CommandType);
        Assert.Equal("Succeeded", outcome.Status);
        Assert.Equal(draft.Id, outcome.TargetEntityId);
        var recovered = outcome.Result.Deserialize<JournalPostResponse>(WebJsonOptions);
        Assert.Equal(first, recovered);

        using var mismatchResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            request with { RowVersion = first.RowVersion },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
        Assert.Contains(
            "COMMAND_ID_REUSE_MISMATCH",
            await mismatchResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReversalCreatesOppositeJournalPreservesOriginalAndRecoversOutcome()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var draft = await CreateDraftAsync(client, "Reverse API journal", cancellationToken);

        using var postResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            new PostJournalRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);
        var posted = await postResponse.Content.ReadFromJsonAsync<JournalPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal post response was empty.");

        var commandId = Guid.Parse("90a3c0b4-5a63-47fa-a89c-b0e556a28236");
        var request = new ReverseJournalRequest(
            commandId,
            new DateOnly(2026, 12, 6),
            "Correct classification");

        using var reverseResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, reverseResponse.StatusCode);
        var reversed = await reverseResponse.Content.ReadFromJsonAsync<JournalReversalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal reversal response was empty.");

        Assert.Equal(draft.Id, reversed.OriginalJournalEntryId);
        Assert.StartsWith("RX-2026-", reversed.JournalNo, StringComparison.Ordinal);
        Assert.Equal("Posted", reversed.Status);
        Assert.Equal("Correct classification", reversed.Reason);
        Assert.Equal(posted.TotalCredit, reversed.TotalDebit);
        Assert.Equal(posted.TotalDebit, reversed.TotalCredit);

        var originalAfter = await client.GetFromJsonAsync<JournalResponse>(
            $"/api/v1/journals/{draft.Id}",
            cancellationToken);
        Assert.NotNull(originalAfter);
        Assert.Equal(posted.JournalNo, originalAfter.JournalNo);
        Assert.Equal(posted.RowVersion, originalAfter.RowVersion);
        Assert.Equal("Posted", originalAfter.Status);

        var reversalDetail = await client.GetFromJsonAsync<JournalResponse>(
            $"/api/v1/journals/{reversed.ReversalJournalEntryId}",
            cancellationToken);
        Assert.NotNull(reversalDetail);
        Assert.Equal("Reversal", reversalDetail.JournalType);
        Assert.Equal("Posted", reversalDetail.Status);
        Assert.Equal(originalAfter.Lines.Count, reversalDetail.Lines.Count);
        for (var index = 0; index < originalAfter.Lines.Count; index++)
        {
            var originalLine = originalAfter.Lines[index];
            var reversalLine = reversalDetail.Lines[index];
            Assert.Equal(originalLine.LineNo, reversalLine.LineNo);
            Assert.Equal(originalLine.AccountId, reversalLine.AccountId);
            Assert.Equal(originalLine.PartyId, reversalLine.PartyId);
            Assert.Equal(originalLine.Credit, reversalLine.Debit);
            Assert.Equal(originalLine.Debit, reversalLine.Credit);
        }

        using var retryResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<JournalReversalResponse>(
            cancellationToken: cancellationToken);
        Assert.Equal(reversed, retry);

        using var outcomeResponse = await client.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var commandOutcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Reversal command outcome response was empty.");
        Assert.Equal("ReverseJournal", commandOutcome.CommandType);
        var recovered = commandOutcome.Result.Deserialize<JournalReversalResponse>(WebJsonOptions);
        Assert.Equal(reversed, recovered);

        using var secondResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/reverse",
            request with { CommandId = Guid.NewGuid() },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
        Assert.Contains(
            "JOURNAL_ALREADY_REVERSED",
            await secondResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var noReasonResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/reverse",
            new ReverseJournalRequest(Guid.NewGuid(), new DateOnly(2026, 12, 6), " "),
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, noReasonResponse.StatusCode);
        Assert.Contains(
            "REVERSAL_REASON_REQUIRED",
            await noReasonResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DraftMayBeUnbalancedButPostingReturnsStableProblemCode()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var correlationId = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", correlationId);

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/journals",
            new CreateJournalDraftRequest(
                "General",
                new DateOnly(2026, 12, 6),
                new DateOnly(2026, 12, 6),
                "UNBALANCED",
                "Temporarily unbalanced",
                [
                    new JournalLineRequest(
                        1,
                        110,
                        null,
                        100.000m,
                        0m,
                        null,
                        null),
                    new JournalLineRequest(
                        2,
                        120,
                        500,
                        0m,
                        80.000m,
                        null,
                        null)
                ]),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var draft = await createResponse.Content.ReadFromJsonAsync<JournalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal draft response was empty.");

        using var postResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            new PostJournalRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, postResponse.StatusCode);
        Assert.Equal("application/problem+json", postResponse.Content.Headers.ContentType?.MediaType);

        using var problem = JsonDocument.Parse(
            await postResponse.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(
            "JOURNAL_UNBALANCED",
            problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            correlationId,
            problem.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task StaleRowVersionAndPostedMutationReturnConflicts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var created = await CreateDraftAsync(client, "Concurrency draft", cancellationToken);

        var replacement = new ReplaceJournalDraftRequest(
            "General",
            created.DocumentDate,
            created.PostingDate,
            created.ReferenceNo,
            "First update",
            BalancedLines(),
            created.RowVersion);

        using var firstUpdateResponse = await client.PutAsJsonAsync(
            $"/api/v1/journals/{created.Id}",
            replacement,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstUpdateResponse.StatusCode);

        var current = await firstUpdateResponse.Content.ReadFromJsonAsync<JournalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal update response was empty.");

        using var staleResponse = await client.PutAsJsonAsync(
            $"/api/v1/journals/{created.Id}",
            replacement,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await staleResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var postResponse = await client.PostAsJsonAsync(
            $"/api/v1/journals/{current.Id}/post",
            new PostJournalRequest(Guid.NewGuid(), current.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var posted = await postResponse.Content.ReadFromJsonAsync<JournalPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Journal post response was empty.");

        using var postedMutation = await client.PutAsJsonAsync(
            $"/api/v1/journals/{current.Id}",
            replacement with { RowVersion = posted.RowVersion },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, postedMutation.StatusCode);
        Assert.Contains(
            "JOURNAL_ALREADY_POSTED",
            await postedMutation.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiscardRemovesOnlyDraftAndUsesRowVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var draft = await CreateDraftAsync(client, "Discard me", cancellationToken);

        using var badToken = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/discard",
            new JournalDraftDiscardRequest(
                Convert.ToBase64String(BitConverter.GetBytes(9999L))),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, badToken.StatusCode);

        using var discard = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/discard",
            new JournalDraftDiscardRequest(draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, discard.StatusCode);

        using var get = await client.GetAsync(
            $"/api/v1/journals/{draft.Id}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    [Fact]
    public async Task JournalPermissionsAreEnforcedServerSide()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using var accountant = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        var draft = await CreateDraftAsync(accountant, "Visible draft", cancellationToken);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var view = await limited.GetAsync(
            $"/api/v1/journals/{draft.Id}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);

        using var create = await limited.PostAsJsonAsync(
            "/api/v1/journals",
            BalancedDraft("Forbidden create"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Contains(
            "PERMISSION_DENIED",
            await create.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var post = await limited.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            new PostJournalRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);

        using var reverse = await limited.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/reverse",
            new ReverseJournalRequest(
                Guid.NewGuid(),
                new DateOnly(2026, 12, 6),
                "Forbidden reversal"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, reverse.StatusCode);
    }

    [Fact]
    public async Task InvalidRowVersionIsBadRequestAndOpenApiPublishesNoHardDelete()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var draft = await CreateDraftAsync(client, "Invalid token", cancellationToken);

        using var invalid = await client.PostAsJsonAsync(
            $"/api/v1/journals/{draft.Id}/post",
            new PostJournalRequest(Guid.NewGuid(), "not-base64"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains(
            "VALIDATION_FAILED",
            await invalid.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/journals", out var journalsPath));
        Assert.True(journalsPath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/journals/{id}", out var journalPath));
        Assert.True(journalPath.TryGetProperty("get", out _));
        Assert.True(journalPath.TryGetProperty("put", out _));
        Assert.False(journalPath.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/journals/{id}/discard", out var discardPath));
        Assert.True(discardPath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/journals/{id}/post", out var postPath));
        Assert.True(postPath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/journals/{id}/reverse", out var reversePath));
        Assert.True(reversePath.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/commands/{commandId}", out var commandPath));
        Assert.True(commandPath.TryGetProperty("get", out _));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "JOURNAL-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static async Task<JournalResponse> CreateDraftAsync(
        HttpClient client,
        string description,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/journals",
            BalancedDraft(description),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JournalResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Journal create response was empty.");
    }

    private static CreateJournalDraftRequest BalancedDraft(string description) =>
        new(
            "General",
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            "ADJ-1206",
            description,
            BalancedLines());

    private static IReadOnlyList<JournalLineRequest> BalancedLines() =>
    [
        new JournalLineRequest(
            1,
            110,
            null,
            100.000m,
            0m,
            "Cash debit",
            null),
        new JournalLineRequest(
            2,
            120,
            500,
            0m,
            100.000m,
            "Receivable credit",
            null)
    ];
}
