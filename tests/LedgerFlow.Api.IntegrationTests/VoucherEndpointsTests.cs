using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class VoucherEndpointsTests : IClassFixture<VoucherTestWebApplicationFactory>
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly VoucherTestWebApplicationFactory _factory;

    public VoucherEndpointsTests(VoucherTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ReceiptDraftCreateUpdateConcurrencyAndDiscardFollowContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/receipts",
            DraftRequest(500.000m),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt draft response was empty.");

        Assert.Equal("Receipt", created.VoucherType);
        Assert.Equal("Draft", created.Status);
        Assert.Null(created.VoucherNo);
        Assert.Null(created.JournalEntryId);
        Assert.Equal(500.000m, created.Amount);
        Assert.Single(created.Lines);

        var replacement = new ReplaceVoucherDraftRequest(
            created.VoucherDate,
            created.PostingDate,
            created.CashBankAccountId,
            created.PrimaryPartyId,
            created.CounterpartyName,
            "TRX-UPDATED",
            "BankTransfer",
            "Updated customer receipt",
            [
                new VoucherLineRequest(
                    1,
                    120,
                    500,
                    700.000m,
                    "Updated settlement",
                    null)
            ],
            created.RowVersion);

        using var updateResponse = await client.PutAsJsonAsync(
            $"/api/v1/vouchers/{created.Id}",
            replacement,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = await updateResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Updated Receipt draft response was empty.");
        Assert.Equal(700.000m, updated.Amount);
        Assert.NotEqual(created.RowVersion, updated.RowVersion);

        using var staleResponse = await client.PutAsJsonAsync(
            $"/api/v1/vouchers/{created.Id}",
            replacement,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);
        Assert.Contains(
            "CONCURRENCY_CONFLICT",
            await staleResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var discardResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{created.Id}/discard",
            new VoucherDraftDiscardRequest(updated.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, discardResponse.StatusCode);
    }

    [Fact]
    public async Task ReceiptPostingIsIdempotentAndRecoverableByCommandId()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var draft = await CreateDraftAsync(client, 500.000m, cancellationToken);
        var commandId = Guid.Parse("7237049f-5df4-49b6-8bc0-44f8926f2221");
        var request = new PostVoucherRequest(commandId, draft.RowVersion);

        using var firstResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt post response was empty.");

        Assert.StartsWith("RV-2026-", first.VoucherNo, StringComparison.Ordinal);
        Assert.Equal(first.VoucherNo, first.JournalNo);
        Assert.Equal("Posted", first.Status);
        Assert.Equal(500.000m, first.Amount);

        using var retryResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt retry response was empty.");
        Assert.Equal(first, retry);

        using var outcomeResponse = await client.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt command outcome was empty.");
        Assert.Equal("PostReceiptVoucher", outcome.CommandType);
        Assert.Equal("Voucher", outcome.TargetEntityType);
        Assert.Equal(draft.Id, outcome.TargetEntityId);

        var recovered = outcome.Result.Deserialize<VoucherPostResponse>(WebJsonOptions);
        Assert.Equal(first, recovered);

        using var mismatchResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            request with { RowVersion = first.RowVersion },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
        Assert.Contains(
            "COMMAND_ID_REUSE_MISMATCH",
            await mismatchResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReceiptDraftRejectsNonCashAccountAndArLineWithoutParty()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var badCash = await client.PostAsJsonAsync(
            "/api/v1/receipts",
            DraftRequest(500.000m) with { CashBankAccountId = 120 },
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, badCash.StatusCode);
        Assert.Contains(
            "CASH_BANK_ACCOUNT_INVALID",
            await badCash.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        var missingParty = DraftRequest(500.000m) with
        {
            PrimaryPartyId = null,
            Lines =
            [
                new VoucherLineRequest(
                    1,
                    120,
                    null,
                    500.000m,
                    "Missing AR Party",
                    null)
            ]
        };

        using var badParty = await client.PostAsJsonAsync(
            "/api/v1/receipts",
            missingParty,
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, badParty.StatusCode);
        Assert.Contains(
            "ACCOUNT_PARTY_REQUIRED",
            await badParty.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReceiptReversalIsIdempotentRecoverableAndPermissioned()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var accountant = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var draft = await CreateDraftAsync(accountant, 500.000m, cancellationToken);
        using var postResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            new PostVoucherRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);
        var posted = await postResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt post response was empty.");

        using var drafter = await AuthenticatedClientAsync(
            "receipt-drafter",
            "Secondary-2026!",
            cancellationToken);
        using var forbidden = await drafter.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            new ReverseVoucherRequest(
                Guid.NewGuid(),
                new DateOnly(2026, 12, 7),
                "Customer receipt correction",
                posted.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var commandId = Guid.Parse("98241eea-cf13-4f78-bf98-b4f40dac10d0");
        var request = new ReverseVoucherRequest(
            commandId,
            new DateOnly(2026, 12, 7),
            "Customer receipt correction",
            posted.RowVersion);

        using var firstResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<VoucherReversalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt reversal response was empty.");

        Assert.Equal("Reversed", first.Status);
        Assert.Equal(posted.VoucherNo, first.VoucherNo);
        Assert.Equal(posted.JournalEntryId, first.OriginalJournalEntryId);
        Assert.StartsWith("RX-2026-", first.ReversalJournalNo, StringComparison.Ordinal);
        Assert.Equal(500.000m, first.TotalDebit);
        Assert.Equal(500.000m, first.TotalCredit);

        using var retryResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<VoucherReversalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt reversal retry response was empty.");
        Assert.Equal(first, retry);

        using var outcomeResponse = await accountant.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Receipt reversal command outcome was empty.");
        Assert.Equal("ReverseReceiptVoucher", outcome.CommandType);
        Assert.Equal("Voucher", outcome.TargetEntityType);
        Assert.Equal(draft.Id, outcome.TargetEntityId);
        Assert.Equal(first, outcome.Result.Deserialize<VoucherReversalResponse>(WebJsonOptions));

        using var mismatchResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request with { Reason = "Different reversal material" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
        Assert.Contains(
            "COMMAND_ID_REUSE_MISMATCH",
            await mismatchResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PaymentDraftLifecyclePostingAndCommandRecoveryFollowContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var createResponse = await client.PostAsJsonAsync(
            "/api/v1/payments",
            PaymentDraftRequest(125.000m),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment draft response was empty.");

        Assert.Equal("Payment", created.VoucherType);
        Assert.Equal("Draft", created.Status);
        Assert.Null(created.VoucherNo);
        Assert.Equal(125.000m, created.Amount);

        using var receiptOnly = await AuthenticatedClientAsync(
            "receipt-drafter",
            "Secondary-2026!",
            cancellationToken);
        using var crossTypeUpdate = await receiptOnly.PutAsJsonAsync(
            $"/api/v1/vouchers/{created.Id}",
            new ReplaceVoucherDraftRequest(
                created.VoucherDate,
                created.PostingDate,
                created.CashBankAccountId,
                created.PrimaryPartyId,
                created.CounterpartyName,
                created.ReferenceNo,
                created.PaymentMethod,
                created.Description,
                created.Lines.Select(line => new VoucherLineRequest(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo)).ToArray(),
                created.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, crossTypeUpdate.StatusCode);

        var replacement = new ReplaceVoucherDraftRequest(
            created.VoucherDate,
            created.PostingDate,
            created.CashBankAccountId,
            created.PrimaryPartyId,
            created.CounterpartyName,
            "PAY-UPDATED",
            "BankTransfer",
            "Updated customer refund payment",
            [
                new VoucherLineRequest(
                    1,
                    120,
                    500,
                    150.000m,
                    "Customer refund",
                    null)
            ],
            created.RowVersion);

        using var updateResponse = await client.PutAsJsonAsync(
            $"/api/v1/vouchers/{created.Id}",
            replacement,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Updated Payment draft response was empty.");
        Assert.Equal(150.000m, updated.Amount);
        Assert.NotEqual(created.RowVersion, updated.RowVersion);

        var commandId = Guid.Parse("dbf7d250-8d78-48b0-88d7-f1ee708c87b2");
        var request = new PostVoucherRequest(commandId, updated.RowVersion);
        using var firstResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{updated.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment post response was empty.");

        Assert.StartsWith("PV-2026-", first.VoucherNo, StringComparison.Ordinal);
        Assert.Equal(first.VoucherNo, first.JournalNo);
        Assert.Equal("Posted", first.Status);
        Assert.Equal(150.000m, first.Amount);

        using var retryResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{updated.Id}/post",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment retry response was empty.");
        Assert.Equal(first, retry);

        using var outcomeResponse = await client.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment command outcome was empty.");
        Assert.Equal("PostPaymentVoucher", outcome.CommandType);
        Assert.Equal("Voucher", outcome.TargetEntityType);
        Assert.Equal(updated.Id, outcome.TargetEntityId);
        Assert.Equal(first, outcome.Result.Deserialize<VoucherPostResponse>(WebJsonOptions));

        using var discardCreateResponse = await client.PostAsJsonAsync(
            "/api/v1/payments",
            PaymentDraftRequest(25.000m),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, discardCreateResponse.StatusCode);
        var discardDraft = await discardCreateResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment discard draft response was empty.");

        using var discardResponse = await client.PostAsJsonAsync(
            $"/api/v1/vouchers/{discardDraft.Id}/discard",
            new VoucherDraftDiscardRequest(discardDraft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, discardResponse.StatusCode);
    }

    [Fact]
    public async Task PaymentReversalIsIdempotentRecoverableAndUsesPaymentCommandType()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var accountant = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var createResponse = await accountant.PostAsJsonAsync(
            "/api/v1/payments",
            PaymentDraftRequest(225.000m),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var draft = await createResponse.Content.ReadFromJsonAsync<VoucherResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment draft response was empty.");

        using var postResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            new PostVoucherRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);
        var posted = await postResponse.Content.ReadFromJsonAsync<VoucherPostResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment post response was empty.");

        var commandId = Guid.Parse("1e0988a4-6d6f-45ab-9361-3188a6235444");
        var request = new ReverseVoucherRequest(
            commandId,
            new DateOnly(2026, 12, 7),
            "Supplier payment correction",
            posted.RowVersion);

        using var firstResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<VoucherReversalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment reversal response was empty.");

        Assert.Equal("Reversed", first.Status);
        Assert.Equal(posted.VoucherNo, first.VoucherNo);
        Assert.Equal(posted.JournalEntryId, first.OriginalJournalEntryId);
        Assert.StartsWith("RX-2026-", first.ReversalJournalNo, StringComparison.Ordinal);
        Assert.Equal(225.000m, first.TotalDebit);
        Assert.Equal(225.000m, first.TotalCredit);

        using var retryResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        var retry = await retryResponse.Content.ReadFromJsonAsync<VoucherReversalResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment reversal retry response was empty.");
        Assert.Equal(first, retry);

        using var outcomeResponse = await accountant.GetAsync(
            $"/api/v1/commands/{commandId}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, outcomeResponse.StatusCode);
        var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Payment reversal command outcome was empty.");
        Assert.Equal("ReversePaymentVoucher", outcome.CommandType);
        Assert.Equal("Voucher", outcome.TargetEntityType);
        Assert.Equal(draft.Id, outcome.TargetEntityId);
        Assert.Equal(first, outcome.Result.Deserialize<VoucherReversalResponse>(WebJsonOptions));

        using var mismatchResponse = await accountant.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/reverse",
            request with { Reason = "Different payment reversal material" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
        Assert.Contains(
            "COMMAND_ID_REUSE_MISMATCH",
            await mismatchResponse.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReceiptPermissionsAndBatchBoundaryAreEnforced()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        using var forbiddenCreate = await limited.PostAsJsonAsync(
            "/api/v1/receipts",
            DraftRequest(100.000m),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreate.StatusCode);

        using var drafter = await AuthenticatedClientAsync(
            "receipt-drafter",
            "Secondary-2026!",
            cancellationToken);
        var draft = await CreateDraftAsync(drafter, 100.000m, cancellationToken);
        using var forbiddenPost = await drafter.PostAsJsonAsync(
            $"/api/v1/vouchers/{draft.Id}/post",
            new PostVoucherRequest(Guid.NewGuid(), draft.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPost.StatusCode);

        using var accountant = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        using var openApi = await accountant.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();

        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/receipts", out var receipts));
        Assert.True(receipts.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/vouchers/{id}", out var voucher));
        Assert.True(voucher.TryGetProperty("put", out _));
        Assert.False(voucher.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/vouchers/{id}/discard", out var discard));
        Assert.True(discard.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/vouchers/{id}/post", out var post));
        Assert.True(post.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/vouchers/{id}/reverse", out var reverse));
        Assert.True(reverse.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/payments", out var payments));
        Assert.True(payments.TryGetProperty("post", out _));
    }

    private static async Task<VoucherResponse> CreateDraftAsync(
        HttpClient client,
        decimal amount,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/receipts",
            DraftRequest(amount),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<VoucherResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Receipt draft response was empty.");
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "RECEIPT-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static CreateReceiptDraftRequest DraftRequest(decimal amount) =>
        new(
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            110,
            500,
            "Al Noor Trading",
            "TRX-88421",
            "BankTransfer",
            "Customer receipt",
            [
                new VoucherLineRequest(
                    1,
                    120,
                    500,
                    amount,
                    "Settlement against customer balance",
                    null)
            ]);

    private static CreatePaymentDraftRequest PaymentDraftRequest(decimal amount) =>
        new(
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            110,
            null,
            "Customer refund",
            "PAY-88421",
            "BankTransfer",
            "Customer refund payment",
            [
                new VoucherLineRequest(
                    1,
                    120,
                    500,
                    amount,
                    "Customer refund",
                    null)
            ]);
}
