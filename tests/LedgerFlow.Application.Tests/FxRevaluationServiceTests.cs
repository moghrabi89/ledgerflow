using LedgerFlow.Application.Currencies;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Application.Tests;

public sealed class FxRevaluationServiceTests
{
    [Fact]
    public void PostHashIsDeterministicOrderIndependentAndMaterialSensitive()
    {
        var first = Command(
            Guid.Parse("e3fe603b-e2a2-41e8-932b-37b388797001"),
            [
                Exposure(20, 25.00m, 17.500m),
                Exposure(10, 75.00m, 52.500m)
            ]);
        var reordered = first with
        {
            CommandId = Guid.Parse("e3fe603b-e2a2-41e8-932b-37b388797002"),
            Exposures =
            [
                Exposure(10, 75.00m, 52.500m),
                Exposure(20, 25.00m, 17.500m)
            ]
        };
        var changed = first with
        {
            CommandId = Guid.Parse("e3fe603b-e2a2-41e8-932b-37b388797003"),
            Quote = first.Quote with { Rate = 0.721m }
        };

        var firstHash = FxRevaluationCommandHash.ForPost(first);
        var reorderedHash = FxRevaluationCommandHash.ForPost(reordered);
        var changedHash = FxRevaluationCommandHash.ForPost(changed);

        Assert.Equal(firstHash, reorderedHash);
        Assert.False(firstHash.SequenceEqual(changedHash));
    }

    [Fact]
    public void ReversalHashNormalizesReasonWhitespaceButPreservesRowVersionAndDate()
    {
        var rowVersion = Convert.FromHexString("0102030405060708");

        var first = FxRevaluationCommandHash.ForReversal(
            42,
            rowVersion,
            new DateOnly(2027, 1, 1),
            " Period-end reversal ");
        var normalized = FxRevaluationCommandHash.ForReversal(
            42,
            rowVersion,
            new DateOnly(2027, 1, 1),
            "Period-end reversal");
        var changed = FxRevaluationCommandHash.ForReversal(
            42,
            Convert.FromHexString("0102030405060709"),
            new DateOnly(2027, 1, 1),
            "Period-end reversal");

        Assert.Equal(first, normalized);
        Assert.False(first.SequenceEqual(changed));
    }

