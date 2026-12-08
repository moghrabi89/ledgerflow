using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FinancialApiFuzzTests :
    IClassFixture<JournalTestWebApplicationFactory>,
    IClassFixture<VoucherTestWebApplicationFactory>
{
    private readonly JournalTestWebApplicationFactory _journalFactory;
    private readonly VoucherTestWebApplicationFactory _voucherFactory;

    public FinancialApiFuzzTests(
        JournalTestWebApplicationFactory journalFactory,
        VoucherTestWebApplicationFactory voucherFactory)
    {
        _journalFactory = journalFactory;
        _voucherFactory = voucherFactory;
    }

    [Fact]
    public async Task MalformedJournalPayloadsFailClosedWithoutServerErrors()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            _journalFactory,
            "accountant1",
            "Correct-Horse-2026!",
            "JOURNAL-FUZZ",
            cancellationToken);

        foreach (var payload in MalformedJournalPayloads())
        {
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(
                "/api/v1/journals",
                content,
                cancellationToken);

            Assert.InRange((int)response.StatusCode, 400, 499);
        }

        using var unsupported = new StringContent("not-json", Encoding.UTF8, "text/plain");
        using var unsupportedResponse = await client.PostAsync(
            "/api/v1/journals",
            unsupported,
            cancellationToken);
        Assert.InRange((int)unsupportedResponse.StatusCode, 400, 499);
    }

    [Fact]
    public async Task MalformedVoucherPayloadsFailClosedWithoutServerErrors()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            _voucherFactory,
            "accountant1",
            "Correct-Horse-2026!",
            "VOUCHER-FUZZ",
            cancellationToken);

        foreach (var route in new[] { "/api/v1/receipts", "/api/v1/payments" })
        {
            foreach (var payload in MalformedVoucherPayloads())
            {
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(route, content, cancellationToken);

                Assert.InRange((int)response.StatusCode, 400, 499);
            }
        }
    }

    private static async Task<HttpClient> AuthenticatedClientAsync(
        SecurityTestWebApplicationFactory factory,
        string username,
        string password,
        string deviceName,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, deviceName),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private static IReadOnlyList<string> MalformedJournalPayloads() =>
    [
        "",
        "null",
        "{}",
        "[]",
        "{",
        """{"journalType":17}""",
        """{"journalType":"General","documentDate":"not-a-date","postingDate":"2026-12-08","description":"x","lines":[]}""",
        """{"journalType":"General","documentDate":"2026-12-08","postingDate":"2026-12-08","description":{"nested":true},"lines":[]}""",
        """{"journalType":"General","documentDate":"2026-12-08","postingDate":"2026-12-08","description":"x","lines":"not-an-array"}""",
        """{"journalType":"General","documentDate":"2026-12-08","postingDate":"2026-12-08","description":"x","lines":[{"lineNo":1,"accountId":110,"debit":"NaN","credit":0}]}"""
    ];

    private static IReadOnlyList<string> MalformedVoucherPayloads() =>
    [
        "",
        "null",
        "{}",
        "[]",
        "{",
        """{"voucherDate":"bad-date"}""",
        """{"voucherDate":"2026-12-08","postingDate":"2026-12-08","cashBankAccountId":"cash","paymentMethod":"BankTransfer","description":"x","lines":[]}""",
        """{"voucherDate":"2026-12-08","postingDate":"2026-12-08","cashBankAccountId":110,"paymentMethod":{"nested":true},"description":"x","lines":[]}""",
        """{"voucherDate":"2026-12-08","postingDate":"2026-12-08","cashBankAccountId":110,"paymentMethod":"BankTransfer","description":"x","lines":"not-an-array"}""",
        """{"voucherDate":"2026-12-08","postingDate":"2026-12-08","cashBankAccountId":110,"paymentMethod":"BankTransfer","description":"x","lines":[{"lineNo":1,"accountId":120,"amount":"NaN"}]}"""
    ];
}
