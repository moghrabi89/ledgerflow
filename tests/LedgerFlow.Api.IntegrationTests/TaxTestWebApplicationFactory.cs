using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Taxes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class TaxTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestTaxDocumentStore DocumentStore { get; } = new();

    public TestTaxComplianceStore ComplianceStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ITaxDocumentStore>();
            services.AddSingleton<ITaxDocumentStore>(DocumentStore);
            services.RemoveAll<ITaxComplianceStore>();
            services.AddSingleton<ITaxComplianceStore>(ComplianceStore);
        });
    }
}

public sealed class TestTaxDocumentStore : ITaxDocumentStore
{
    public static readonly Guid ReplayedCommandId = Guid.Parse("6d0f6f61-3f2a-4c7e-8f1b-5a6c00000001");
    public static readonly Guid ActivationBlockedCommandId = Guid.Parse("6d0f6f61-3f2a-4c7e-8f1b-5a6c00000002");
    public static readonly Guid PeriodLockedCommandId = Guid.Parse("6d0f6f61-3f2a-4c7e-8f1b-5a6c00000003");
    public const long AlreadyReversedJournalId = 77;

    private readonly object _gate = new();
    private readonly List<PostTaxDocumentCommand> _posted = [];

    public IReadOnlyList<PostTaxDocumentCommand> Posted
    {
        get
        {
            lock (_gate)
            {
                return _posted.ToArray();
            }
        }
    }

    public Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        TaxDocumentActor actor,
        PostTaxDocumentCommand command,
        CancellationToken cancellationToken)
    {
        if (command.CommandId == ActivationBlockedCommandId)
        {
            return Task.FromResult(new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                [new TaxDocumentIssue(TaxDocumentIssueCodes.TaxActivationRequired, "Tax posting is not activated for the company.")]));
        }

        if (command.CommandId == PeriodLockedCommandId)
        {
            return Task.FromResult(new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.PeriodLocked,
                null,
                [new TaxDocumentIssue(TaxDocumentIssueCodes.TaxPeriodNotOpen, "The tax period of the posting date is closed or filed.")]));
        }

        lock (_gate)
        {
            _posted.Add(command);
        }

        var postedAt = command.CommandId == ReplayedCommandId
            ? actor.OccurredAtUtc.AddMinutes(-5)
            : actor.OccurredAtUtc;
        return Task.FromResult(new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            new TaxDocumentPostOutcomeSnapshot(
                41,
                "TX-2026-000001",
                command.PostingDate,
                127.600m,
                127.600m,
                110.000m,
                17.600m,
                127.600m,
                command.Lines.Count,
                actor.UserId,
                postedAt),
            []));
    }

    public Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        TaxDocumentActor actor,
        long journalEntryId,
        ReverseTaxDocumentCommand command,
        CancellationToken cancellationToken)
    {
        if (journalEntryId == AlreadyReversedJournalId)
        {
            return Task.FromResult(new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.LifecycleConflict,
                null,
                [new TaxDocumentIssue("JOURNAL_ALREADY_REVERSED", "The Journal already has a committed reversal.")]));
        }

        return Task.FromResult(new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            new TaxDocumentReversalOutcomeSnapshot(
                journalEntryId,
                "TX-2026-000001",
                journalEntryId + 1,
                "RX-2026-000001",
                command.PostingDate,
                127.600m,
                127.600m,
                2,
                command.Reason.Trim(),
                actor.UserId,
                actor.OccurredAtUtc),
            []));
    }
}

