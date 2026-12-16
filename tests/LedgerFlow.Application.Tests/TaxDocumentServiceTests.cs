using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Tests;

public sealed class TaxDocumentServiceTests
{
    private static readonly TaxDocumentActor Actor = new(10, 20, Guid.Parse("8b2b7d4a-0d1f-4c3e-9e43-5a1b8d6c0001"), new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task ValidCommandIsDelegatedToTheStore()
    {
        var store = new RecordingStore();
        var service = new TaxDocumentService(store);

        var result = await service.PostAsync(Actor, Command(), CancellationToken.None);

        Assert.Equal(TaxDocumentOperationStatus.Success, result.Status);
        Assert.Equal(1, store.Calls);
        Assert.Equal("TX-2026-000001", result.Value!.JournalNo);
    }

    [Fact]
    public async Task InvalidCommandIsRejectedBeforeReachingTheStore()
    {
        var store = new RecordingStore();
        var service = new TaxDocumentService(store);
        var command = Command() with
        {
            CommandId = Guid.Empty,
            Direction = (TaxFlowDirection)9,
            TaxPointDate = new DateOnly(2026, 9, 2),
            CounterpartyAccountId = 0,
            CounterpartyPartyId = 0,
            ReferenceNo = new string('R', TaxDocumentService.MaximumReferenceLength + 1),
            Description = " ",
            Lines =
            [
                new TaxDocumentLineCommand(1, 0, 0, 0m, null),
                new TaxDocumentLineCommand(1, 5, 6, 10.000m, null)
            ]
        };

        var result = await service.PostAsync(Actor, command, CancellationToken.None);

        Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(0, store.Calls);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("CommandId", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("supported values", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("must not follow the posting date", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("counterparty account", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("counterparty Party", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("reference must not exceed", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("description is required", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("line numbers must be unique", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.LineNo == 1 && issue.Message.Contains("amount must be greater than zero", StringComparison.Ordinal));
        Assert.All(result.Issues, issue => Assert.Equal(TaxDocumentIssueCodes.ValidationFailed, issue.Code));
    }

    [Fact]
    public void MissingDatesAndEmptyLinesAreRejected()
    {
        var issues = TaxDocumentService.Validate(Command() with
        {
            DocumentDate = default,
            Lines = []
        });

        Assert.Contains(issues, issue => issue.Message.Contains("dates are required", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Message.Contains("between 1 and", StringComparison.Ordinal));
    }

    [Fact]
    public void PostHashIsDeterministicLineOrderIndependentAndMaterialSensitive()
    {
        var first = Command();
        var reordered = first with
        {
            CommandId = Guid.NewGuid(),
            Lines = [.. first.Lines.Reverse()]
        };
        var changedAmount = first with
        {
            Lines = [first.Lines[0] with { Amount = 100.001m }, first.Lines[1]]
        };
        var changedKind = first with
        {
            AdjustmentKind = TaxAdjustmentKind.Credit,
            OriginalTaxPointDate = new DateOnly(2026, 8, 1)
        };

        var firstHash = TaxDocumentCommandHash.ForPost(first);

        Assert.Equal(32, firstHash.Length);
        Assert.Equal(firstHash, TaxDocumentCommandHash.ForPost(reordered));
        Assert.False(firstHash.SequenceEqual(TaxDocumentCommandHash.ForPost(changedAmount)));
        Assert.False(firstHash.SequenceEqual(TaxDocumentCommandHash.ForPost(changedKind)));
    }

    [Fact]
    public async Task ValidReversalIsDelegatedAndInvalidReversalIsRejectedBeforeTheStore()
    {
        var store = new RecordingStore();
        var service = new TaxDocumentService(store);
        var valid = new ReverseTaxDocumentCommand(
            Guid.Parse("8b2b7d4a-0d1f-4c3e-9e43-5a1b8d6c0201"),
            new DateOnly(2026, 9, 5),
            " Duplicate invoice ");

        var reversed = await service.ReverseAsync(Actor, 44, valid, CancellationToken.None);

        Assert.Equal(TaxDocumentOperationStatus.Success, reversed.Status);
        Assert.Equal(1, store.ReversalCalls);
        Assert.Equal(44, reversed.Value!.OriginalJournalEntryId);

        var invalid = await service.ReverseAsync(
            Actor,
            0,
            new ReverseTaxDocumentCommand(Guid.Empty, default, " "),
            CancellationToken.None);

        Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(1, store.ReversalCalls);
        Assert.Contains(invalid.Issues, issue => issue.Message.Contains("CommandId", StringComparison.Ordinal));
        Assert.Contains(invalid.Issues, issue => issue.Message.Contains("Journal identity", StringComparison.Ordinal));
        Assert.Contains(invalid.Issues, issue => issue.Message.Contains("posting date is required", StringComparison.Ordinal));
        Assert.Contains(invalid.Issues, issue => issue.Code == TaxDocumentIssueCodes.ReversalReasonRequired);

        var tooLong = TaxDocumentService.ValidateReversal(
            44,
            valid with { Reason = new string('R', TaxDocumentService.MaximumReversalReasonLength + 1) });
        Assert.Contains(tooLong, issue => issue.Message.Contains("must not exceed", StringComparison.Ordinal));
        Assert.Empty(TaxDocumentService.ValidateReversal(
            44,
            valid with { Reason = new string('R', TaxDocumentService.MaximumReversalReasonLength) }));
    }

    [Fact]
    public void ReversalHashIsTrimInsensitiveAndMaterialSensitive()
    {
        var command = new ReverseTaxDocumentCommand(
            Guid.Parse("8b2b7d4a-0d1f-4c3e-9e43-5a1b8d6c0301"),
            new DateOnly(2026, 9, 5),
            "Duplicate invoice");

        var hash = TaxDocumentCommandHash.ForReversal(44, command);

        Assert.Equal(32, hash.Length);
        Assert.Equal(hash, TaxDocumentCommandHash.ForReversal(44, command with { CommandId = Guid.NewGuid(), Reason = " Duplicate invoice " }));
        Assert.False(hash.SequenceEqual(TaxDocumentCommandHash.ForReversal(45, command)));
        Assert.False(hash.SequenceEqual(TaxDocumentCommandHash.ForReversal(44, command with { PostingDate = new DateOnly(2026, 9, 6) })));
        Assert.False(hash.SequenceEqual(TaxDocumentCommandHash.ForReversal(44, command with { Reason = "Other reason" })));
    }

    private static PostTaxDocumentCommand Command() =>
        new(
            Guid.Parse("8b2b7d4a-0d1f-4c3e-9e43-5a1b8d6c0101"),
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            TaxPricingBasis.Exclusive,
            new DateOnly(2026, 9, 1),
            new DateOnly(2026, 9, 1),
            new DateOnly(2026, 9, 1),
            null,
            100,
            7,
            "INV-1001",
            "Taxable supply",
            [
                new TaxDocumentLineCommand(1, 200, 30, 100.000m, "Consulting"),
                new TaxDocumentLineCommand(2, 201, 31, 40.000m, null)
            ]);

    private sealed class RecordingStore : ITaxDocumentStore
    {
        public int Calls { get; private set; }

        public int ReversalCalls { get; private set; }

        public Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
            TaxDocumentActor actor,
            long journalEntryId,
            ReverseTaxDocumentCommand command,
            CancellationToken cancellationToken)
        {
            ReversalCalls++;
            return Task.FromResult(new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.Success,
                new TaxDocumentReversalOutcomeSnapshot(
                    journalEntryId,
                    "TX-2026-000001",
                    journalEntryId + 1,
                    "RX-2026-000001",
                    command.PostingDate,
                    156.000m,
                    156.000m,
                    2,
                    command.Reason.Trim(),
                    actor.UserId,
                    actor.OccurredAtUtc),
                []));
        }

        public Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
            TaxDocumentActor actor,
            PostTaxDocumentCommand command,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.Success,
                new TaxDocumentPostOutcomeSnapshot(
                    1,
                    "TX-2026-000001",
                    command.PostingDate,
                    156.000m,
                    156.000m,
                    140.000m,
                    16.000m,
                    156.000m,
                    2,
                    actor.UserId,
                    actor.OccurredAtUtc),
                []));
        }
    }
}
