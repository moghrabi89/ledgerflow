using System.Data;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Taxes;

public sealed class EfTaxDocumentStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : ITaxDocumentStore
{
    public const string DocumentPrefix = "TX";

    private static readonly JsonSerializerOptions CommandJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;
    private readonly IFinancialTransactionFaultInjector _faultInjector =
        faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;

    public Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        TaxDocumentActor actor,
        PostTaxDocumentCommand command,
        CancellationToken cancellationToken) =>
        PostCoreAsync(actor, command, null, cancellationToken);

    internal Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostExtendedAsync(
        TaxDocumentActor actor,
        TaxDocumentPostingExtension extension,
        CancellationToken cancellationToken) =>
        PostCoreAsync(actor, null, extension, cancellationToken);

    internal async Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostCoreAsync(
        TaxDocumentActor actor,
        PostTaxDocumentCommand? directCommand,
        TaxDocumentPostingExtension? extension,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (extension is null)
        {
            ArgumentNullException.ThrowIfNull(directCommand);
            ArgumentNullException.ThrowIfNull(directCommand.Lines);
        }

        var commandId = extension?.CommandId ?? directCommand!.CommandId;
        var requestHash = extension?.RequestHash ?? TaxDocumentCommandHash.ForPost(directCommand!);
        var commandType = extension?.CommandType ?? FinancialCommandTypes.PostTaxDocument;
        var targetEntityType = extension?.TargetEntityType ?? FinancialCommandTargetTypes.JournalEntry;
        var expectedTargetEntityId = extension?.TargetEntityId;

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingCommand(
                existingCommand,
                requestHash,
                commandType,
                targetEntityType,
                expectedTargetEntityId);
        }

        PostTaxDocumentCommand command;
        if (extension is not null)
        {
            var prepared = await extension.PrepareCommandAsync(context, cancellationToken);
            if (prepared.Status != TaxDocumentOperationStatus.Success || prepared.Value is null)
            {
                return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    prepared.Status,
                    null,
                    prepared.Issues);
            }

            command = prepared.Value;
        }
        else
        {
            command = directCommand!;
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return Failure(
                TaxDocumentOperationStatus.NotFound,
                TaxDocumentIssueCodes.ResourceNotFound,
                "The authenticated company was not found.");
        }

        var baseCurrency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Code == company.BaseCurrencyCode,
                cancellationToken);
        if (baseCurrency is null || !baseCurrency.IsActive)
        {
            return Failure(
                TaxDocumentOperationStatus.ValidationFailed,
                TaxDocumentIssueCodes.TaxConfigurationInvalid,
                "The company base currency must exist and be active before tax documents can be posted.");
        }

        var period = await ResolvePostingPeriodAsync(context, actor.CompanyId, command.PostingDate, cancellationToken);
        if (period.Issue is not null)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(period.Status, null, [period.Issue]);
        }

        var controls = await TaxCompliancePersistence.EvaluatePostingControlsAsync(
            context,
            actor.CompanyId,
            command.PostingDate,
            actor.OccurredAtUtc,
            cancellationToken);
        if (controls.Issue is not null)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(controls.Status, null, [controls.Issue]);
        }

        var taxCodeIds = command.Lines.Select(line => line.TaxCodeId).Distinct().ToArray();
        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var missingOrInactive = taxCodeIds
            .Where(id => !taxCodes.TryGetValue(id, out var code) || !code.IsActive)
            .ToArray();
        if (missingOrInactive.Length > 0)
        {
            return Failure(
                TaxDocumentOperationStatus.ValidationFailed,
                TaxDocumentIssueCodes.TaxConfigurationInvalid,
                "Every tax document line must reference an active tax code of the authenticated company.");
        }

        var rateVersionRecords = await context.TaxRateVersions
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.TaxCodeId))
            .ToArrayAsync(cancellationToken);
        var rateVersionIds = rateVersionRecords.ToDictionary(
            item => (item.TaxCodeId, item.Version),
            item => item.Id);
        var rateVersions = rateVersionRecords
            .GroupBy(item => item.TaxCodeId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TaxRateVersion>)group
                    .Select(item => ToDomain(taxCodes[item.TaxCodeId].Code, item))
                    .ToArray());

        var accountIds = command.Lines
            .Select(line => line.AccountId)
            .Append(command.CounterpartyAccountId)
            .Concat(taxCodes.Values
                .Where(code => code.TaxAccountId.HasValue)
                .Select(code => code.TaxAccountId.GetValueOrDefault()))
            .Distinct()
            .ToArray();
        var accounts = await context.Accounts
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && accountIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var accountIssues = await ValidateAccountsAsync(
            context,
            actor.CompanyId,
            command,
            taxCodes,
            accounts,
            cancellationToken);
        if (accountIssues.Count > 0)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                accountIssues);
        }

        var definition = new TaxDocumentDefinition(
            command.Direction,
            command.AdjustmentKind,
            command.PricingBasis,
            command.TaxPointDate,
            command.OriginalTaxPointDate,
            new CurrencyDefinition(baseCurrency.Code, baseCurrency.Scale),
            command.CounterpartyAccountId,
            command.CounterpartyPartyId,
            command.Lines
                .Select(line =>
                {
                    var code = taxCodes[line.TaxCodeId];
                    return new TaxDocumentLineDefinition(
                        line.LineNo,
                        line.AccountId,
                        ToDomain(code),
                        rateVersions.TryGetValue(code.Id, out var versions) ? versions : [],
                        code.TaxAccountId,
                        line.Amount,
                        NormalizeOptional(line.Description));
                })
                .ToArray());

        var evaluation = TaxDocumentComposer.Compose(definition);
        if (!evaluation.IsValid)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                evaluation.Errors
                    .Select(error => new TaxDocumentIssue(TaxDocumentIssueCodes.ValidationFailed, error))
                    .ToArray());
        }

        var composition = evaluation.Composition!;
        var dimensionIssues = await ValidateDimensionPoliciesAsync(
            context,
            actor.CompanyId,
            command.PostingDate,
            composition.JournalLines.Select(line => line.AccountId).Distinct().ToArray(),
            cancellationToken);
        if (dimensionIssues.Count > 0)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                dimensionIssues);
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var postingPeriod = period.Period!;
        var journalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            actor.CompanyId,
            postingPeriod.FiscalYearId,
            FinancialDocumentType.TaxDocument,
            DocumentPrefix,
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var description = command.Description.Trim();
        var referenceNo = NormalizeOptional(command.ReferenceNo);
        var journal = new JournalEntry
        {
            CompanyId = actor.CompanyId,
            JournalNo = journalNo,
            JournalType = (byte)JournalType.TaxDocument,
            DocumentDate = command.DocumentDate,
            PostingDate = command.PostingDate,
            FiscalYearId = postingPeriod.FiscalYearId,
            AccountingPeriodId = postingPeriod.Id,
            ReferenceNo = referenceNo,
            Description = description,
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

        var journalLines = composition.JournalLines
            .Select(line => new JournalEntryLine
            {
                CompanyId = actor.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                PartyId = line.PartyId,
                Debit = line.Debit,
                Credit = line.Credit,
                Description = line.Description ?? description,
                ReferenceNo = referenceNo,
                CreatedAtUtc = actor.OccurredAtUtc
            })
            .ToArray();
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = composition.TotalDebit;
        journal.TotalCredit = composition.TotalCredit;
        journal.PostedByUserId = actor.UserId;
        journal.PostedAtUtc = actor.OccurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        var lineIdByNumber = journalLines.ToDictionary(line => line.LineNo, line => line.Id);
        var taxCodeIdByLine = command.Lines.ToDictionary(line => line.LineNo, line => line.TaxCodeId);
        context.JournalLineTaxFacts.AddRange(
            composition.TaxFacts.Select(fact => new JournalLineTaxFact
            {
                CompanyId = actor.CompanyId,
                JournalEntryLineId = lineIdByNumber[fact.JournalLineNo],
                TaxCodeId = taxCodeIdByLine[fact.SourceLineNo],
                TaxRateVersionId = rateVersionIds[(taxCodeIdByLine[fact.SourceLineNo], fact.Result.RateVersion)],
                AdjustmentKind = (byte)fact.Result.AdjustmentKind,
                PricingBasis = (byte)fact.Result.PricingBasis,
                TaxPointDate = fact.Result.TaxPointDate,
                RateDate = fact.Result.RateDate,
                CurrencyCode = fact.Result.CurrencyCode,
                NetAmount = fact.Result.NetAmount,
                TaxAmount = fact.Result.TaxAmount,
                RecoverableTaxAmount = fact.Result.RecoverableTaxAmount,
                NonRecoverableTaxAmount = fact.Result.NonRecoverableTaxAmount,
                CreatedAtUtc = actor.OccurredAtUtc
            }));
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var outcome = new TaxDocumentPostOutcomeSnapshot(
            journal.Id,
            journal.JournalNo,
            journal.PostingDate,
            composition.TotalDebit,
            composition.TotalCredit,
            composition.NetAmount,
            composition.TaxAmount,
            composition.GrossAmount,
            composition.TaxFacts.Count,
            actor.UserId,
            actor.OccurredAtUtc);
        var afterJson = JsonSerializer.Serialize(
            new
            {
                journalEntryId = journal.Id,
                journalNo = journal.JournalNo,
                direction = command.Direction.ToString(),
                adjustmentKind = command.AdjustmentKind.ToString(),
                pricingBasis = command.PricingBasis.ToString(),
                taxPointDate = command.TaxPointDate,
                originalTaxPointDate = command.OriginalTaxPointDate,
                netAmount = composition.NetAmount,
                taxAmount = composition.TaxAmount,
                grossAmount = composition.GrossAmount,
                taxFactCount = composition.TaxFacts.Count
            },
            CommandJsonOptions);

        context.AuditEvents.AddRange(
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = extension?.SourceEventType ?? "TAX_DOCUMENT_POSTED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = journal.Id,
                DocumentNo = journal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                AfterJson = afterJson,
                PayloadHash = requestHash
            },
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = "JOURNAL_POSTED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = journal.Id,
                DocumentNo = journal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                AfterJson = afterJson,
                PayloadHash = requestHash
            });

        if (extension is not null)
        {
            var sourceIssue = await extension.CompleteSourceAsync(context, journal.Id, composition, cancellationToken);
            if (sourceIssue is not null)
            {
                return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    TaxDocumentOperationStatus.LifecycleConflict,
                    null,
                    [sourceIssue]);
            }
        }

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = actor.CompanyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = expectedTargetEntityId ?? journal.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            ResultPayloadJson = JsonSerializer.Serialize(outcome, CommandJsonOptions),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            CompletedAtUtc = actor.OccurredAtUtc
        });
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            outcome,
            []);
    }

    public Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        TaxDocumentActor actor,
        long journalEntryId,
        ReverseTaxDocumentCommand command,
        CancellationToken cancellationToken) =>
        ReverseCoreAsync(actor, journalEntryId, command, null, cancellationToken);

    internal Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseExtendedAsync(
        TaxDocumentActor actor,
        ReverseTaxDocumentCommand command,
        TaxDocumentReversalExtension extension,
        CancellationToken cancellationToken) =>
        ReverseCoreAsync(actor, 0, command, extension, cancellationToken);

    internal async Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseCoreAsync(
        TaxDocumentActor actor,
        long directJournalEntryId,
        ReverseTaxDocumentCommand command,
        TaxDocumentReversalExtension? extension,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var requestHash = extension?.RequestHash ?? TaxDocumentCommandHash.ForReversal(directJournalEntryId, command);
        var commandType = extension?.CommandType ?? FinancialCommandTypes.ReverseTaxDocument;
        var targetEntityType = extension?.TargetEntityType ?? FinancialCommandTargetTypes.JournalEntry;
        var targetEntityId = extension?.TargetEntityId ?? directJournalEntryId;
        var reason = command.Reason.Trim();

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingReversalCommand(
                existingCommand,
                targetEntityType,
                targetEntityId,
                requestHash,
                commandType);
        }

        long journalEntryId;
        if (extension is not null)
        {
            var prepared = await extension.PrepareJournalAsync(context, cancellationToken);
            if (prepared.Status != TaxDocumentOperationStatus.Success || prepared.Value is not { } resolvedJournalId)
            {
                return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                    prepared.Status,
                    null,
                    prepared.Issues);
            }

            journalEntryId = resolvedJournalId;
        }
        else
        {
            journalEntryId = directJournalEntryId;
            if (await context.SupplierDocuments
                .AsNoTracking()
                .AnyAsync(
                    document => document.CompanyId == actor.CompanyId && document.JournalEntryId == journalEntryId,
                    cancellationToken))
            {
                return Failure<TaxDocumentReversalOutcomeSnapshot>(
                    TaxDocumentOperationStatus.LifecycleConflict,
                    TaxDocumentIssueCodes.OwnedBySupplierDocument,
                    "A supplier-document Journal must be reversed through the Purchasing supplier-document workflow.");
            }

            if (await context.CustomerDocuments
                .AsNoTracking()
                .AnyAsync(
                    document => document.CompanyId == actor.CompanyId && document.JournalEntryId == journalEntryId,
                    cancellationToken))
            {
                return Failure<TaxDocumentReversalOutcomeSnapshot>(
                    TaxDocumentOperationStatus.LifecycleConflict,
                    TaxDocumentIssueCodes.OwnedByCustomerDocument,
                    "A customer-document Journal must be reversed through the Sales customer-document workflow.");
            }
        }

        var period = await ResolvePostingPeriodAsync(context, actor.CompanyId, command.PostingDate, cancellationToken);
        if (period.Issue is not null)
        {
            return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(period.Status, null, [period.Issue]);
        }

        var controls = await TaxCompliancePersistence.EvaluatePostingControlsAsync(
            context,
            actor.CompanyId,
            command.PostingDate,
            actor.OccurredAtUtc,
            cancellationToken);
        if (controls.Issue is not null)
        {
            return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(controls.Status, null, [controls.Issue]);
        }

        var postingPeriod = period.Period!;
        var commandExecution = new CommandExecution
        {
            CompanyId = actor.CompanyId,
            CommandId = command.CommandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            actor.CompanyId,
            journalEntryId,
            actor.UserId,
            actor.OccurredAtUtc,
            command.PostingDate,
            postingPeriod.FiscalYearId,
            postingPeriod.Id,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.TaxDocument,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            cancellationToken: cancellationToken);
        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? throw new InvalidOperationException("Tax document reversal failure did not include an issue.");
            var sourceInvalid = string.Equals(
                issue.Code,
                JournalIssueCodes.JournalReversalSourceInvalid,
                StringComparison.Ordinal);
            return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                reversalResult.Status switch
                {
                    FinancialReversalPersistenceStatus.NotFound => TaxDocumentOperationStatus.NotFound,
                    FinancialReversalPersistenceStatus.LifecycleConflict => TaxDocumentOperationStatus.LifecycleConflict,
                    FinancialReversalPersistenceStatus.ValidationFailed => TaxDocumentOperationStatus.ValidationFailed,
                    FinancialReversalPersistenceStatus.PeriodLocked => TaxDocumentOperationStatus.PeriodLocked,
                    _ => throw new InvalidOperationException("Unknown tax document reversal persistence status.")
                },
                null,
                [
                    sourceInvalid
                        ? new TaxDocumentIssue(
                            TaxDocumentIssueCodes.ReversalSourceInvalid,
                            "Only a posted, unreversed tax document Journal can be reversed through the tax document workflow.")
                        : new TaxDocumentIssue(issue.Code, issue.Message)
                ]);
        }

        var write = reversalResult.Write
            ?? throw new InvalidOperationException("Successful tax document reversal did not return a write model.");
        await context.SaveChangesAsync(cancellationToken);

        var originalLineNumbers = await context.JournalEntryLines
            .AsNoTracking()
            .Where(line => line.CompanyId == actor.CompanyId && line.JournalEntryId == journalEntryId)
            .ToDictionaryAsync(line => line.Id, line => line.LineNo, cancellationToken);
        var originalLineIds = originalLineNumbers.Keys.ToArray();
        var originalFacts = await context.JournalLineTaxFacts
            .AsNoTracking()
            .Where(fact => fact.CompanyId == actor.CompanyId && originalLineIds.Contains(fact.JournalEntryLineId))
            .OrderBy(fact => fact.Id)
            .ToArrayAsync(cancellationToken);
        if (originalFacts.Length == 0)
        {
            return Failure<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                TaxDocumentIssueCodes.ReversalSourceInvalid,
                "The tax document Journal has no tax evidence to reverse.");
        }

        var reversalLineIdByNumber = write.ReversalLines.ToDictionary(line => line.LineNo, line => line.Id);
        context.JournalLineTaxFacts.AddRange(
            originalFacts.Select(fact => new JournalLineTaxFact
            {
                CompanyId = actor.CompanyId,
                JournalEntryLineId = reversalLineIdByNumber[originalLineNumbers[fact.JournalEntryLineId]],
                TaxCodeId = fact.TaxCodeId,
                TaxRateVersionId = fact.TaxRateVersionId,
                AdjustmentKind = fact.AdjustmentKind,
                PricingBasis = fact.PricingBasis,
                TaxPointDate = fact.TaxPointDate,
                RateDate = fact.RateDate,
                CurrencyCode = fact.CurrencyCode,
                NetAmount = fact.NetAmount,
                TaxAmount = fact.TaxAmount,
                RecoverableTaxAmount = fact.RecoverableTaxAmount,
                NonRecoverableTaxAmount = fact.NonRecoverableTaxAmount,
                ReversalOfTaxFactId = fact.Id,
                CreatedAtUtc = actor.OccurredAtUtc
            }));
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var original = write.OriginalJournal;
        var reversal = write.ReversalJournal;
        var outcome = new TaxDocumentReversalOutcomeSnapshot(
            original.Id,
            original.JournalNo ?? throw new InvalidOperationException("Original tax document Journal number is missing."),
            reversal.Id,
            reversal.JournalNo ?? throw new InvalidOperationException("Tax document reversal Journal number was not allocated."),
            command.PostingDate,
            write.TotalDebit,
            write.TotalCredit,
            originalFacts.Length,
            reason,
            actor.UserId,
            actor.OccurredAtUtc);
        var afterJson = JsonSerializer.Serialize(
            new
            {
                originalJournalEntryId = original.Id,
                originalJournalNo = original.JournalNo,
                reversalJournalEntryId = reversal.Id,
                reversalJournalNo = reversal.JournalNo,
                postingDate = command.PostingDate,
                totalDebit = write.TotalDebit,
                totalCredit = write.TotalCredit,
                taxFactCount = originalFacts.Length,
                reason
            },
            CommandJsonOptions);

        context.AuditEvents.AddRange(
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = extension?.SourceEventType ?? "TAX_DOCUMENT_REVERSED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = original.Id,
                DocumentNo = reversal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                Reason = reason,
                AfterJson = afterJson,
                PayloadHash = requestHash
            },
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = "JOURNAL_REVERSED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = reversal.Id,
                DocumentNo = reversal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                Reason = reason,
                AfterJson = afterJson,
                PayloadHash = requestHash
            });

        if (extension is not null)
        {
            var sourceIssue = await extension.CompleteSourceAsync(context, reversal.Id, cancellationToken);
            if (sourceIssue is not null)
            {
                return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                    TaxDocumentOperationStatus.LifecycleConflict,
                    null,
                    [sourceIssue]);
            }
        }

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(outcome, CommandJsonOptions);
        commandExecution.CompletedAtUtc = actor.OccurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            outcome,
            []);
    }

    private static async Task<List<TaxDocumentIssue>> ValidateAccountsAsync(
        LedgerFlowDbContext context,
        long companyId,
        PostTaxDocumentCommand command,
        Dictionary<long, TaxCodeRecord> taxCodes,
        Dictionary<long, Account> accounts,
        CancellationToken cancellationToken)
    {
        var issues = new List<TaxDocumentIssue>();

        foreach (var line in command.Lines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account) || !IsPlainPostingAccount(account))
            {
                issues.Add(new TaxDocumentIssue(
                    TaxDocumentIssueCodes.AccountInvalid,
                    "Tax document line accounts must be active non-control posting accounts without Party, cash or bank tracking.",
                    line.LineNo));
            }

            var taxCode = taxCodes[line.TaxCodeId];
            if (taxCode.TaxAccountId is { } taxAccountId &&
                (!accounts.TryGetValue(taxAccountId, out var taxAccount) || !IsPlainPostingAccount(taxAccount)))
            {
                issues.Add(new TaxDocumentIssue(
                    TaxDocumentIssueCodes.TaxConfigurationInvalid,
                    $"Tax code {taxCode.Code} must post to an active non-control posting account.",
                    line.LineNo));
            }
        }

        if (!accounts.TryGetValue(command.CounterpartyAccountId, out var counterparty) ||
            !counterparty.IsActive ||
            !counterparty.IsPostingAccount)
        {
            issues.Add(new TaxDocumentIssue(
                TaxDocumentIssueCodes.AccountInvalid,
                "The tax document counterparty account must be an active posting account."));
            return issues;
        }

        var requiredRole = RequiredPartyRole(counterparty);
        if (requiredRole == PartyRoleRequirement.None)
        {
            if (command.CounterpartyPartyId is not null)
            {
                issues.Add(new TaxDocumentIssue(
                    TaxDocumentIssueCodes.AccountInvalid,
                    "The tax document counterparty account does not accept a Party."));
            }

            return issues;
        }

        if (command.CounterpartyPartyId is not { } partyId)
        {
            issues.Add(new TaxDocumentIssue(
                TaxDocumentIssueCodes.AccountInvalid,
                "The tax document counterparty account requires a Party."));
            return issues;
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == partyId, cancellationToken);
        if (party is null || !party.IsActive || !IsPartyRoleAllowed(requiredRole, (PartyType)party.PartyType))
        {
            issues.Add(new TaxDocumentIssue(
                TaxDocumentIssueCodes.AccountInvalid,
                "The tax document counterparty Party must be active and compatible with the counterparty account."));
        }

        return issues;
    }

    private static async Task<List<TaxDocumentIssue>> ValidateDimensionPoliciesAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        long[] accountIds,
        CancellationToken cancellationToken)
    {
        var policies = (await context.DimensionPolicies
                .AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.IsActive &&
                    item.EffectiveFrom <= postingDate &&
                    (item.EffectiveTo == null || item.EffectiveTo >= postingDate))
                .ToArrayAsync(cancellationToken))
            .Select(item => new DimensionPolicyDefinition(
                (DimensionPolicyTargetType)item.TargetType,
                item.AccountId,
                item.DocumentType is { } documentType ? (FinancialDocumentType)documentType : null,
                (OrganizationalDimensionType)item.DimensionType,
                (DimensionRequirement)item.Requirement,
                item.EffectiveFrom,
                item.EffectiveTo,
                item.IsActive))
            .ToArray();

        var issues = new List<TaxDocumentIssue>();
        foreach (var accountId in accountIds)
        {
            foreach (var dimensionType in Enum.GetValues<OrganizationalDimensionType>())
            {
                if (OrganizationalDimensionRules.ResolveRequirement(
                        dimensionType,
                        accountId,
                        FinancialDocumentType.TaxDocument,
                        postingDate,
                        policies) == DimensionRequirement.Required)
                {
                    issues.Add(new TaxDocumentIssue(
                        TaxDocumentIssueCodes.DimensionRequired,
                        $"A required {dimensionType} dimension policy applies to account {accountId}; tax documents do not carry dimension assignments in this release."));
                }
            }
        }

        return issues;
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
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.ValidationFailed,
                    "Tax document posting date must resolve to exactly one accounting period."));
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
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.ValidationFailed,
                    "Tax document posting date belongs to a closed or invalid fiscal year."));
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            return new PostingPeriodResult(
                TaxDocumentOperationStatus.PeriodLocked,
                null,
                new TaxDocumentIssue(
                    TaxDocumentIssueCodes.PeriodLocked,
                    period.Status == (byte)AccountingPeriodStatus.SoftClosed
                        ? "Tax document posting period is soft-closed."
                        : "Tax document posting period is locked."));
        }

        return new PostingPeriodResult(TaxDocumentOperationStatus.Success, period, null);
    }

    private static TaxDocumentResult<TaxDocumentPostOutcomeSnapshot> ResolveExistingCommand(
        CommandExecution command,
        byte[] requestHash,
        string commandType,
        string targetEntityType,
        long? expectedTargetEntityId)
    {
        if (!string.Equals(command.CommandType, commandType, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, targetEntityType, StringComparison.Ordinal) ||
            (expectedTargetEntityId is { } targetId && command.TargetEntityId != targetId) ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure(
                TaxDocumentOperationStatus.CommandConflict,
                TaxDocumentIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different tax document material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure(
                TaxDocumentOperationStatus.CommandConflict,
                TaxDocumentIssueCodes.LifecycleConflict,
                "The existing tax document command does not contain a completed outcome.");
        }

        var outcome = JsonSerializer.Deserialize<TaxDocumentPostOutcomeSnapshot>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted tax document outcome is invalid.");
        return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            outcome,
            []);
    }

    private static TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot> ResolveExistingReversalCommand(
        CommandExecution command,
        string targetEntityType,
        long targetEntityId,
        byte[] requestHash,
        string commandType)
    {
        if (!string.Equals(command.CommandType, commandType, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, targetEntityType, StringComparison.Ordinal) ||
            command.TargetEntityId != targetEntityId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.CommandConflict,
                TaxDocumentIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different tax document reversal material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.CommandConflict,
                TaxDocumentIssueCodes.LifecycleConflict,
                "The existing tax document reversal command does not contain a completed outcome.");
        }

        var outcome = JsonSerializer.Deserialize<TaxDocumentReversalOutcomeSnapshot>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted tax document reversal outcome is invalid.");
        return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
            TaxDocumentOperationStatus.Success,
            outcome,
            []);
    }

    private static TaxCodeDefinition ToDomain(TaxCodeRecord record) =>
        new(
            record.Code,
            (TaxFlowDirection)record.Direction,
            (TaxTreatment)record.Treatment,
            (TaxSupplyLocation)record.SupplyLocation);

    private static TaxRateVersion ToDomain(string taxCode, TaxRateVersionRecord record) =>
        new(
            taxCode,
            record.Version,
            record.EffectiveFrom,
            record.EffectiveTo,
            record.RatePercent,
            record.RecoverablePercent,
            (TaxRuleVersionStatus)record.Status,
            record.Source,
            record.SourceReference);

    private static bool IsPlainPostingAccount(Account account) =>
        account.IsActive &&
        account.IsPostingAccount &&
        !account.IsControlAccount &&
        !account.RequiresParty &&
        !account.IsCashAccount &&
        !account.IsBankAccount;

    private static PartyRoleRequirement RequiredPartyRole(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement
                : PartyRoleRequirement.None;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable => PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsPayable => PartyRoleRequirement.SupplierOrBoth,
            _ => PartyRoleRequirement.None
        };
    }

    private static bool IsPartyRoleAllowed(PartyRoleRequirement requirement, PartyType partyType) =>
        requirement switch
        {
            PartyRoleRequirement.CustomerOrBoth => partyType is PartyType.Customer or PartyType.Both,
            PartyRoleRequirement.SupplierOrBoth => partyType is PartyType.Supplier or PartyType.Both,
            PartyRoleRequirement.AnyParty => true,
            _ => false
        };

    private static TaxDocumentResult<TaxDocumentPostOutcomeSnapshot> Failure(
        TaxDocumentOperationStatus status,
        string code,
        string message) =>
        Failure<TaxDocumentPostOutcomeSnapshot>(status, code, message);

    private static TaxDocumentResult<T> Failure<T>(
        TaxDocumentOperationStatus status,
        string code,
        string message)
        where T : class =>
        new(status, null, [new TaxDocumentIssue(code, message)]);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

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
        TaxDocumentOperationStatus Status,
        AccountingPeriod? Period,
        TaxDocumentIssue? Issue);
}

internal sealed record TaxDocumentPostingExtension(
    Guid CommandId,
    string CommandType,
    string SourceEventType,
    string TargetEntityType,
    long TargetEntityId,
    byte[] RequestHash,
    Func<LedgerFlowDbContext, CancellationToken, Task<TaxDocumentResult<PostTaxDocumentCommand>>> PrepareCommandAsync,
    Func<LedgerFlowDbContext, long, TaxDocumentComposition, CancellationToken, Task<TaxDocumentIssue?>> CompleteSourceAsync);

internal sealed record TaxDocumentReversalExtension(
    string CommandType,
    string SourceEventType,
    string TargetEntityType,
    long TargetEntityId,
    byte[] RequestHash,
    Func<LedgerFlowDbContext, CancellationToken, Task<TaxDocumentResult<long?>>> PrepareJournalAsync,
    Func<LedgerFlowDbContext, long, CancellationToken, Task<TaxDocumentIssue?>> CompleteSourceAsync);
