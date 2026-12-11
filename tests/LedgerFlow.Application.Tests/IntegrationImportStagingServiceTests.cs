using System.Text.Json;
using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Application.Tests;

public sealed class IntegrationImportStagingServiceTests
{
    [Fact]
    public async Task StagesValidRowsRejectsMalformedRowsAndSuppressesInRunDuplicates()
    {
        var document = new IntegrationTabularDocument(
            ["External Id", "Amount", "Description"],
            [
                new IntegrationTabularRow(2, ["INV-1", "10.500", "first"]),
                new IntegrationTabularRow(3, ["INV-1", "11.000", "duplicate"]),
                new IntegrationTabularRow(4, ["INV-2", "", "missing amount"]),
                new IntegrationTabularRow(5, ["INV-3", "30.000", "third"])
            ]);
        var store = new RecordingStore();
        var service = CreateService(
            store,
            new StaticReader(
                IntegrationTabularReadResult.Success(document)));
        var request = Request(
            "imports.csv",
            "text/csv",
            [1, 2, 3, 4]);

        var result = await service.StageAsync(
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationImportStageStatus.PartiallyStaged,
            result.Status);
        Assert.Equal(4, result.TotalRows);
        Assert.Equal(2, result.StagedRows);
        Assert.Equal(1, result.DuplicateRows);
        Assert.Equal(1, result.RejectedRows);
        Assert.Collection(
            store.InboxWrites,
            _ => { },
            _ => { });
        var audit = Assert.Single(store.Audits);
        Assert.Equal("IMPORT_PARTIAL", audit.EventType);

        var rejected = Assert.Single(
            result.Rows,
            row => row.Status == IntegrationImportRowStatus.Rejected);
        Assert.Equal(
            IntegrationImportFailureCodes.RequiredValueMissing,
            rejected.FailureCode);

        var duplicate = Assert.Single(
            result.Rows,
            row => row.Status == IntegrationImportRowStatus.Duplicate);
        Assert.NotNull(duplicate.SourceRowIdentitySha256);

        using var payload = JsonDocument.Parse(
            store.InboxWrites[0].Payload);
        var root = payload.RootElement;
        Assert.Equal(
            "BANK_IMPORT",
            root.GetProperty("ProfileKey").GetString());
        Assert.Equal(
            "INV-1",
            root.GetProperty("Fields")
                .GetProperty("ExternalId")
                .GetString());
        Assert.False(
            root.GetProperty("Fields")
                .TryGetProperty("Description", out _));
        Assert.Equal(
            result.SourceDocumentHashSha256,
            root.GetProperty("SourceDocumentHashSha256")
                .GetString());
    }

    [Fact]
    public async Task PersistentDuplicateIsReportedWithoutCreatingNewInboxState()
    {
        var document = new IntegrationTabularDocument(
            ["External Id", "Amount"],
            [new IntegrationTabularRow(2, ["INV-100", "5.000"])]);
        var store = new RecordingStore
        {
            NextInboxWriteStatus = IntegrationStateWriteStatus.Duplicate,
            NextInboxId = 77
        };
        var service = CreateService(
            store,
            new StaticReader(
                IntegrationTabularReadResult.Success(document)));

        var result = await service.StageAsync(
            Request(
                "imports.csv",
                "text/csv",
                [8, 9, 10]),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationImportStageStatus.Duplicate,
            result.Status);
        Assert.Equal(0, result.StagedRows);
        Assert.Equal(1, result.DuplicateRows);
        Assert.Equal(77, result.Rows[0].InboxMessageId);
        Assert.Equal("IMPORT_DUPLICATE", store.Audits[0].EventType);
    }

    [Fact]
    public async Task ReaderFailureRejectsDocumentWithoutInboxMutation()
    {
        var store = new RecordingStore();
        var service = CreateService(
            store,
            new StaticReader(
                IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.MalformedCsv)));

