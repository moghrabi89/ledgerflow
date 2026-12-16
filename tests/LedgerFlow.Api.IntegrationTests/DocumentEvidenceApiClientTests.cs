using System.Net;
using System.Net.Http.Json;
using System.Text;
using LedgerFlow.Contracts.Documents;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DocumentEvidenceApiClientTests
{
    [Fact]
    public async Task UploadUsesExactBusinessIdentityMinimalPolicyStrengtheningAndCallerHash()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test", UriKind.Absolute)
        };
        var client = new DocumentEvidenceApiClient(httpClient);

        var bytes = Encoding.UTF8.GetBytes("desktop-evidence");
        await using var stream = new MemoryStream(bytes, writable: false);

        var result = await client.UploadAsync(
            new DocumentEvidenceUploadRequest(
                "Voucher",
                91,
                "SupportingEvidence",
                "receipt.pdf",
                "application/pdf",
                bytes.LongLength,
                stream,
                new string('A', 64)),
            TestContext.Current.CancellationToken);

        Assert.Equal(91, result.RecordId);
        Assert.NotNull(handler.LastRequestUri);
        var uri = handler.LastRequestUri!.ToString();
        Assert.Contains("recordType=Voucher", uri, StringComparison.Ordinal);
        Assert.Contains("recordId=91", uri, StringComparison.Ordinal);
        Assert.Contains("requestedClassification=0", uri, StringComparison.Ordinal);
        Assert.Contains("requestedRetentionDays=1", uri, StringComparison.Ordinal);
        Assert.Equal(new string('A', 64), handler.LastExpectedHash);
        Assert.Equal(bytes, handler.LastBody);
        Assert.Equal("application/pdf", handler.LastContentType);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        public string? LastExpectedHash { get; private set; }

        public byte[]? LastBody { get; private set; }

        public string? LastContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastExpectedHash = request.Headers
                .GetValues("X-Content-SHA256")
                .Single();
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            LastContentType = request.Content?.Headers.ContentType?.MediaType;

            var version = new DocumentEvidenceVersionResponse(
                1,
                1,
                "receipt.pdf",
                "application/pdf",
                LastBody?.LongLength ?? 0,
                new string('A', 64),
                "test-scanner",
                "test-signatures",
                new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 10, 0, 1, 0, DateTimeKind.Utc));
            var evidence = new DocumentEvidenceResponse(
                501,
                "Voucher",
                91,
                "SupportingEvidence",
                3,
                new DateOnly(2033, 12, 8),
                1,
                version,
                Convert.ToBase64String(BitConverter.GetBytes(1L)));

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(evidence)
            };
        }
    }
}
