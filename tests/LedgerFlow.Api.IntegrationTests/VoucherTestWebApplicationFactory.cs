using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Vouchers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class VoucherTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public VoucherTestWebApplicationFactory()
    {
        var year = FiscalStore.CreateFiscalYearAsync(
                1,
                1,
                Guid.Parse("305f6811-2ab8-48e5-89ff-81384125fd31"),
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
            ?? throw new InvalidOperationException("Receipt API test fiscal year was not created.");

        var periods = FiscalStore.CreatePeriodsAsync(
                1,
                FiscalYearId,
                1,
                Guid.Parse("4554e303-b16d-44b3-9354-c086e1211814"),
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

    public TestVoucherStore VoucherStore { get; } = new();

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

            services.RemoveAll<IVoucherDraftStore>();
            services.AddSingleton<IVoucherDraftStore>(VoucherStore);

            services.RemoveAll<IVoucherReversalStore>();
            services.AddSingleton<IVoucherReversalStore>(VoucherStore);

            services.RemoveAll<IFinancialCommandStore>();
            services.AddSingleton<IFinancialCommandStore>(VoucherStore);
        });
    }
}

public sealed class TestVoucherStore : IVoucherDraftStore, IVoucherReversalStore, IFinancialCommandStore
{
    private static readonly JsonSerializerOptions CommandJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly Dictionary<long, VoucherSnapshot> _vouchers = [];
    private readonly Dictionary<Guid, FinancialCommandSnapshot> _commands = [];
    private long _nextVoucherId = 900;
    private long _nextLineId = 1200;
    private long _nextJournalId = 1500;
    private long _nextReceiptNumber = 1;
    private long _nextReversalNumber = 1;
    private long _rowVersion = 100;

