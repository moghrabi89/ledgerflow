using LedgerFlow.Application.Sales;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Application.Tests.Sales;

public sealed class DeferredRevenueServiceTests
{
    private static readonly SalesActor Actor = new(
        CompanyId: 10,
        UserId: 20,
        CorrelationId: Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00001"),
        OccurredAtUtc: new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task CreateContractBuildsExactZeroDriftScheduleAndPersistsViaStore()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);
        var command = ValidCreateCommand() with
        {
            TotalAmount = 100.000m,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 3, 31),
            RecognitionMethod = DeferredRevenueRecognitionMethod.StraightLineMonthly,
            CurrencyScale = 3
        };

        var result = await service.CreateContractAsync(Actor, command, CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.Equal(DeferredRevenueContractStatus.Active, result.Value.Status);
        Assert.Equal(0m, result.Value.RecognizedAmount);
        Assert.Equal(100.000m, result.Value.UnrecognizedAmount);
        Assert.Equal(3, result.Value.Lines.Count);
        Assert.Equal([33.333m, 33.333m, 33.334m], result.Value.Lines.Select(line => line.Amount).ToArray());
        Assert.Equal(100.000m, result.Value.Lines.Sum(line => line.Amount));
        Assert.All(result.Value.Lines, line => Assert.Equal(DeferredRevenueScheduleLineStatus.Scheduled, line.Status));
    }

    [Fact]
    public async Task RecognizeLineUpdatesPeriodStatusAndCompletesContractOnFinalLine()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);

        var created = await service.CreateContractAsync(
            Actor,
            ValidCreateCommand() with
            {
                TotalAmount = 60.000m,
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 2, 28)
            },
            CancellationToken.None);
        Assert.Equal(DeferredRevenueOperationStatus.Success, created.Status);
        var contract = created.Value!;
        Assert.Equal(2, contract.Lines.Count);

        var firstRecognition = await service.RecognizeLineAsync(
            Actor,
            new RecognizeDeferredRevenueLineCommand(
                Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00101"),
                contract.Id,
                contract.Lines[0].Id),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.Success, firstRecognition.Status);
        Assert.Equal(DeferredRevenueContractStatus.Active, firstRecognition.Value!.Status);
        Assert.Equal(30.000m, firstRecognition.Value.RecognizedAmount);
        Assert.Equal(30.000m, firstRecognition.Value.UnrecognizedAmount);
        Assert.Equal(DeferredRevenueScheduleLineStatus.Recognized, firstRecognition.Value.Lines[0].Status);
        Assert.NotNull(firstRecognition.Value.Lines[0].JournalEntryId);
        Assert.Equal(Actor.UserId, firstRecognition.Value.Lines[0].RecognizedByUserId);
        Assert.NotNull(firstRecognition.Value.Lines[0].RecognizedAtUtc);
        Assert.Equal(DeferredRevenueScheduleLineStatus.Scheduled, firstRecognition.Value.Lines[1].Status);

        var finalRecognition = await service.RecognizeLineAsync(
            Actor,
            new RecognizeDeferredRevenueLineCommand(
                Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00102"),
                contract.Id,
                contract.Lines[1].Id),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.Success, finalRecognition.Status);
        Assert.Equal(DeferredRevenueContractStatus.Completed, finalRecognition.Value!.Status);
        Assert.Equal(60.000m, finalRecognition.Value.RecognizedAmount);
        Assert.Equal(0m, finalRecognition.Value.UnrecognizedAmount);
        Assert.All(
            finalRecognition.Value.Lines,
            line => Assert.Equal(DeferredRevenueScheduleLineStatus.Recognized, line.Status));
    }

    [Fact]
    public async Task CancelContractCancelsRemainingScheduledLinesAndPreservesRecognizedLines()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);

        var created = await service.CreateContractAsync(
            Actor,
            ValidCreateCommand() with
            {
                TotalAmount = 90.000m,
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 3, 31)
            },
            CancellationToken.None);
        var contract = created.Value!;

        var recognized = await service.RecognizeLineAsync(
            Actor,
            new RecognizeDeferredRevenueLineCommand(
                Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00201"),
                contract.Id,
                contract.Lines[0].Id),
            CancellationToken.None);
        Assert.Equal(DeferredRevenueOperationStatus.Success, recognized.Status);

        var cancelled = await service.CancelContractAsync(
            Actor,
            new CancelDeferredRevenueContractCommand(contract.Id, "Customer terminated subscription early."),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.Success, cancelled.Status);
        Assert.Equal(DeferredRevenueContractStatus.Cancelled, cancelled.Value!.Status);
        Assert.Equal(30.000m, cancelled.Value.RecognizedAmount);
        Assert.Equal(60.000m, cancelled.Value.UnrecognizedAmount);
        Assert.Equal(Actor.UserId, cancelled.Value.CancelledByUserId);
        Assert.NotNull(cancelled.Value.CancelledAtUtc);
        Assert.Equal(DeferredRevenueScheduleLineStatus.Recognized, cancelled.Value.Lines[0].Status);
        Assert.Equal(DeferredRevenueScheduleLineStatus.Cancelled, cancelled.Value.Lines[1].Status);
        Assert.Equal(DeferredRevenueScheduleLineStatus.Cancelled, cancelled.Value.Lines[2].Status);
    }

    [Fact]
    public async Task CancelContractFailsClosedWhenFullyRecognizedOrAlreadyCompleted()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);

        var created = await service.CreateContractAsync(
            Actor,
            ValidCreateCommand() with
            {
                TotalAmount = 50.000m,
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 1, 31)
            },
            CancellationToken.None);
        var contract = created.Value!;

        var recognized = await service.RecognizeLineAsync(
            Actor,
            new RecognizeDeferredRevenueLineCommand(
                Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00301"),
                contract.Id,
                contract.Lines[0].Id),
            CancellationToken.None);
        Assert.Equal(DeferredRevenueContractStatus.Completed, recognized.Value!.Status);

        var cancelResult = await service.CancelContractAsync(
            Actor,
            new CancelDeferredRevenueContractCommand(contract.Id, "Too late to cancel"),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.LifecycleConflict, cancelResult.Status);
        Assert.Equal(0, store.CancelCalls);
    }

    [Fact]
    public async Task CreateContractRejectsInvalidInputsAndScheduleErrorsBeforeReachingStore()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);

        var invalidCommand = new CreateDeferredRevenueContractCommand(
            CommandId: Guid.Empty,
            ContractNo: "   ",
            CustomerPartyId: 0,
            CustomerDocumentId: 0,
            DeferredRevenueAccountId: 2001,
            RevenueAccountId: 2001,
            RecognitionMethod: DeferredRevenueRecognitionMethod.MilestoneManual,
            StartDate: new DateOnly(2026, 3, 1),
            EndDate: new DateOnly(2026, 2, 1),
            TotalAmount: -10m,
            Milestones: [],
            Notes: new string('a', DeferredRevenueService.MaximumNotesLength + 1));

        var result = await service.CreateContractAsync(Actor, invalidCommand, CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(0, store.CreateCalls);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("CommandId", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("Contract number", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("customer Party", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("distinct", StringComparison.Ordinal));
        Assert.Contains(result.Issues, issue => issue.Message.Contains("Notes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecognizeAndCancelRejectInvalidIdentifiersAndRowVersionsBeforeReachingStore()
    {
        var store = new InMemoryDeferredRevenueStore();
        var service = new DeferredRevenueService(store);

        var recognizeResult = await service.RecognizeLineAsync(
            Actor,
            new RecognizeDeferredRevenueLineCommand(
                CommandId: Guid.Empty,
                ContractId: 0,
                LineId: 0,
                ExpectedRowVersion: [1, 2, 3]),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.ValidationFailed, recognizeResult.Status);
        Assert.Equal(0, store.RecognizeCalls);

        var cancelResult = await service.CancelContractAsync(
            Actor,
            new CancelDeferredRevenueContractCommand(
                ContractId: 0,
                Reason: new string('x', DeferredRevenueService.MaximumNotesLength + 1),
                ExpectedRowVersion: [1, 2]),
            CancellationToken.None);

        Assert.Equal(DeferredRevenueOperationStatus.ValidationFailed, cancelResult.Status);
        Assert.Equal(0, store.CancelCalls);
    }

    private static CreateDeferredRevenueContractCommand ValidCreateCommand() =>
        new(
            CommandId: Guid.Parse("7d3a6a1e-8c11-44b3-9d0c-5c11c9e00010"),
            ContractNo: "DRC-2026-0001",
            CustomerPartyId: 101,
            CustomerDocumentId: 501,
            DeferredRevenueAccountId: 2100,
            RevenueAccountId: 4100,
            RecognitionMethod: DeferredRevenueRecognitionMethod.StraightLineMonthly,
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 3, 31),
            TotalAmount: 90.000m,
            Milestones: null,
            Notes: "Annual SaaS contract liability schedule");

    private sealed class InMemoryDeferredRevenueStore : IDeferredRevenueStore
    {
        private readonly Dictionary<long, DeferredRevenueContractDetail> _contracts = [];
        private long _nextContractId = 1;
        private long _nextLineId = 1;
        private long _nextJournalId = 1000;

        public int CreateCalls { get; private set; }
        public int RecognizeCalls { get; private set; }
        public int CancelCalls { get; private set; }

        public Task<IReadOnlyList<DeferredRevenueContractDetail>> ListContractsAsync(
            long companyId,
            long? customerPartyId,
            DeferredRevenueContractStatus? status,
            CancellationToken cancellationToken)
        {
            IEnumerable<DeferredRevenueContractDetail> query = _contracts.Values;
            if (customerPartyId is { } partyId)
            {
                query = query.Where(item => item.CustomerPartyId == partyId);
            }

            if (status is { } contractStatus)
            {
                query = query.Where(item => item.Status == contractStatus);
            }

            return Task.FromResult<IReadOnlyList<DeferredRevenueContractDetail>>(query.ToArray());
        }

        public Task<DeferredRevenueContractDetail?> GetContractAsync(
            long companyId,
            long contractId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_contracts.GetValueOrDefault(contractId));

        public Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CreateContractAsync(
            SalesActor actor,
            CreateDeferredRevenueContractCommand command,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            var milestones = command.Milestones?
                .Select(static item => (item.RecognitionDate, item.Amount))
                .ToArray();
            var allocations = DeferredRevenueScheduleEngine.BuildSchedule(
                new DeferredRevenueScheduleRequest(
                    command.TotalAmount,
                    command.StartDate,
                    command.EndDate,
                    command.RecognitionMethod,
                    command.CurrencyScale,
                    milestones));

            var contractId = _nextContractId++;
            var lines = allocations
                .Select(allocation => new DeferredRevenueScheduleLineDetail(
                    Id: _nextLineId++,
                    DeferredRevenueContractId: contractId,
                    SequenceNo: allocation.SequenceNo,
                    PeriodStartDate: allocation.PeriodStartDate,
                    PeriodEndDate: allocation.PeriodEndDate,
                    RecognitionDate: allocation.RecognitionDate,
                    Amount: allocation.Amount,
                    Status: DeferredRevenueScheduleLineStatus.Scheduled,
                    JournalEntryId: null,
                    ReversalJournalEntryId: null,
                    RecognizedByUserId: null,
                    RecognizedAtUtc: null,
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]))
                .ToArray();

            var detail = new DeferredRevenueContractDetail(
                Id: contractId,
                ContractNo: command.ContractNo.Trim(),
                CustomerPartyId: command.CustomerPartyId,
                CustomerDocumentId: command.CustomerDocumentId,
                DeferredRevenueAccountId: command.DeferredRevenueAccountId,
                RevenueAccountId: command.RevenueAccountId,
                RecognitionMethod: command.RecognitionMethod,
                StartDate: command.StartDate,
                EndDate: command.EndDate,
                TotalAmount: command.TotalAmount,
                RecognizedAmount: 0m,
                Status: DeferredRevenueContractStatus.Active,
                CommandId: command.CommandId,
                Notes: command.Notes,
                CreatedByUserId: actor.UserId,
                CreatedAtUtc: new DateTimeOffset(DateTime.SpecifyKind(actor.OccurredAtUtc, DateTimeKind.Utc)),
                CancelledByUserId: null,
                CancelledAtUtc: null,
                Lines: lines,
                RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

            _contracts[contractId] = detail;
            return Task.FromResult(new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.Success,
                detail,
                []));
        }

        public Task<DeferredRevenueResult<DeferredRevenueContractDetail>> RecognizeLineAsync(
            SalesActor actor,
            RecognizeDeferredRevenueLineCommand command,
            CancellationToken cancellationToken)
        {
            RecognizeCalls++;
            if (!_contracts.TryGetValue(command.ContractId, out var contract))
            {
                return Task.FromResult(new DeferredRevenueResult<DeferredRevenueContractDetail>(
                    DeferredRevenueOperationStatus.NotFound,
                    null,
                    [new DeferredRevenueIssue(DeferredRevenueIssueCodes.ResourceNotFound, "Not found.")]));
            }

            var target = contract.Lines.SingleOrDefault(line => line.Id == command.LineId);
            if (target is null)
            {
                return Task.FromResult(new DeferredRevenueResult<DeferredRevenueContractDetail>(
                    DeferredRevenueOperationStatus.NotFound,
                    null,
                    [new DeferredRevenueIssue(DeferredRevenueIssueCodes.ResourceNotFound, "Line not found.")]));
            }

            var journalId = _nextJournalId++;
            var recognizedAt = new DateTimeOffset(DateTime.SpecifyKind(actor.OccurredAtUtc, DateTimeKind.Utc));
            var updatedLines = contract.Lines
                .Select(line => line.Id == target.Id
                    ? line with
                    {
                        Status = DeferredRevenueScheduleLineStatus.Recognized,
                        JournalEntryId = journalId,
                        RecognizedByUserId = actor.UserId,
                        RecognizedAtUtc = recognizedAt
                    }
                    : line)
                .ToArray();

            var recognizedAmount = contract.RecognizedAmount + target.Amount;
            var status = recognizedAmount == contract.TotalAmount
                ? DeferredRevenueContractStatus.Completed
                : contract.Status;

            var updated = contract with
            {
                RecognizedAmount = recognizedAmount,
                Status = status,
                Lines = updatedLines
            };
            _contracts[contract.Id] = updated;

            return Task.FromResult(new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.Success,
                updated,
                []));
        }

        public Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CancelContractAsync(
            SalesActor actor,
            CancelDeferredRevenueContractCommand command,
            CancellationToken cancellationToken)
        {
            CancelCalls++;
            var contract = _contracts[command.ContractId];
            var cancelledAt = new DateTimeOffset(DateTime.SpecifyKind(actor.OccurredAtUtc, DateTimeKind.Utc));
            var updatedLines = contract.Lines
                .Select(line => line.Status == DeferredRevenueScheduleLineStatus.Scheduled
                    ? line with { Status = DeferredRevenueScheduleLineStatus.Cancelled }
                    : line)
                .ToArray();

            var updated = contract with
            {
                Status = DeferredRevenueContractStatus.Cancelled,
                CancelledByUserId = actor.UserId,
                CancelledAtUtc = cancelledAt,
                Lines = updatedLines
            };
            _contracts[contract.Id] = updated;

            return Task.FromResult(new DeferredRevenueResult<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.Success,
                updated,
                []));
        }
    }
}