    [Fact]
    public async Task ServiceRejectsMismatchedPeriodEndDatesBeforeStore()
    {
        var store = new RecordingStore();
        var service = new FxRevaluationService(store);
        var command = Command(
            Guid.Parse("352c144a-f42b-459b-8cb0-136a5b756001"),
            [Exposure(10, 100.00m, 70.000m)]) with
        {
            PostingDate = new DateOnly(2027, 1, 1)
        };

        var result = await service.PostAsync(
            new FxRevaluationActor(
                1,
                2,
                Guid.Parse("d71845a0-2be8-42da-b51d-399def584871"),
                DateTime.UtcNow),
            command,
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.ValidationFailed, result.Status);
        Assert.False(store.PostCalled);
        Assert.Contains(
            result.Issues,
            issue => issue.Message.Contains("must post on its revaluation date", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReversalRequiresSqlServerRowVersionBeforeStore()
    {
        var store = new RecordingStore();
        var service = new FxRevaluationService(store);

        var result = await service.ReverseAsync(
            new FxRevaluationActor(
                1,
                2,
                Guid.Parse("6adf46fe-39fd-4cc3-86e3-b06d2bbc0d0c"),
                DateTime.UtcNow),
            10,
            new ReverseFxRevaluationCommand(
                Guid.Parse("202c2d2c-3ad7-4a25-a646-6e0243dc3ddc"),
                new DateOnly(2027, 1, 1),
                "Reverse",
                [1, 2, 3]),
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.ValidationFailed, result.Status);
        Assert.False(store.ReverseCalled);
        Assert.Contains(
            result.Issues,
            issue => issue.Message.Contains("8-byte", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ValidPostForwardsCanonicalCommandToStore()
    {
        var store = new SuccessfulStore();
        var service = new FxRevaluationService(store);
        var actor = new FxRevaluationActor(
            1,
            2,
            Guid.Parse("a65a4b68-d20f-47ce-87be-f548bc9c0191"),
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc));
        var command = Command(
            Guid.Parse("d70ee780-1dba-4a87-a23f-aa71983a5101"),
            [Exposure(10, 100.00m, 70.000m)]);

        var result = await service.PostAsync(
            actor,
            command,
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.Success, result.Status);
        Assert.True(store.PostCalled);
        Assert.Same(actor, store.LastActor);
        Assert.Same(command, store.LastPostCommand);
        Assert.Equal(42, result.Value!.RunId);
    }

    [Fact]
    public async Task ValidReversalForwardsNormalizedBoundaryToStore()
    {
        var store = new SuccessfulStore();
        var service = new FxRevaluationService(store);
        var actor = new FxRevaluationActor(
            1,
            2,
            Guid.Parse("cf4facdf-0f52-4fb5-ad92-d92f2717121f"),
            new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc));
        var command = new ReverseFxRevaluationCommand(
            Guid.Parse("83f59199-97a0-40fb-8583-12236af8db28"),
            new DateOnly(2027, 1, 1),
            "Reverse period-end FX",
            Convert.FromHexString("0102030405060708"));

        var result = await service.ReverseAsync(
            actor,
            42,
            command,
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.Success, result.Status);
        Assert.True(store.ReverseCalled);
        Assert.Equal(42, store.LastRunId);
        Assert.Same(command, store.LastReverseCommand);
        Assert.Equal(FxRevaluationRunStatus.Reversed, result.Value!.Status);
    }

    [Fact]
    public async Task PostValidationAggregatesInvalidIdentityAccountRateAndExposureMaterial()
    {
        var store = new RecordingStore();
        var service = new FxRevaluationService(store);
        var invalid = Command(Guid.Empty, [Exposure(10, 100.00m, 70.000m)]) with
        {
            RunKey = " ",
            PostingDate = new DateOnly(2026, 12, 30),
            Quote = new ExchangeRateQuote(
                "USD",
                "JOD",
                0m,
                new DateOnly(2027, 1, 1),
                " ",
                null),
            ExchangeRateRecordId = 0,
            UnrealizedGainAccountId = 4100,
            UnrealizedLossAccountId = 4100,
            Exposures = []
        };

        var result = await service.PostAsync(
            new FxRevaluationActor(1, 2, Guid.NewGuid(), DateTime.UtcNow),
            invalid,
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.ValidationFailed, result.Status);
        Assert.False(store.PostCalled);
        Assert.True(result.Issues.Count >= 7);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("CommandId", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("RunKey", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("Distinct", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("ExchangeRateRecordId", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("open FX exposure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("greater than zero", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("provenance", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReversalValidationAggregatesInvalidRunCommandDateRowVersionAndReason()
    {
        var store = new RecordingStore();
        var service = new FxRevaluationService(store);

        var result = await service.ReverseAsync(
            new FxRevaluationActor(1, 2, Guid.NewGuid(), DateTime.UtcNow),
            0,
            new ReverseFxRevaluationCommand(
                Guid.Empty,
                default,
                " ",
                []),
            TestContext.Current.CancellationToken);

        Assert.Equal(FxRevaluationOperationStatus.ValidationFailed, result.Status);
        Assert.False(store.ReverseCalled);
        Assert.Equal(5, result.Issues.Count);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("run identity", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("CommandId", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("posting date", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("8-byte", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("reason", StringComparison.OrdinalIgnoreCase));
    }

    private static PostFxRevaluationCommand Command(
        Guid commandId,
        IReadOnlyList<FxRevaluationExposureCommand> exposures) =>
        new(
            commandId,
            "FY2026-USD-AR",
            new DateOnly(2026, 12, 31),
            new DateOnly(2026, 12, 31),
            new ExchangeRateQuote(
                "USD",
                "JOD",
                0.720m,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                "CBJ-2026-12-31"),
            null,
            4100,
            6100,
            exposures);

    private static FxRevaluationExposureCommand Exposure(
        long sourceId,
        decimal transactionAmount,
        decimal carryingAmount) =>
        new(
            sourceId,
            FxExposureKind.Receivable,
            new CurrencyAmount("USD", transactionAmount),
            new CurrencyAmount("JOD", carryingAmount));

    private sealed class SuccessfulStore : IFxRevaluationStore
    {
        public bool PostCalled { get; private set; }
        public bool ReverseCalled { get; private set; }
        public FxRevaluationActor? LastActor { get; private set; }
        public PostFxRevaluationCommand? LastPostCommand { get; private set; }
        public ReverseFxRevaluationCommand? LastReverseCommand { get; private set; }
        public long LastRunId { get; private set; }

        public Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
            FxRevaluationActor actor,
            PostFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            PostCalled = true;
            LastActor = actor;
            LastPostCommand = command;
            return Task.FromResult(
                new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                    FxRevaluationOperationStatus.Success,
                    new FxRevaluationPostOutcomeSnapshot(
                        42,
                        command.RunKey,
                        FxRevaluationRunStatus.Posted,
                        100,
                        "FXR-2026-000001",
                        command.PostingDate,
                        2.000m,
                        2.000m,
                        actor.UserId,
                        actor.OccurredAtUtc,
                        Convert.FromHexString("0102030405060708")),
                    []));
        }

        public Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
            FxRevaluationActor actor,
            long runId,
            ReverseFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            ReverseCalled = true;
            LastActor = actor;
            LastRunId = runId;
            LastReverseCommand = command;
            return Task.FromResult(
                new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
                    FxRevaluationOperationStatus.Success,
                    new FxRevaluationReversalOutcomeSnapshot(
                        runId,
                        "FY2026-USD-AR",
                        FxRevaluationRunStatus.Reversed,
                        100,
                        101,
                        "RX-2027-000001",
                        command.PostingDate,
                        2.000m,
                        2.000m,
                        command.Reason,
                        actor.UserId,
                        actor.OccurredAtUtc,
                        Convert.FromHexString("1112131415161718")),
                    []));
        }
    }

    private sealed class RecordingStore : IFxRevaluationStore
    {
        public bool PostCalled { get; private set; }
        public bool ReverseCalled { get; private set; }

        public Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
            FxRevaluationActor actor,
            PostFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            PostCalled = true;
            throw new InvalidOperationException("Store should not have been called.");
        }

        public Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
            FxRevaluationActor actor,
            long runId,
            ReverseFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            ReverseCalled = true;
            throw new InvalidOperationException("Store should not have been called.");
        }
    }
}
