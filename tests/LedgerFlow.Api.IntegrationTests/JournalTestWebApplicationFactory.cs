using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class JournalTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public JournalTestWebApplicationFactory()
    {
        var year = FiscalStore.CreateFiscalYearAsync(
                1,
                1,
                Guid.Parse("105f6811-2ab8-48e5-89ff-81384125fd31"),
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                new CreateFiscalYearCommand(
                    "FY2026",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    true),
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        FiscalYearId = year.FiscalYear?.Id
            ?? throw new InvalidOperationException("Journal API test fiscal year was not created.");

        var periods = FiscalStore.CreatePeriodsAsync(
                1,
                FiscalYearId,
                1,
                Guid.Parse("2554e303-b16d-44b3-9354-c086e1211814"),
                new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc),
                FiscalPeriodRules.GeneratePeriods(
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31)),
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        PeriodId = periods.Periods
            .Single(period => period.PeriodNo == 12)
            .Id;
    }

    public TestAccountStore AccountStore { get; } = new();

    public TestPartyStore PartyStore { get; } = new();

    public TestFiscalPeriodStore FiscalStore { get; } = new();

    public TestJournalStore JournalStore { get; } = new();

    public long FiscalYearId { get; }

    public long PeriodId { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountStore>();
            services.AddSingleton<IAccountStore>(AccountStore);

            services.RemoveAll<IPartyStore>();
            services.AddSingleton<IPartyStore>(PartyStore);

            services.RemoveAll<IFiscalPeriodStore>();
            services.AddSingleton<IFiscalPeriodStore>(FiscalStore);

            services.RemoveAll<IJournalStore>();
            services.AddSingleton<IJournalStore>(JournalStore);

            services.RemoveAll<IFinancialCommandStore>();
            services.AddSingleton<IFinancialCommandStore>(JournalStore);

            services.RemoveAll<IOrganizationalDimensionStore>();
            services.AddSingleton<IOrganizationalDimensionStore>(
                new NoDimensionPolicyStore());

            services.RemoveAll<IWorkflowStore>();
            services.RemoveAll<WorkflowService>();
            services.RemoveAll<WorkflowApprovalGate>();
            var workflowStore = new NoWorkflowPolicyStore();
            services.AddSingleton<IWorkflowStore>(workflowStore);
            services.AddSingleton<WorkflowService>();
            services.AddSingleton<WorkflowApprovalGate>();
        });
    }
}

public sealed class TestJournalStore : IJournalStore, IFinancialCommandStore
{
    private static readonly JsonSerializerOptions CommandResultJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly Dictionary<long, JournalSnapshot> _journals = [];
    private readonly Dictionary<Guid, TestCommandExecution> _commands = [];
    private readonly Dictionary<Guid, TestReversalCommandExecution> _reversalCommands = [];
    private readonly Dictionary<long, long> _reversalByOriginal = [];
    private long _nextJournalId = 1000;
    private long _rowVersion = 100;
    private long _nextJournalNumber = 1;
    private long _nextReversalNumber = 1;