    public Task<VoucherSnapshot?> GetAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<VoucherSnapshot?>(
                _vouchers.TryGetValue(voucherId, out var voucher) && voucher.CompanyId == companyId
                    ? Clone(voucher)
                    : null);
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
            return Task.FromResult<FinancialCommandSnapshot?>(
                _commands.TryGetValue(commandId, out var command) &&
                command.CompanyId == companyId
                    ? command with { RequestHash = command.RequestHash.ToArray() }
                    : null);
        }
    }

    public Task<VoucherStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var id = ++_nextVoucherId;
            var voucher = Snapshot(
                id,
                companyId,
                userId,
                occurredAtUtc,
                mutation,
                NextRowVersion());
            _vouchers[id] = voucher;

            return Task.FromResult(new VoucherStoreWriteResult(
                VoucherStoreWriteStatus.Success,
                Clone(voucher)));
        }
    }

    public Task<VoucherStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_vouchers.TryGetValue(voucherId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.VoucherType != VoucherType.Receipt)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.TypeMismatch,
                    null));
            }

            if (existing.Status != VoucherStatus.Draft)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = Snapshot(
                voucherId,
                companyId,
                existing.CreatedByUserId,
                existing.CreatedAtUtc,
                mutation,
                NextRowVersion());
            _vouchers[voucherId] = updated;

            return Task.FromResult(new VoucherStoreWriteResult(
                VoucherStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    public Task<VoucherStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_vouchers.TryGetValue(voucherId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.VoucherType != VoucherType.Receipt)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.TypeMismatch,
                    null));
            }

            if (existing.Status != VoucherStatus.Draft)
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new VoucherStoreWriteResult(
                    VoucherStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            _vouchers.Remove(voucherId);
            return Task.FromResult(new VoucherStoreWriteResult(
                VoucherStoreWriteStatus.Success,
                null));
        }
    }

    public Task<VoucherPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_commands.TryGetValue(commandId, out var command) ||
                command.CompanyId != companyId)
            {
                return Task.FromResult<VoucherPostStoreResult?>(null);
            }

            return Task.FromResult<VoucherPostStoreResult?>(
                ResolveCommand(command, voucherId, expectedRowVersion));
        }
    }

    public Task<VoucherPostStoreResult> PostReceiptAsync(
        long companyId,
        long voucherId,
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
            if (_commands.TryGetValue(commandId, out var existingCommand) &&
                existingCommand.CompanyId == companyId)
            {
                return Task.FromResult(
                    ResolveCommand(existingCommand, voucherId, expectedRowVersion));
            }

            if (!_vouchers.TryGetValue(voucherId, out var voucher) ||
                voucher.CompanyId != companyId)
            {
                return Task.FromResult(new VoucherPostStoreResult(
                    VoucherPostStoreStatus.NotFound,
                    null,
                    []));
            }

            if (voucher.VoucherType != VoucherType.Receipt)
            {
                return Task.FromResult(new VoucherPostStoreResult(
                    VoucherPostStoreStatus.TypeMismatch,
                    null,
                    []));
            }

            if (voucher.Status != VoucherStatus.Draft)
            {
                return Task.FromResult(new VoucherPostStoreResult(
                    VoucherPostStoreStatus.LifecycleConflict,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.VoucherAlreadyPosted,
                        "Only a Draft Receipt may be posted.")]));
            }

            if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new VoucherPostStoreResult(
                    VoucherPostStoreStatus.ConcurrencyConflict,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.ConcurrencyConflict,
                        "Voucher rowversion is stale.")]));
            }

            var voucherNo = $"RV-2026-{(_nextReceiptNumber++).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)}";
            var journalId = ++_nextJournalId;
            var posted = voucher with
            {
                VoucherNo = voucherNo,
                Status = VoucherStatus.Posted,
                JournalEntryId = journalId,
                PostedByUserId = userId,
                PostedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };
            _vouchers[voucherId] = posted;

            var outcome = new VoucherPostOutcomeSnapshot(
                voucherId,
                voucherNo,
                VoucherStatus.Posted,
                posted.Amount,
                journalId,
                voucherNo,
                posted.PostingDate,
                userId,
                occurredAtUtc,
                posted.RowVersion.ToArray());
            var response = new VoucherPostResponse(
                outcome.VoucherId,
                outcome.VoucherNo,
                outcome.Status.ToString(),
                outcome.Amount,
                outcome.JournalEntryId,
                outcome.JournalNo,
                outcome.PostingDate,
                outcome.PostedAtUtc,
                Convert.ToBase64String(outcome.RowVersion));

            _commands[commandId] = new FinancialCommandSnapshot(
                commandId,
                companyId,
                FinancialCommandTypes.PostReceiptVoucher,
                FinancialCommandTargetTypes.Voucher,
                voucherId,
                FinancialCommandRequestHash.ForReceiptVoucherPost(
                    voucherId,
                    expectedRowVersion),
                FinancialCommandStates.Succeeded,
                JsonSerializer.Serialize(response, CommandJsonOptions),
                userId,
                occurredAtUtc,
                occurredAtUtc);

            return Task.FromResult(new VoucherPostStoreResult(
                VoucherPostStoreStatus.Success,
                outcome,
                []));
        }
    }

    public Task<VoucherReverseStoreResult?> ResolveReverseCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_commands.TryGetValue(commandId, out var command) ||
                command.CompanyId != companyId)
            {
                return Task.FromResult<VoucherReverseStoreResult?>(null);
            }

            return Task.FromResult<VoucherReverseStoreResult?>(
                ResolveReverseCommand(
                    command,
                    voucherId,
                    expectedRowVersion,
                    postingDate,
                    reason));
        }
    }

    public Task<VoucherReverseStoreResult> ReverseReceiptAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_commands.TryGetValue(commandId, out var existingCommand) &&
                existingCommand.CompanyId == companyId)
            {
                return Task.FromResult(
                    ResolveReverseCommand(
                        existingCommand,
                        voucherId,
                        expectedRowVersion,
                        postingDate,
                        reason));
            }

            if (!_vouchers.TryGetValue(voucherId, out var voucher) ||
                voucher.CompanyId != companyId)
            {
                return Task.FromResult(new VoucherReverseStoreResult(
                    VoucherReverseStoreStatus.NotFound,
                    null,
                    []));
            }

            if (voucher.VoucherType != VoucherType.Receipt)
            {
                return Task.FromResult(new VoucherReverseStoreResult(
                    VoucherReverseStoreStatus.TypeMismatch,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.VoucherTypeMismatch,
                        "The Voucher is not a Receipt.")]));
            }

            if (voucher.Status == VoucherStatus.Reversed)
            {
                return Task.FromResult(new VoucherReverseStoreResult(
                    VoucherReverseStoreStatus.LifecycleConflict,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.VoucherAlreadyReversed,
                        "The Receipt Voucher is already Reversed.")]));
            }

            if (voucher.Status != VoucherStatus.Posted ||
                voucher.JournalEntryId is not { } originalJournalId ||
                string.IsNullOrWhiteSpace(voucher.VoucherNo))
            {
                return Task.FromResult(new VoucherReverseStoreResult(
                    VoucherReverseStoreStatus.LifecycleConflict,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.VoucherNotPosted,
                        "Only a Posted Receipt Voucher may be reversed.")]));
            }

            if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new VoucherReverseStoreResult(
                    VoucherReverseStoreStatus.ConcurrencyConflict,
                    null,
                    [new VoucherIssue(
                        VoucherIssueCodes.ConcurrencyConflict,
                        "Voucher rowversion is stale.")]));
            }

            var reversalNo =
                $"RX-2026-{(_nextReversalNumber++).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)}";
            var reversalJournalId = ++_nextJournalId;
            var rowVersion = NextRowVersion();
            var reversed = voucher with
            {
                Status = VoucherStatus.Reversed,
                RowVersion = rowVersion
            };
            _vouchers[voucherId] = reversed;

            var outcome = new VoucherReversalOutcomeSnapshot(
                voucherId,
                voucher.VoucherNo,
                VoucherStatus.Reversed,
                voucher.Amount,
                originalJournalId,
                reversalJournalId,
                reversalNo,
                postingDate,
                voucher.Amount,
                voucher.Amount,
                reason,
                userId,
                occurredAtUtc,
                rowVersion.ToArray());
            var response = new VoucherReversalResponse(
                outcome.VoucherId,
                outcome.VoucherNo,
                outcome.Status.ToString(),
                outcome.Amount,
                outcome.OriginalJournalEntryId,
                outcome.ReversalJournalEntryId,
                outcome.ReversalJournalNo,
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.Reason,
                outcome.ReversedAtUtc,
                Convert.ToBase64String(outcome.RowVersion));

            _commands[commandId] = new FinancialCommandSnapshot(
                commandId,
                companyId,
                FinancialCommandTypes.ReverseReceiptVoucher,
                FinancialCommandTargetTypes.Voucher,
                voucherId,
                FinancialCommandRequestHash.ForReceiptVoucherReversal(
                    voucherId,
                    expectedRowVersion,
                    postingDate,
                    reason),
                FinancialCommandStates.Succeeded,
                JsonSerializer.Serialize(response, CommandJsonOptions),
                userId,
                occurredAtUtc,
                occurredAtUtc);

            return Task.FromResult(new VoucherReverseStoreResult(
                VoucherReverseStoreStatus.Success,
                outcome,
                []));
        }
    }

    private static VoucherReverseStoreResult ResolveReverseCommand(
        FinancialCommandSnapshot command,
        long voucherId,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        string reason)
    {
        var requestHash = FinancialCommandRequestHash.ForReceiptVoucherReversal(
            voucherId,
            expectedRowVersion,
            postingDate,
            reason);
        if (!string.Equals(
                command.CommandType,
                FinancialCommandTypes.ReverseReceiptVoucher,
                StringComparison.Ordinal) ||
            !string.Equals(
                command.TargetEntityType,
                FinancialCommandTargetTypes.Voucher,
                StringComparison.Ordinal) ||
            command.TargetEntityId != voucherId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return new VoucherReverseStoreResult(
                VoucherReverseStoreStatus.CommandConflict,
                null,
                [new VoucherIssue(
                    VoucherIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        var response = JsonSerializer.Deserialize<VoucherReversalResponse>(
            command.ResultPayloadJson
            ?? throw new InvalidOperationException("Receipt reversal command result is missing."),
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Receipt reversal command result is invalid.");

        return new VoucherReverseStoreResult(
            VoucherReverseStoreStatus.Success,
            new VoucherReversalOutcomeSnapshot(
                response.VoucherId,
                response.VoucherNo,
                VoucherStatus.Reversed,
                response.Amount,
                response.OriginalJournalEntryId,
                response.ReversalJournalEntryId,
                response.ReversalJournalNo,
                response.PostingDate,
                response.TotalDebit,
                response.TotalCredit,
                response.Reason,
                command.CreatedByUserId,
                response.ReversedAtUtc,
                Convert.FromBase64String(response.RowVersion)),
            []);
    }

    private static VoucherPostStoreResult ResolveCommand(
        FinancialCommandSnapshot command,
        long voucherId,
        byte[] expectedRowVersion)
    {
        var requestHash = FinancialCommandRequestHash.ForReceiptVoucherPost(
            voucherId,
            expectedRowVersion);
        if (!string.Equals(
                command.CommandType,
                FinancialCommandTypes.PostReceiptVoucher,
                StringComparison.Ordinal) ||
            !string.Equals(
                command.TargetEntityType,
                FinancialCommandTargetTypes.Voucher,
                StringComparison.Ordinal) ||
            command.TargetEntityId != voucherId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return new VoucherPostStoreResult(
                VoucherPostStoreStatus.CommandConflict,
                null,
                [new VoucherIssue(
                    VoucherIssueCodes.CommandIdReuseMismatch,
                    "CommandId was previously used with different material request data.")]);
        }

        var response = JsonSerializer.Deserialize<VoucherPostResponse>(
            command.ResultPayloadJson
            ?? throw new InvalidOperationException("Receipt command result is missing."),
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Receipt command result is invalid.");

        return new VoucherPostStoreResult(
            VoucherPostStoreStatus.Success,
            new VoucherPostOutcomeSnapshot(
                response.VoucherId,
                response.VoucherNo,
                VoucherStatus.Posted,
                response.Amount,
                response.JournalEntryId,
                response.JournalNo,
                response.PostingDate,
                command.CreatedByUserId,
                response.PostedAtUtc,
                Convert.FromBase64String(response.RowVersion)),
            []);
    }

    private VoucherSnapshot Snapshot(
        long id,
        long companyId,
        long createdByUserId,
        DateTime createdAtUtc,
        VoucherDraftMutation mutation,
        byte[] rowVersion) =>
        new(
            id,
            companyId,
            mutation.VoucherType,
            null,
            mutation.VoucherDate,
            mutation.PostingDate,
            mutation.CashBankAccountId,
            mutation.PrimaryPartyId,
            mutation.CounterpartyName,
            mutation.ReferenceNo,
            mutation.PaymentMethod,
            mutation.Description,
            mutation.Amount,
            VoucherStatus.Draft,
            null,
            createdByUserId,
            createdAtUtc,
            null,
            null,
            rowVersion,
            mutation.Lines
                .OrderBy(line => line.LineNo)
                .Select(line => new VoucherLineSnapshot(
                    ++_nextLineId,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private byte[] NextRowVersion() =>
        BitConverter.GetBytes(++_rowVersion);

    private static VoucherSnapshot Clone(VoucherSnapshot voucher) =>
        voucher with
        {
            RowVersion = voucher.RowVersion.ToArray(),
            Lines = voucher.Lines
                .Select(line => line with { })
                .ToArray()
        };
}