        var result = await service.StageAsync(
            Request(
                "bad.csv",
                "text/csv",
                [1, 2]),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationImportStageStatus.Rejected,
            result.Status);
        Assert.Equal(
            IntegrationImportFailureCodes.MalformedCsv,
            result.FailureCode);
        Assert.Empty(store.InboxWrites);
        Assert.Single(store.Audits);
        Assert.Equal(
            "IMPORT_DOCUMENT_REJECTED",
            store.Audits[0].EventType);
    }

    [Fact]
    public async Task MissingRequiredHeaderFailsClosedBeforeRowProcessing()
    {
        var document = new IntegrationTabularDocument(
            ["External Id"],
            [new IntegrationTabularRow(2, ["INV-200"])]);
        var store = new RecordingStore();
        var service = CreateService(
            store,
            new StaticReader(
                IntegrationTabularReadResult.Success(document)));

        var result = await service.StageAsync(
            Request(
                "missing.csv",
                "text/csv",
                [1]),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationImportFailureCodes.RequiredHeaderMissing,
            result.FailureCode);
        Assert.Empty(store.InboxWrites);
    }

    [Fact]
    public void MappingProfileRejectsCredentialLikeTargetsAndAmbiguousDefinitions()
    {
        Assert.Throws<ArgumentException>(
            () => new IntegrationImportMappingProfile(
                "BAD_PROFILE",
                new IntegrationContractVersion(1, 0),
                [
                    new IntegrationImportColumnMapping(
                        "Api Token",
                        "ApiToken",
                        required: true)
                ],
                ["Api Token"]));

        Assert.Throws<ArgumentException>(
            () => new IntegrationImportMappingProfile(
                "DUP_PROFILE",
                new IntegrationContractVersion(1, 0),
                [
                    new IntegrationImportColumnMapping(
                        "External Id",
                        "ExternalId",
                        required: true),
                    new IntegrationImportColumnMapping(
                        "external id",
                        "SecondId",
                        required: true)
                ],
                ["External Id"]));
    }

    [Fact]
    public void ReaderRegistryFailsClosedOnAmbiguousReaderSelection()
    {
        var request = new IntegrationTabularReadRequest(
            "sample.csv",
            "text/csv",
            null);
        var registry = new IntegrationTabularReaderRegistry(
            [
                new StaticReader(
                    IntegrationTabularReadResult.Failure("ONE")),
                new StaticReader(
                    IntegrationTabularReadResult.Failure("TWO"))
            ]);

        Assert.Throws<InvalidOperationException>(
            () => registry.Resolve(request));
    }

    private static IntegrationImportStagingService CreateService(
        RecordingStore store,
        IIntegrationTabularReader reader) =>
        new(
            store,
            new IntegrationTabularReaderRegistry([reader]),
            TimeProvider.System,
            IntegrationImportReadLimits.SafeDefault);

    private static IntegrationImportStageRequest Request(
        string fileName,
        string contentType,
        byte[] content) =>
        new(
            7,
            "BANK.API",
            Guid.Parse("7b8893f0-c6bd-4c98-b84d-ded35bceaf54"),
            fileName,
            contentType,
            Profile(),
            content);

    private static IntegrationImportMappingProfile Profile() =>
        new(
            "BANK_IMPORT",
            new IntegrationContractVersion(1, 0),
            [
                new IntegrationImportColumnMapping(
                    "External Id",
                    "ExternalId",
                    required: true),
                new IntegrationImportColumnMapping(
                    "Amount",
                    "AmountText",
                    required: true)
            ],
            ["External Id"],
            rejectUnmappedColumns: false);

    private sealed class StaticReader(
        IntegrationTabularReadResult result)
        : IIntegrationTabularReader
    {
        public bool CanRead(
            IntegrationTabularReadRequest request) =>
            true;

        public IntegrationTabularReadResult Read(
            ReadOnlyMemory<byte> content,
            IntegrationTabularReadRequest request,
            IntegrationImportReadLimits limits,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
    }

    private sealed class RecordingStore : IIntegrationStateStore
    {
        private long idSequence = 10;

        public List<IntegrationInboxWrite> InboxWrites { get; } = [];

        public List<IntegrationAuditWrite> Audits { get; } = [];

        public IntegrationStateWriteStatus NextInboxWriteStatus { get; set; } =
            IntegrationStateWriteStatus.Recorded;

        public long? NextInboxId { get; set; }

        public Task<IntegrationStateWriteResult> TryAddInboxAsync(
            IntegrationInboxWrite message,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            InboxWrites.Add(message);
            var id = NextInboxId ?? ++idSequence;
            return Task.FromResult(
                new IntegrationStateWriteResult(
                    NextInboxWriteStatus,
                    id));
        }

        public Task<long> AppendAuditAsync(
            IntegrationAuditWrite record,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Audits.Add(record);
            return Task.FromResult(++idSequence);
        }

        public Task<IntegrationStateWriteResult> TryEnqueueOutboxAsync(
            IntegrationOutboxWrite message,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationStateWriteResult> TryAppendAttemptAsync(
            IntegrationDeliveryAttemptWrite attempt,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationOutboxStartResult> TryStartOutboxAttemptAsync(
            long companyId,
            long outboxMessageId,
            DateTime startedAtUtc,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationOutboxCompletionStatus> CompleteOutboxAttemptAsync(
            IntegrationOutboxCompletion completion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
            long companyId,
            long outboxMessageId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