    public Task<JournalSnapshot?> GetAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<JournalSnapshot?>(
                _journals.TryGetValue(journalId, out var journal) &&
                journal.CompanyId == companyId
                    ? Clone(journal)
                    : null);
        }
    }

    public Task<JournalStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var id = ++_nextJournalId;
            var snapshot = Snapshot(
                id,
                companyId,
                userId,
                occurredAtUtc,
                mutation,
                NextRowVersion());
            _journals[id] = snapshot;

            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                Clone(snapshot)));
        }
    }

    public Task<JournalStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = Snapshot(
                journalId,
                companyId,
                existing.CreatedByUserId,
                existing.CreatedAtUtc,
                mutation,
                NextRowVersion());
            _journals[journalId] = updated;

            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    public Task<JournalStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            _journals.Remove(journalId);
            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                null));
        }
    }

    public Task<JournalPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(ResolveCommand(companyId, journalId, commandId, expectedRowVersion));
        }
    }

    public Task<FinancialCommandSnapshot?> GetAsync(
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_commands.TryGetValue(commandId, out var command) && command.Snapshot.CompanyId == companyId)
            {
                return Task.FromResult<FinancialCommandSnapshot?>(
                    command.Snapshot with { RequestHash = command.Snapshot.RequestHash.ToArray() });
            }

            return Task.FromResult<FinancialCommandSnapshot?>(
                _reversalCommands.TryGetValue(commandId, out var reversal) &&
                reversal.Snapshot.CompanyId == companyId
                    ? reversal.Snapshot with { RequestHash = reversal.Snapshot.RequestHash.ToArray() }
                    : null);
        }
    }

    public Task<JournalPostStoreResult> PostDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var resolved = ResolveCommand(companyId, journalId, commandId, expectedRowVersion);
            if (resolved is not null)
            {
                return Task.FromResult(resolved);
            }

            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.NotFound,
                    null,
                    []));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.LifecycleConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.JournalAlreadyPosted,
                        "Only a Draft Journal may be posted.")]));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.ConcurrencyConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.ConcurrencyConflict,
                        "Journal rowversion is stale.")]));
            }

            var posted = existing with
            {
                JournalNo = $"JV-2026-{(_nextJournalNumber++).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)}",
                Status = JournalStatus.Posted,
                PostedByUserId = userId,
                PostedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };
            _journals[journalId] = posted;

            var outcome = new JournalPostOutcomeSnapshot(
                posted.Id,
                posted.JournalNo!,
                posted.Status,
                posted.PostingDate,
                posted.TotalDebit,
                posted.TotalCredit,
                userId,
                occurredAtUtc,
                posted.RowVersion.ToArray());
            var response = new JournalPostResponse(
                outcome.JournalEntryId,
                outcome.JournalNo,
                outcome.Status.ToString(),
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.PostedAtUtc,
                Convert.ToBase64String(outcome.RowVersion));
            var snapshot = new FinancialCommandSnapshot(
                commandId,
                companyId,
                FinancialCommandTypes.PostManualJournal,
                FinancialCommandTargetTypes.JournalEntry,
                journalId,
                FinancialCommandRequestHash.ForManualJournalPost(journalId, expectedRowVersion),
                FinancialCommandStates.Succeeded,
                JsonSerializer.Serialize(response, CommandResultJsonOptions),
                userId,
                occurredAtUtc,
                occurredAtUtc);
            _commands[commandId] = new TestCommandExecution(snapshot, outcome);

            return Task.FromResult(new JournalPostStoreResult(
                JournalPostStoreStatus.Success,
                CloneOutcome(outcome),
                []));
        }
    }

    public Task<JournalReverseStoreResult?> ResolveReverseCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                ResolveReversalCommand(companyId, journalId, commandId, postingDate, reason));
        }
    }

    public Task<JournalReverseStoreResult> ReversePostedAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var resolved = ResolveReversalCommand(
                companyId,
                journalId,
                commandId,
                postingDate,
                reason);
            if (resolved is not null)
            {
                return Task.FromResult(resolved);
            }

            if (!_journals.TryGetValue(journalId, out var original) ||
                original.CompanyId != companyId)
            {
                return Task.FromResult(new JournalReverseStoreResult(
                    JournalReverseStoreStatus.NotFound,
                    null,
                    []));
            }

            if (original.Status != JournalStatus.Posted)
            {
                return Task.FromResult(new JournalReverseStoreResult(
                    JournalReverseStoreStatus.LifecycleConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.JournalNotPosted,
                        "Only a Posted Journal may be reversed.")]));
            }

            if (original.JournalType == JournalType.Reversal)
            {
                return Task.FromResult(new JournalReverseStoreResult(
                    JournalReverseStoreStatus.LifecycleConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.JournalReversalSourceInvalid,
                        "A reversal Journal cannot be reversed again in V1.")]));
            }

            if (_reversalByOriginal.ContainsKey(journalId))
            {
                return Task.FromResult(new JournalReverseStoreResult(
                    JournalReverseStoreStatus.LifecycleConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.JournalAlreadyReversed,
                        "The Journal already has a committed reversal.")]));
            }

            var reversalId = ++_nextJournalId;
            var reversalNo = $"RX-2026-{(_nextReversalNumber++).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)}";
            var reversalLines = original.Lines
                .Select(line => new JournalLineSnapshot(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Credit,
                    line.Debit,
                    line.Description,
                    line.ReferenceNo))
                .ToArray();
            var reversal = new JournalSnapshot(
                reversalId,
                companyId,
                reversalNo,
                JournalType.Reversal,
                postingDate,
                postingDate,
                fiscalYearId,
                accountingPeriodId,
                original.JournalNo,
                $"Reversal of {original.JournalNo}",
                JournalStatus.Posted,
                reversalLines.Sum(line => line.Debit),
                reversalLines.Sum(line => line.Credit),
                userId,
                occurredAtUtc,
                userId,
                occurredAtUtc,
                journalId,
                reason,
                NextRowVersion(),
                reversalLines);
            _journals[reversalId] = reversal;
            _reversalByOriginal[journalId] = reversalId;

            var outcome = new JournalReversalOutcomeSnapshot(
                journalId,
                reversalId,
                reversalNo,
                JournalStatus.Posted,
                postingDate,
                reversal.TotalDebit,
                reversal.TotalCredit,
                reason,
                userId,
                occurredAtUtc,
                reversal.RowVersion.ToArray());
            var response = new JournalReversalResponse(
                outcome.OriginalJournalEntryId,
                outcome.ReversalJournalEntryId,
                outcome.JournalNo,
                outcome.Status.ToString(),
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.Reason,
                outcome.PostedAtUtc,
                Convert.ToBase64String(outcome.RowVersion));
            var snapshot = new FinancialCommandSnapshot(
                commandId,
                companyId,
                FinancialCommandTypes.ReverseJournal,
                FinancialCommandTargetTypes.JournalEntry,
                journalId,
                FinancialCommandRequestHash.ForJournalReversal(journalId, postingDate, reason),
                FinancialCommandStates.Succeeded,
                JsonSerializer.Serialize(response, CommandResultJsonOptions),
                userId,
                occurredAtUtc,
                occurredAtUtc);
            _reversalCommands[commandId] = new TestReversalCommandExecution(snapshot, outcome);

            return Task.FromResult(new JournalReverseStoreResult(
                JournalReverseStoreStatus.Success,
                CloneReversalOutcome(outcome),
                []));
        }
    }

    private JournalReverseStoreResult? ResolveReversalCommand(
        long companyId,
        long journalId,
        Guid commandId,
        DateOnly postingDate,
        string reason)
    {
        if (_commands.TryGetValue(commandId, out var postCommand) &&
            postCommand.Snapshot.CompanyId == companyId)
        {
            return new JournalReverseStoreResult(
                JournalReverseStoreStatus.CommandConflict,
                null,
                [new JournalIssue(
                    JournalIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        if (!_reversalCommands.TryGetValue(commandId, out var command) ||
            command.Snapshot.CompanyId != companyId)
        {
            return null;
        }

        var expectedHash = FinancialCommandRequestHash.ForJournalReversal(
            journalId,
            postingDate,
            reason);
        if (command.Snapshot.TargetEntityId != journalId ||
            !command.Snapshot.RequestHash.SequenceEqual(expectedHash))
        {
            return new JournalReverseStoreResult(
                JournalReverseStoreStatus.CommandConflict,
                null,
                [new JournalIssue(
                    JournalIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        return new JournalReverseStoreResult(
            JournalReverseStoreStatus.Success,
            CloneReversalOutcome(command.Outcome),
            []);
    }

    private static JournalReversalOutcomeSnapshot CloneReversalOutcome(
        JournalReversalOutcomeSnapshot outcome) =>
        outcome with { RowVersion = outcome.RowVersion.ToArray() };

    private JournalPostStoreResult? ResolveCommand(
        long companyId,
        long journalId,
        Guid commandId,
        byte[] expectedRowVersion)
    {
        if (_reversalCommands.TryGetValue(commandId, out var reversalCommand) &&
            reversalCommand.Snapshot.CompanyId == companyId)
        {
            return new JournalPostStoreResult(
                JournalPostStoreStatus.CommandConflict,
                null,
                [new JournalIssue(
                    JournalIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        if (!_commands.TryGetValue(commandId, out var command) || command.Snapshot.CompanyId != companyId)
        {
            return null;
        }

        var expectedHash = FinancialCommandRequestHash.ForManualJournalPost(journalId, expectedRowVersion);
        if (command.Snapshot.TargetEntityId != journalId ||
            !command.Snapshot.RequestHash.SequenceEqual(expectedHash))
        {
            return new JournalPostStoreResult(
                JournalPostStoreStatus.CommandConflict,
                null,
                [new JournalIssue(
                    JournalIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        return new JournalPostStoreResult(
            JournalPostStoreStatus.Success,
            CloneOutcome(command.Outcome),
            []);
    }

    private static JournalPostOutcomeSnapshot CloneOutcome(JournalPostOutcomeSnapshot outcome) =>
        outcome with { RowVersion = outcome.RowVersion.ToArray() };

    private byte[] NextRowVersion()
    {
        _rowVersion++;
        return BitConverter.GetBytes(_rowVersion);
    }

    private static JournalSnapshot Snapshot(
        long id,
        long companyId,
        long createdByUserId,
        DateTime createdAtUtc,
        JournalDraftMutation mutation,
        byte[] rowVersion) =>
        new(
            id,
            companyId,
            null,
            mutation.JournalType,
            mutation.DocumentDate,
            mutation.PostingDate,
            mutation.FiscalYearId,
            mutation.AccountingPeriodId,
            mutation.ReferenceNo,
            mutation.Description,
            JournalStatus.Draft,
            mutation.TotalDebit,
            mutation.TotalCredit,
            createdByUserId,
            createdAtUtc,
            null,
            null,
            null,
            null,
            rowVersion,
            mutation.Lines
                .Select(line => new JournalLineSnapshot(
                    line.LineNo,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private sealed record TestCommandExecution(
        FinancialCommandSnapshot Snapshot,
        JournalPostOutcomeSnapshot Outcome);

    private sealed record TestReversalCommandExecution(
        FinancialCommandSnapshot Snapshot,
        JournalReversalOutcomeSnapshot Outcome);

    private static JournalSnapshot Clone(JournalSnapshot journal) =>
        journal with
        {
            RowVersion = journal.RowVersion.ToArray(),
            Lines = journal.Lines
                .Select(line => line with { })
                .ToArray()
        };
}


internal sealed class NoDimensionPolicyStore : IOrganizationalDimensionStore
{
    public Task<IReadOnlyList<DimensionPolicySnapshot>> ListEffectivePoliciesAsync(
        long companyId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DimensionPolicySnapshot>>([]);

    public Task<OrganizationalDimensionSnapshot?> GetAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        CancellationToken cancellationToken) =>
        Task.FromResult<OrganizationalDimensionSnapshot?>(null);

    public Task<OrganizationalDimensionPage> SearchAsync(
        long companyId,
        OrganizationalDimensionSearchCriteria criteria,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionStoreWriteResult> UpdateAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionStoreWriteResult> SetActiveAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionPolicyPage> SearchPoliciesAsync(
        long companyId,
        DimensionPolicySearchCriteria criteria,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
