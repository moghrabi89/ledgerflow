using System.Data;
using System.Globalization;
using LedgerFlow.Application.Sales;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Sales;

public sealed class EfDeferredRevenueStore(string? connectionString) : IDeferredRevenueStore
{
    public const string ContractCreatedEventType = "DEFERRED_REVENUE_CONTRACT_CREATED";
    public const string LineRecognizedEventType = "DEFERRED_REVENUE_LINE_RECOGNIZED";
    public const string ContractCancelledEventType = "DEFERRED_REVENUE_CONTRACT_CANCELLED";

    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<DeferredRevenueContractDetail>> ListContractsAsync(
        long companyId,
        long? customerPartyId,
        DeferredRevenueContractStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var query = context.DeferredRevenueContracts
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (customerPartyId is { } partyId)
        {
            query = query.Where(item => item.CustomerPartyId == partyId);
        }

        if (status is { } contractStatus)
        {
            var statusByte = (byte)contractStatus;
            query = query.Where(item => item.Status == statusByte);
        }

        var contracts = await query
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Id)
            .ToArrayAsync(cancellationToken);

        if (contracts.Length == 0)
        {
            return [];
        }

        var contractIds = contracts.Select(static item => item.Id).ToArray();
        var linesByContract = (await context.DeferredRevenueScheduleLines
                .AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    contractIds.Contains(item.DeferredRevenueContractId))
                .OrderBy(item => item.SequenceNo)
                .ToArrayAsync(cancellationToken))
            .GroupBy(static item => item.DeferredRevenueContractId)
            .ToDictionary(
                static group => group.Key,
                static group => (IReadOnlyList<DeferredRevenueScheduleLineDetail>)group
                    .Select(ToLineDetail)
                    .ToArray());

        return contracts
            .Select(contract => ToContractDetail(
                contract,
                linesByContract.GetValueOrDefault(contract.Id, [])))
            .ToArray();
    }

    public async Task<DeferredRevenueContractDetail?> GetContractAsync(
        long companyId,
        long contractId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadContractAsync(context, companyId, contractId, cancellationToken);
    }

    public async Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CreateContractAsync(
        SalesActor actor,
        CreateDeferredRevenueContractCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var normalizedContractNo = command.ContractNo.Trim();
        var normalizedNotes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim();

        var existingByCommand = await LockContractByCommandIdAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingByCommand is not null)
        {
            if (MatchesCreateCommand(existingByCommand, command, normalizedContractNo))
            {
                var replayed = await LoadContractAsync(
                    context,
                    actor.CompanyId,
                    existingByCommand.Id,
                    cancellationToken)
                    ?? throw new InvalidOperationException("Persisted deferred revenue contract could not be loaded.");
                return Success(replayed);
            }

            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.CommandConflict,
                DeferredRevenueIssueCodes.CommandConflict,
                "CommandId was already used for a different deferred revenue contract.");
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<DeferredRevenueContractDetail>("The authenticated company was not found.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Id == command.CustomerPartyId,
                cancellationToken);
        if (party is null ||
            !party.IsActive ||
            party.IsPendingApproval ||
            !CustomerSalesProfileRules.IsCustomerRole((PartyType)party.PartyType))
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ValidationFailed,
                DeferredRevenueIssueCodes.CustomerInvalid,
                "The customer must be an active, approved Customer or Both Party of the authenticated company.");
        }

        if (command.CustomerDocumentId is { } documentId)
        {
            var documentExists = await context.CustomerDocuments
                .AsNoTracking()
                .AnyAsync(
                    item =>
                        item.CompanyId == actor.CompanyId &&
                        item.Id == documentId &&
                        item.CustomerPartyId == party.Id,
                    cancellationToken);
            if (!documentExists)
            {
                return Failure<DeferredRevenueContractDetail>(
                    DeferredRevenueOperationStatus.ValidationFailed,
                    DeferredRevenueIssueCodes.ValidationFailed,
                    "The referenced customer document was not found for the specified customer.");
            }
        }

        var accounts = await context.Accounts
            .AsNoTracking()
            .Where(item =>
                item.CompanyId == actor.CompanyId &&
                (item.Id == command.DeferredRevenueAccountId || item.Id == command.RevenueAccountId))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        if (!accounts.TryGetValue(command.DeferredRevenueAccountId, out var deferredAccount) ||
            !deferredAccount.IsActive ||
            !deferredAccount.IsPostingAccount ||
            deferredAccount.AccountClass != (byte)AccountClass.Liability)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ValidationFailed,
                DeferredRevenueIssueCodes.AccountInvalid,
                "The deferred revenue account must be an active posting liability account of the authenticated company.");
        }

        if (!accounts.TryGetValue(command.RevenueAccountId, out var revenueAccount) ||
            !revenueAccount.IsActive ||
            !revenueAccount.IsPostingAccount ||
            revenueAccount.AccountClass != (byte)AccountClass.Revenue)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ValidationFailed,
                DeferredRevenueIssueCodes.AccountInvalid,
                "The revenue account must be an active posting revenue account of the authenticated company.");
        }

        var duplicateNumber = await context.DeferredRevenueContracts
            .AsNoTracking()
            .AnyAsync(
                item => item.CompanyId == actor.CompanyId && item.ContractNo == normalizedContractNo,
                cancellationToken);
        if (duplicateNumber)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.Duplicate,
                DeferredRevenueIssueCodes.DuplicateContractNo,
                "Deferred revenue contract number is already used.");
        }

        IReadOnlyList<DeferredRevenueScheduleAllocation> allocations;
        try
        {
            var milestones = command.Milestones?
                .Select(static item => (item.RecognitionDate, item.Amount))
                .ToArray();

            allocations = DeferredRevenueScheduleEngine.BuildSchedule(
                new DeferredRevenueScheduleRequest(
                    command.TotalAmount,
                    command.StartDate,
                    command.EndDate,
                    command.RecognitionMethod,
                    company.CurrencyScale,
                    milestones));
        }
        catch (ArgumentException exception)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ValidationFailed,
                DeferredRevenueIssueCodes.ValidationFailed,
                exception.Message);
        }

        var occurredAtOffset = ToUtcOffset(actor.OccurredAtUtc);
        var contract = new DeferredRevenueContract
        {
            CompanyId = actor.CompanyId,
            ContractNo = normalizedContractNo,
            CustomerPartyId = party.Id,
            CustomerDocumentId = command.CustomerDocumentId,
            DeferredRevenueAccountId = deferredAccount.Id,
            RevenueAccountId = revenueAccount.Id,
            RecognitionMethod = (byte)command.RecognitionMethod,
            StartDate = command.StartDate,
            EndDate = command.EndDate,
            TotalAmount = command.TotalAmount,
            RecognizedAmount = 0m,
            Status = (byte)DeferredRevenueContractStatus.Active,
            CommandId = command.CommandId,
            Notes = normalizedNotes,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = occurredAtOffset
        };

        try
        {
            context.DeferredRevenueContracts.Add(contract);
            await context.SaveChangesAsync(cancellationToken);

            var scheduleLines = allocations
                .Select(allocation => new DeferredRevenueScheduleLine
                {
                    CompanyId = actor.CompanyId,
                    DeferredRevenueContractId = contract.Id,
                    SequenceNo = allocation.SequenceNo,
                    PeriodStartDate = allocation.PeriodStartDate,
                    PeriodEndDate = allocation.PeriodEndDate,
                    RecognitionDate = allocation.RecognitionDate,
                    Amount = allocation.Amount,
                    Status = (byte)DeferredRevenueScheduleLineStatus.Scheduled
                })
                .ToArray();

            context.DeferredRevenueScheduleLines.AddRange(scheduleLines);
            context.AuditEvents.Add(
                Audit(
                    actor,
                    ContractCreatedEventType,
                    "DeferredRevenueContract",
                    contract.Id,
                    contract.ContractNo,
                    beforeJson: null,
                    afterJson: DescribeContract(contract, scheduleLines.Length)));

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.Duplicate,
                DeferredRevenueIssueCodes.DuplicateContractNo,
                "Deferred revenue contract number or command identifier already exists.");
        }

        var detail = await LoadContractAsync(context, actor.CompanyId, contract.Id, cancellationToken)
            ?? throw new InvalidOperationException("Deferred revenue contract was not persisted.");
        return Success(detail);
    }

    public async Task<DeferredRevenueResult<DeferredRevenueContractDetail>> RecognizeLineAsync(
        SalesActor actor,
        RecognizeDeferredRevenueLineCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var contract = await LockContractByIdAsync(
            context,
            actor.CompanyId,
            command.ContractId,
            cancellationToken);
        if (contract is null)
        {
            return NotFound<DeferredRevenueContractDetail>("The deferred revenue contract was not found.");
        }

        var line = await LockScheduleLineAsync(
            context,
            actor.CompanyId,
            command.ContractId,
            command.LineId,
            cancellationToken);
        if (line is null)
        {
            return NotFound<DeferredRevenueContractDetail>("The deferred revenue schedule line was not found.");
        }

        if (command.ExpectedRowVersion is not null &&
            !line.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ConcurrencyConflict,
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "Deferred revenue schedule line rowversion is stale.");
        }

        if (contract.Status != (byte)DeferredRevenueContractStatus.Active)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                DeferredRevenueIssueCodes.LifecycleConflict,
                $"Cannot recognize revenue on a contract with status {(DeferredRevenueContractStatus)contract.Status}.");
        }

        if (line.Status != (byte)DeferredRevenueScheduleLineStatus.Scheduled)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                DeferredRevenueIssueCodes.LifecycleConflict,
                $"Schedule line {line.SequenceNo} cannot be recognized from status {(DeferredRevenueScheduleLineStatus)line.Status}.");
        }

        var postingDate = command.PostingDate ?? line.RecognitionDate;
        var periodResult = await ResolvePostingPeriodAsync(
            context,
            actor.CompanyId,
            postingDate,
            cancellationToken);
        if (periodResult.Issue is not null)
        {
            return new DeferredRevenueResult<DeferredRevenueContractDetail>(
                periodResult.Status,
                null,
                [periodResult.Issue]);
        }

        var period = periodResult.Period
            ?? throw new InvalidOperationException("Successful period resolution did not return an accounting period.");

        var journalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            actor.CompanyId,
            period.FiscalYearId,
            FinancialDocumentType.ManualJournal,
            "JV",
            cancellationToken);

        var lineDescription = string.Create(
            CultureInfo.InvariantCulture,
            $"IFRS 15 deferred revenue recognition {contract.ContractNo} line {line.SequenceNo}");

        var journal = new JournalEntry
        {
            CompanyId = actor.CompanyId,
            JournalNo = journalNo,
            JournalType = (byte)JournalType.General,
            DocumentDate = line.RecognitionDate,
            PostingDate = postingDate,
            FiscalYearId = period.FiscalYearId,
            AccountingPeriodId = period.Id,
            ReferenceNo = contract.ContractNo,
            Description = lineDescription,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = new[]
        {
            new JournalEntryLine
            {
                CompanyId = actor.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = contract.DeferredRevenueAccountId,
                PartyId = contract.CustomerPartyId,
                Debit = line.Amount,
                Credit = 0m,
                Description = lineDescription,
                ReferenceNo = contract.ContractNo,
                CreatedAtUtc = actor.OccurredAtUtc
            },
            new JournalEntryLine
            {
                CompanyId = actor.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = contract.RevenueAccountId,
                PartyId = contract.CustomerPartyId,
                Debit = 0m,
                Credit = line.Amount,
                Description = lineDescription,
                ReferenceNo = contract.ContractNo,
                CreatedAtUtc = actor.OccurredAtUtc
            }
        };
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = line.Amount;
        journal.TotalCredit = line.Amount;
        journal.PostedByUserId = actor.UserId;
        journal.PostedAtUtc = actor.OccurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        var beforeJson = DescribeLine(line, contract.RecognizedAmount, contract.Status);
        var occurredAtOffset = ToUtcOffset(actor.OccurredAtUtc);

        line.Status = (byte)DeferredRevenueScheduleLineStatus.Recognized;
        line.JournalEntryId = journal.Id;
        line.RecognizedByUserId = actor.UserId;
        line.RecognizedAtUtc = occurredAtOffset;

        contract.RecognizedAmount += line.Amount;
        if (contract.RecognizedAmount == contract.TotalAmount)
        {
            contract.Status = (byte)DeferredRevenueContractStatus.Completed;
        }

        context.AuditEvents.Add(
            Audit(
                actor,
                LineRecognizedEventType,
                "DeferredRevenueScheduleLine",
                line.Id,
                journalNo,
                beforeJson,
                DescribeLine(line, contract.RecognizedAmount, contract.Status)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ConcurrencyConflict,
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "Deferred revenue contract or schedule line changed concurrently.");
        }

        var detail = await LoadContractAsync(context, actor.CompanyId, contract.Id, cancellationToken)
            ?? throw new InvalidOperationException("Deferred revenue contract was not found after recognition.");
        return Success(detail);
    }

    public async Task<DeferredRevenueResult<DeferredRevenueContractDetail>> CancelContractAsync(
        SalesActor actor,
        CancelDeferredRevenueContractCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var contract = await LockContractByIdAsync(
            context,
            actor.CompanyId,
            command.ContractId,
            cancellationToken);
        if (contract is null)
        {
            return NotFound<DeferredRevenueContractDetail>("The deferred revenue contract was not found.");
        }

        if (command.ExpectedRowVersion is not null &&
            !contract.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ConcurrencyConflict,
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "Deferred revenue contract rowversion is stale.");
        }

        if (contract.Status != (byte)DeferredRevenueContractStatus.Active)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                DeferredRevenueIssueCodes.LifecycleConflict,
                $"Deferred revenue contract cannot be cancelled from status {(DeferredRevenueContractStatus)contract.Status}.");
        }

        decimal cancelledUnrecognizedBalance;
        try
        {
            cancelledUnrecognizedBalance = DeferredRevenueScheduleEngine.ValidateCancellation(
                contract.TotalAmount,
                contract.RecognizedAmount);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentOutOfRangeException)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.LifecycleConflict,
                DeferredRevenueIssueCodes.LifecycleConflict,
                exception.Message);
        }

        var scheduledLines = await LockScheduledLinesAsync(
            context,
            actor.CompanyId,
            contract.Id,
            cancellationToken);

        var beforeJson = DescribeContract(contract, scheduledLines.Length);
        var occurredAtOffset = ToUtcOffset(actor.OccurredAtUtc);

        foreach (var scheduledLine in scheduledLines)
        {
            scheduledLine.Status = (byte)DeferredRevenueScheduleLineStatus.Cancelled;
        }

        contract.Status = (byte)DeferredRevenueContractStatus.Cancelled;
        contract.CancelledByUserId = actor.UserId;
        contract.CancelledAtUtc = occurredAtOffset;

        context.AuditEvents.Add(
            Audit(
                actor,
                ContractCancelledEventType,
                "DeferredRevenueContract",
                contract.Id,
                contract.ContractNo,
                beforeJson,
                DescribeCancellation(contract, scheduledLines.Length, cancelledUnrecognizedBalance, command.Reason)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<DeferredRevenueContractDetail>(
                DeferredRevenueOperationStatus.ConcurrencyConflict,
                DeferredRevenueIssueCodes.ConcurrencyConflict,
                "Deferred revenue contract changed concurrently.");
        }

        var detail = await LoadContractAsync(context, actor.CompanyId, contract.Id, cancellationToken)
            ?? throw new InvalidOperationException("Deferred revenue contract was not found after cancellation.");
        return Success(detail);
    }

    private static async Task<DeferredRevenueContract?> LockContractByCommandIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken) =>
        await context.DeferredRevenueContracts
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DeferredRevenueContract] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [CommandId] = {commandId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<DeferredRevenueContract?> LockContractByIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        long contractId,
        CancellationToken cancellationToken) =>
        await context.DeferredRevenueContracts
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DeferredRevenueContract] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {contractId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<DeferredRevenueScheduleLine?> LockScheduleLineAsync(
        LedgerFlowDbContext context,
        long companyId,
        long contractId,
        long lineId,
        CancellationToken cancellationToken) =>
        await context.DeferredRevenueScheduleLines
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DeferredRevenueScheduleLine] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [DeferredRevenueContractId] = {contractId}
                   AND [Id] = {lineId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<DeferredRevenueScheduleLine[]> LockScheduledLinesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long contractId,
        CancellationToken cancellationToken)
    {
        var scheduledStatus = (byte)DeferredRevenueScheduleLineStatus.Scheduled;
        return await context.DeferredRevenueScheduleLines
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DeferredRevenueScheduleLine] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [DeferredRevenueContractId] = {contractId}
                   AND [Status] = {scheduledStatus}
                 """)
            .ToArrayAsync(cancellationToken);
    }

    private static async Task<PostingPeriodResult> ResolvePostingPeriodAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        var periods = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [StartDate] <= {postingDate}
                   AND [EndDate] >= {postingDate}
                 """)
            .ToArrayAsync(cancellationToken);
        if (periods.Length != 1)
        {
            return new PostingPeriodResult(
                DeferredRevenueOperationStatus.ValidationFailed,
                null,
                new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.ValidationFailed,
                    "Deferred revenue recognition posting date must resolve to exactly one accounting period."));
        }

        var period = periods[0];
        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == companyId && item.Id == period.FiscalYearId,
                cancellationToken);
        if (fiscalYear is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate)
        {
            return new PostingPeriodResult(
                DeferredRevenueOperationStatus.ValidationFailed,
                null,
                new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.ValidationFailed,
                    "Deferred revenue recognition posting date belongs to a closed or invalid fiscal year."));
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            return new PostingPeriodResult(
                DeferredRevenueOperationStatus.PeriodLocked,
                null,
                new DeferredRevenueIssue(
                    DeferredRevenueIssueCodes.PeriodLocked,
                    period.Status == (byte)AccountingPeriodStatus.SoftClosed
                        ? "Deferred revenue recognition posting period is soft-closed."
                        : "Deferred revenue recognition posting period is locked."));
        }

        return new PostingPeriodResult(DeferredRevenueOperationStatus.Success, period, null);
    }

    private static async Task<DeferredRevenueContractDetail?> LoadContractAsync(
        LedgerFlowDbContext context,
        long companyId,
        long contractId,
        CancellationToken cancellationToken)
    {
        var contract = await context.DeferredRevenueContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == companyId && item.Id == contractId,
                cancellationToken);
        if (contract is null)
        {
            return null;
        }

        var lines = (await context.DeferredRevenueScheduleLines
                .AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.DeferredRevenueContractId == contractId)
                .OrderBy(item => item.SequenceNo)
                .ToArrayAsync(cancellationToken))
            .Select(ToLineDetail)
            .ToArray();

        return ToContractDetail(contract, lines);
    }

    private static bool MatchesCreateCommand(
        DeferredRevenueContract existing,
        CreateDeferredRevenueContractCommand command,
        string normalizedContractNo) =>
        string.Equals(existing.ContractNo, normalizedContractNo, StringComparison.Ordinal) &&
        existing.CustomerPartyId == command.CustomerPartyId &&
        existing.CustomerDocumentId == command.CustomerDocumentId &&
        existing.DeferredRevenueAccountId == command.DeferredRevenueAccountId &&
        existing.RevenueAccountId == command.RevenueAccountId &&
        existing.RecognitionMethod == (byte)command.RecognitionMethod &&
        existing.StartDate == command.StartDate &&
        existing.EndDate == command.EndDate &&
        existing.TotalAmount == command.TotalAmount;

    private static DeferredRevenueContractDetail ToContractDetail(
        DeferredRevenueContract contract,
        IReadOnlyList<DeferredRevenueScheduleLineDetail> lines) =>
        new(
            contract.Id,
            contract.ContractNo,
            contract.CustomerPartyId,
            contract.CustomerDocumentId,
            contract.DeferredRevenueAccountId,
            contract.RevenueAccountId,
            (DeferredRevenueRecognitionMethod)contract.RecognitionMethod,
            contract.StartDate,
            contract.EndDate,
            contract.TotalAmount,
            contract.RecognizedAmount,
            (DeferredRevenueContractStatus)contract.Status,
            contract.CommandId,
            contract.Notes,
            contract.CreatedByUserId,
            contract.CreatedAtUtc,
            contract.CancelledByUserId,
            contract.CancelledAtUtc,
            lines,
            contract.RowVersion.ToArray());

    private static DeferredRevenueScheduleLineDetail ToLineDetail(DeferredRevenueScheduleLine line) =>
        new(
            line.Id,
            line.DeferredRevenueContractId,
            line.SequenceNo,
            line.PeriodStartDate,
            line.PeriodEndDate,
            line.RecognitionDate,
            line.Amount,
            (DeferredRevenueScheduleLineStatus)line.Status,
            line.JournalEntryId,
            line.ReversalJournalEntryId,
            line.RecognizedByUserId,
            line.RecognizedAtUtc,
            line.RowVersion.ToArray());

    private static DateTimeOffset ToUtcOffset(DateTime utcDateTime) =>
        new(DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc));

    private static AuditEvent Audit(
        SalesActor actor,
        string eventType,
        string entityType,
        long entityId,
        string? documentNo,
        string? beforeJson,
        string afterJson) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            DocumentNo = documentNo,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = beforeJson,
            AfterJson = afterJson
        };

    private static string DescribeContract(DeferredRevenueContract contract, int lineCount) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"contractNo":"{{contract.ContractNo}}","status":{{contract.Status}},"totalAmount":{{contract.TotalAmount.ToString("0.0000", CultureInfo.InvariantCulture)}},"recognizedAmount":{{contract.RecognizedAmount.ToString("0.0000", CultureInfo.InvariantCulture)}},"lineCount":{{lineCount}}}""");

    private static string DescribeLine(
        DeferredRevenueScheduleLine line,
        decimal contractRecognizedAmount,
        byte contractStatus) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"lineId":{{line.Id}},"sequenceNo":{{line.SequenceNo}},"amount":{{line.Amount.ToString("0.0000", CultureInfo.InvariantCulture)}},"status":{{line.Status}},"journalEntryId":{{(line.JournalEntryId.HasValue ? line.JournalEntryId.Value.ToString(CultureInfo.InvariantCulture) : "null")}},"contractRecognizedAmount":{{contractRecognizedAmount.ToString("0.0000", CultureInfo.InvariantCulture)}},"contractStatus":{{contractStatus}}}""");

    private static string DescribeCancellation(
        DeferredRevenueContract contract,
        int cancelledLineCount,
        decimal cancelledUnrecognizedBalance,
        string? reason) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"contractNo":"{{contract.ContractNo}}","status":{{contract.Status}},"cancelledLineCount":{{cancelledLineCount}},"cancelledUnrecognizedBalance":{{cancelledUnrecognizedBalance.ToString("0.0000", CultureInfo.InvariantCulture)}},"reason":{{(string.IsNullOrWhiteSpace(reason) ? "null" : $"\"{reason.Trim().Replace("\"", "\\\"", StringComparison.Ordinal)}\"")}}}""");

    private static DeferredRevenueResult<T> Success<T>(T value) =>
        new(DeferredRevenueOperationStatus.Success, value, []);

    private static DeferredRevenueResult<T> Failure<T>(
        DeferredRevenueOperationStatus status,
        string code,
        string message) =>
        new(status, default, [new DeferredRevenueIssue(code, message)]);

    private static DeferredRevenueResult<T> NotFound<T>(string message) =>
        Failure<DeferredRevenueContractDetail>(
            DeferredRevenueOperationStatus.NotFound,
            DeferredRevenueIssueCodes.ResourceNotFound,
            message) as DeferredRevenueResult<T>
        ?? Failure<T>(
            DeferredRevenueOperationStatus.NotFound,
            DeferredRevenueIssueCodes.ResourceNotFound,
            message);

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow SQL Server connection string is required.");
        }

        return new LedgerFlowDbContext(
            new DbContextOptionsBuilder<LedgerFlowDbContext>()
                .UseSqlServer(_connectionString)
                .Options);
    }

    private sealed record PostingPeriodResult(
        DeferredRevenueOperationStatus Status,
        AccountingPeriod? Period,
        DeferredRevenueIssue? Issue);
}