public sealed class TestTaxComplianceStore : ITaxComplianceStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, TaxPeriodSnapshot> _periods = [];
    private TaxActivationSnapshot? _activation;
    private long _version = 1;

    public Task<TaxComplianceResult<TaxPeriodSnapshot>> CreatePeriodAsync(
        TaxDocumentActor actor,
        CreateTaxPeriodCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var errors = TaxPeriodRules.ValidateNew(
                command.StartDate,
                command.EndDate,
                _periods.Values.Select(period => new TaxPeriodDefinition(period.Id, period.StartDate, period.EndDate, period.Status)).ToArray());
            if (errors.Count > 0)
            {
                return Task.FromResult(new TaxComplianceResult<TaxPeriodSnapshot>(
                    TaxComplianceOperationStatus.ValidationFailed,
                    null,
                    errors.Select(error => new TaxComplianceIssue(TaxComplianceIssueCodes.TaxPeriodOverlap, error)).ToArray()));
            }

            var id = _periods.Count + 1L;
            var period = new TaxPeriodSnapshot(id, command.StartDate, command.EndDate, TaxPeriodStatus.Open, null, null, null, NextVersion());
            _periods[id] = period;
            return Task.FromResult(Success(period));
        }
    }

    public Task<TaxComplianceResult<TaxPeriodSnapshot>> ChangePeriodStatusAsync(
        TaxDocumentActor actor,
        long taxPeriodId,
        ChangeTaxPeriodStatusCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_periods.TryGetValue(taxPeriodId, out var period))
            {
                return Task.FromResult(Failure<TaxPeriodSnapshot>(TaxComplianceOperationStatus.NotFound, TaxComplianceIssueCodes.ResourceNotFound, "The tax period was not found."));
            }

            if (!period.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Task.FromResult(Failure<TaxPeriodSnapshot>(TaxComplianceOperationStatus.ConcurrencyConflict, TaxComplianceIssueCodes.ConcurrencyConflict, "Tax period rowversion is stale."));
            }

            if (!TaxPeriodRules.CanTransition(period.Status, command.TargetStatus))
            {
                return Task.FromResult(Failure<TaxPeriodSnapshot>(TaxComplianceOperationStatus.LifecycleConflict, TaxComplianceIssueCodes.TaxPeriodTransitionInvalid, "The tax period transition is not allowed."));
            }

            var changed = period with
            {
                Status = command.TargetStatus,
                StatusChangedByUserId = actor.UserId,
                StatusChangedAtUtc = actor.OccurredAtUtc,
                StatusReason = command.Reason.Trim(),
                RowVersion = NextVersion()
            };
            _periods[taxPeriodId] = changed;
            return Task.FromResult(Success(changed));
        }
    }

    public Task<IReadOnlyList<TaxPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<TaxPeriodSnapshot>>(
                _periods.Values.OrderBy(period => period.StartDate).ToArray());
        }
    }

    public Task<TaxComplianceResult<TaxActivationSnapshot>> SetActivationAsync(
        TaxDocumentActor actor,
        SetTaxActivationCommand command,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if ((_activation is null) != (command.ExpectedRowVersion is null) ||
                (_activation is not null && !_activation.RowVersion.SequenceEqual(command.ExpectedRowVersion!)))
            {
                return Task.FromResult(Failure<TaxActivationSnapshot>(TaxComplianceOperationStatus.ConcurrencyConflict, TaxComplianceIssueCodes.ConcurrencyConflict, "Tax activation rowversion is missing or stale."));
            }

            var definition = TaxComplianceService.ToDefinition(command);
            _activation = new TaxActivationSnapshot(
                definition.IsActive,
                definition.AuthorityReference,
                definition.AuthorityVerifiedOn,
                definition.ProfessionalReviewReference,
                definition.ReviewValidUntil,
                actor.UserId,
                actor.OccurredAtUtc,
                NextVersion());
            return Task.FromResult(new TaxComplianceResult<TaxActivationSnapshot>(
                TaxComplianceOperationStatus.Success,
                _activation,
                []));
        }
    }

    public Task<TaxActivationSnapshot?> GetActivationAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_activation);
        }
    }

    public Task<TaxSubledgerSummary> GetSubledgerAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken) =>
        Task.FromResult(TaxSubledger.Build(
            fromDate,
            toDate,
            [
                new TaxSubledgerEntry(1, 41, "TX-2026-000001", fromDate, fromDate, "OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxAdjustmentKind.Original, false, "JOD", 110.000m, 17.600m, 0m, 0m),
                new TaxSubledgerEntry(2, 43, "TX-2026-000002", fromDate, fromDate, "IN-STD", TaxFlowDirection.Input, TaxTreatment.Standard, TaxAdjustmentKind.Original, false, "JOD", 50.000m, 8.000m, 8.000m, 0m),
                new TaxSubledgerEntry(3, 42, "RX-2026-000001", toDate, fromDate, "OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxAdjustmentKind.Original, true, "JOD", 110.000m, 17.600m, 0m, 0m)
            ]));

    public bool ReconciliationBalanced { get; set; } = true;

    public Task<TaxReconciliationReport> GetReconciliationAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken) =>
        Task.FromResult(new TaxReconciliationReport(
            fromDate,
            toDate,
            ReconciliationBalanced,
            [
                new TaxReconciliationAccount(2210, "2210", -17.600m, ReconciliationBalanced ? -17.600m : -12.600m, ReconciliationBalanced ? 0m : 5.000m, ReconciliationBalanced),
                new TaxReconciliationAccount(1410, "1410", 8.000m, 8.000m, 0m, true)
            ]));

    private byte[] NextVersion() => BitConverter.GetBytes(++_version);

    private static TaxComplianceResult<TaxPeriodSnapshot> Success(TaxPeriodSnapshot period) =>
        new(TaxComplianceOperationStatus.Success, period, []);

    private static TaxComplianceResult<T> Failure<T>(TaxComplianceOperationStatus status, string code, string message)
        where T : class =>
        new(status, null, [new TaxComplianceIssue(code, message)]);
}
