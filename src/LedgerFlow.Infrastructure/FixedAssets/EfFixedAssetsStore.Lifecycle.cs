using System.Buffers.Binary;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FixedAssets;

public sealed partial class EfFixedAssetsStore
{
    public async Task<FixedAssetTransferRecord> TransferAssetAsync(
        long companyId,
        long assetId,
        DateOnly transferDate,
        string? toLocation,
        string? toCustodianName,
        long? toBranchId,
        long? toDepartmentId,
        long? toCostCenterId,
        long? toProjectId,
        string notes,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (commandId.HasValue && commandId.Value == Guid.Empty)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (commandId.HasValue)
        {
            var requestHash = ComputeRequestHash(
                $"{CommandTypeTransferAsset}|{companyId}|{assetId}|{transferDate:yyyy-MM-dd}|{toLocation}|{toCustodianName}|{toBranchId}|{toDepartmentId}|{toCostCenterId}|{toProjectId}|{notes}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId.Value,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                return await context.FixedAssetTransfers
                    .AsNoTracking()
                    .SingleAsync(t => t.CompanyId == companyId && t.Id == existingCommand.TargetEntityId!.Value, cancellationToken);
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId.Value,
                CommandType = CommandTypeTransferAsset,
                TargetEntityType = TargetTypeAssetTransfer,
                TargetEntityId = null,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc.UtcDateTime
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);
        context.Entry(asset).Property(a => a.RowVersion).OriginalValue = expectedRowVersion;

        var transferValidation = new FixedAssetTransferRequest(
            AssetStatus: (FixedAssetStatus)asset.Status,
            InServiceDate: asset.InServiceDate,
            TransferDate: transferDate,
            CurrentBranchId: asset.BranchId.HasValue ? ToDeterministicGuid(asset.BranchId.Value) : null,
            TargetBranchId: toBranchId.HasValue ? ToDeterministicGuid(toBranchId.Value) : null,
            CurrentCostCenterId: asset.CostCenterId.HasValue ? ToDeterministicGuid(asset.CostCenterId.Value) : null,
            TargetCostCenterId: toCostCenterId.HasValue ? ToDeterministicGuid(toCostCenterId.Value) : null,
            CurrentProjectId: asset.ProjectId.HasValue ? ToDeterministicGuid(asset.ProjectId.Value) : null,
            TargetProjectId: toProjectId.HasValue ? ToDeterministicGuid(toProjectId.Value) : null,
            CurrentDepartmentId: asset.DepartmentId.HasValue ? ToDeterministicGuid(asset.DepartmentId.Value) : null,
            TargetDepartmentId: toDepartmentId.HasValue ? ToDeterministicGuid(toDepartmentId.Value) : null,
            CurrentLocation: asset.Location,
            TargetLocation: toLocation,
            CurrentCustodian: asset.Custodian,
            TargetCustodian: toCustodianName);
        FixedAssetMasterRules.EnsureValidTransfer(transferValidation);

        var transfer = new FixedAssetTransferRecord
        {
            CompanyId = companyId,
            FixedAssetId = asset.Id,
            TransferDate = transferDate,
            FromBranchId = asset.BranchId,
            ToBranchId = toBranchId,
            FromDepartmentId = asset.DepartmentId,
            ToDepartmentId = toDepartmentId,
            FromCostCenterId = asset.CostCenterId,
            ToCostCenterId = toCostCenterId,
            FromProjectId = asset.ProjectId,
            ToProjectId = toProjectId,
            FromLocation = asset.Location,
            ToLocation = toLocation,
            FromCustodian = asset.Custodian,
            ToCustodian = toCustodianName,
            Reason = notes,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.FixedAssetTransfers.Add(transfer);

        asset.BranchId = toBranchId;
        asset.DepartmentId = toDepartmentId;
        asset.CostCenterId = toCostCenterId;
        asset.ProjectId = toProjectId;
        asset.Location = toLocation;
        asset.Custodian = toCustodianName;
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        if (commandExecution is not null)
        {
            commandExecution.TargetEntityId = transfer.Id;
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = occurredAtUtc.UtcDateTime;
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_TRANSFERRED",
            EntityType = "FixedAssetTransfer",
            EntityId = transfer.Id,
            DocumentNo = asset.AssetCode,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = notes
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return transfer;
    }

    public async Task<FixedAssetDisposalRecord> DisposeAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly disposalDate,
        AssetDisposalKind disposalKind,
        decimal proceedsBase,
        long? proceedsAccountId,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeDisposeAsset}|{companyId}|{assetId}|{disposalDate:yyyy-MM-dd}|{(byte)disposalKind}|{proceedsBase.ToString(CultureInfo.InvariantCulture)}|{proceedsAccountId}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetDisposals
                .AsNoTracking()
                .SingleAsync(
                    d => d.CompanyId == companyId && d.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);

        var calc = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: (FixedAssetStatus)asset.Status,
                DisposalKind: disposalKind,
                InServiceDate: asset.InServiceDate,
                DisposalDate: disposalDate,
                AcquisitionCostBase: asset.AcquisitionCostBase,
                AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                ProceedsBase: proceedsBase,
                BaseCurrencyScale: baseCurrencyScale));

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            disposalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeDisposeAsset,
            TargetEntityType = TargetTypeDisposal,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var disposalNumber = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetDisposal,
            "FDS",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = disposalNumber,
            JournalType = (byte)JournalType.FixedAssetDisposal,
            DocumentDate = disposalDate,
            PostingDate = disposalDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = $"Disposal ({disposalKind}) of {asset.AssetCode}: {reason}",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = new List<JournalEntryLine>(calc.Legs.Count);
        var lineNo = 1;
        foreach (var leg in calc.Legs)
        {
            var accountId = leg.Role switch
            {
                AssetDisposalLegRole.ProceedsReceivableOrCash => proceedsAccountId
                    ?? throw new FixedAssetDomainException(
                        AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                        "Proceeds GL account is required when disposal proceeds are greater than zero."),
                AssetDisposalLegRole.AccumulatedDepreciationDerecognition => category.AccumulatedDepreciationAccountId,
                AssetDisposalLegRole.DisposalLoss => category.DisposalLossAccountId,
                AssetDisposalLegRole.AssetCostDerecognition => category.AssetCostAccountId,
                AssetDisposalLegRole.DisposalGain => category.DisposalGainAccountId,
                _ => throw new FixedAssetDomainException(
                    AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                    $"Unsupported disposal journal leg role '{leg.Role}'.")
            };

            journalLines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = lineNo++,
                AccountId = accountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = leg.IsDebit ? leg.AmountBase : 0m,
                Credit = leg.IsDebit ? 0m : leg.AmountBase,
                Description = $"{leg.Role} - {asset.AssetCode}",
                ReferenceNo = disposalNumber,
                CreatedAtUtc = occurredUtc
            });
        }
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calc.TotalDebitBase;
        journal.TotalCredit = calc.TotalCreditBase;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        var disposal = new FixedAssetDisposalRecord
        {
            CompanyId = companyId,
            DisposalNumber = disposalNumber,
            FixedAssetId = asset.Id,
            DisposalKind = (byte)disposalKind,
            DisposalDate = disposalDate,
            AcquisitionCostBase = calc.AcquisitionCostBase,
            AccumulatedDepreciationBase = calc.AccumulatedDepreciationBase,
            NetBookValueBase = calc.NetBookValueBase,
            ProceedsBase = calc.ProceedsBase,
            GainOrLossBase = calc.GainOrLossBase,
            ProceedsAccountId = proceedsAccountId,
            JournalEntryId = journal.Id,
            Status = (byte)FixedAssetDisposalStatus.Posted,
            Notes = reason,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = occurredAtUtc
        };
        context.FixedAssetDisposals.Add(disposal);

        asset.Status = (byte)FixedAssetStatus.Disposed;
        asset.DisposedDate = disposalDate;
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        commandExecution.TargetEntityId = disposal.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DISPOSED",
            EntityType = TargetTypeDisposal,
            EntityId = disposal.Id,
            DocumentNo = disposal.DisposalNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return disposal;
    }

    public async Task<FixedAssetDisposalRecord> ReverseDisposalAsync(
        long companyId,
        long disposalId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseDisposal}|{companyId}|{disposalId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetDisposals
                .AsNoTracking()
                .SingleAsync(
                    d => d.CompanyId == companyId && d.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var disposal = await context.FixedAssetDisposals
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetDisposal] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {disposalId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (disposal is null)
        {
            throw new FixedAssetDomainException(
                DisposalNotFoundErrorCode,
                $"Fixed asset disposal {disposalId} was not found.");
        }

        EnsureRowVersionMatches(disposal.RowVersion, expectedRowVersion, TargetTypeDisposal);

        if ((FixedAssetDisposalStatus)disposal.Status != FixedAssetDisposalStatus.Posted)
        {
            throw new FixedAssetDomainException(
                DisposalNotPostedErrorCode,
                $"Fixed asset disposal '{disposal.DisposalNumber}' is not in Posted status.");
        }

        var asset = await LockFixedAssetAsync(context, companyId, disposal.FixedAssetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {disposal.FixedAssetId} was not found.");
        }

        if ((FixedAssetStatus)asset.Status != FixedAssetStatus.Disposed)
        {
            throw new FixedAssetDomainException(
                AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' is not in Disposed status.");
        }

        if (!disposal.JournalEntryId.HasValue)
        {
            throw new FixedAssetDomainException(
                ReversalFailedErrorCode,
                $"Fixed asset disposal '{disposal.DisposalNumber}' does not have a journal entry to reverse.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseDisposal,
            TargetEntityType = TargetTypeDisposal,
            TargetEntityId = disposal.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            disposal.JournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: null,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: true,
            rejectFixedAssetLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue(ReversalFailedErrorCode, "Failed to reverse fixed asset disposal journal.");
            throw new FixedAssetDomainException(issue.Code, issue.Message);
        }

        // Only update governed reversal columns so TR_FixedAssetDisposal_ImmutablePosted permits the transition.
        disposal.Status = (byte)FixedAssetDisposalStatus.Reversed;
        disposal.ReversalJournalEntryId = reversalResult.Write!.ReversalJournal.Id;
        disposal.ReversalReason = reason;
        disposal.ReversedByUserId = userId;
        disposal.ReversedAtUtc = occurredAtUtc;

        asset.Status = asset.NetBookValueBase == asset.SalvageValueBase
            ? (byte)FixedAssetStatus.FullyDepreciated
            : (byte)FixedAssetStatus.Active;
        asset.DisposedDate = null;
        asset.UpdatedAtUtc = occurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DISPOSAL_REVERSED",
            EntityType = TargetTypeDisposal,
            EntityId = disposal.Id,
            DocumentNo = disposal.DisposalNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeDisposal, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return disposal;
    }

    public async Task<FixedAssetImpairmentRecord> ImpairAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly impairmentDate,
        decimal impairmentAmountBase,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeImpairAsset}|{companyId}|{assetId}|{impairmentDate:yyyy-MM-dd}|{impairmentAmountBase.ToString(CultureInfo.InvariantCulture)}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetImpairments
                .AsNoTracking()
                .SingleAsync(
                    i => i.CompanyId == companyId && i.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);

        if (impairmentDate < asset.InServiceDate)
        {
            throw new FixedAssetDomainException(
                AssetDisposalAndImpairmentCalculator.InvalidImpairmentInputErrorCode,
                "Impairment date must be on or after the asset in-service date.");
        }

        var calc = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
            new AssetImpairmentCalculationInput(
                AssetStatus: (FixedAssetStatus)asset.Status,
                AcquisitionCostBase: asset.AcquisitionCostBase,
                AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                SalvageValueBase: asset.SalvageValueBase,
                ImpairmentAmountBase: impairmentAmountBase,
                BaseCurrencyScale: baseCurrencyScale));

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            impairmentDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeImpairAsset,
            TargetEntityType = TargetTypeImpairment,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var impairmentNumber = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetAdjustment,
            "FAA",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = impairmentNumber,
            JournalType = (byte)JournalType.FixedAssetAdjustment,
            DocumentDate = impairmentDate,
            PostingDate = impairmentDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = $"Impairment of {asset.AssetCode}: {reason}",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = category.ImpairmentLossAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = calc.ImpairmentAmountBase,
                Credit = 0m,
                Description = $"Impairment loss - {asset.AssetCode}",
                ReferenceNo = impairmentNumber,
                CreatedAtUtc = occurredUtc
            },
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = category.AccumulatedDepreciationAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = 0m,
                Credit = calc.ImpairmentAmountBase,
                Description = $"Accumulated impairment - {asset.AssetCode}",
                ReferenceNo = impairmentNumber,
                CreatedAtUtc = occurredUtc
            });
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calc.ImpairmentAmountBase;
        journal.TotalCredit = calc.ImpairmentAmountBase;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        var impairment = new FixedAssetImpairmentRecord
        {
            CompanyId = companyId,
            ImpairmentNumber = impairmentNumber,
            FixedAssetId = asset.Id,
            ImpairmentDate = impairmentDate,
            ImpairmentAmountBase = calc.ImpairmentAmountBase,
            AccumulatedDepreciationBeforeBase = calc.PreviousAccumulatedDepreciationBase,
            AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciationBase,
            NetBookValueBeforeBase = calc.PreviousNetBookValueBase,
            NetBookValueAfterBase = calc.NewNetBookValueBase,
            JournalEntryId = journal.Id,
            Status = (byte)FixedAssetImpairmentStatus.Posted,
            Reason = reason,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = occurredAtUtc
        };
        context.FixedAssetImpairments.Add(impairment);

        asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciationBase;
        asset.NetBookValueBase = calc.NewNetBookValueBase;
        if (calc.BecomesFullyDepreciated)
        {
            asset.Status = (byte)FixedAssetStatus.FullyDepreciated;
        }
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        commandExecution.TargetEntityId = impairment.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_IMPAIRED",
            EntityType = TargetTypeImpairment,
            EntityId = impairment.Id,
            DocumentNo = impairment.ImpairmentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return impairment;
    }

    public async Task<FixedAssetRegisterReportData?> LoadRegisterReportDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new FixedAssetCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            return null;
        }

        var joinedAssets = await (
            from asset in context.FixedAssets.AsNoTracking()
            join category in context.FixedAssetCategories.AsNoTracking()
                on new { asset.CompanyId, Id = asset.CategoryId }
                equals new { category.CompanyId, category.Id }
            where asset.CompanyId == companyId &&
                  asset.Status != (byte)FixedAssetStatus.Reversed
            orderby asset.AssetCode
            select new
            {
                Asset = asset,
                CategoryCode = category.Code
            })
            .ToArrayAsync(cancellationToken);

        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var impairmentTotals = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Status == postedImpairmentStatus)
            .GroupBy(i => i.FixedAssetId)
            .Select(g => new { FixedAssetId = g.Key, Total = g.Sum(x => x.ImpairmentAmountBase) })
            .ToDictionaryAsync(x => x.FixedAssetId, x => x.Total, cancellationToken);

        var rows = joinedAssets
            .Select(x => new FixedAssetRegisterRow(
                x.Asset,
                x.CategoryCode,
                impairmentTotals.GetValueOrDefault(x.Asset.Id)))
            .ToArray();

        var categoryAccounts = await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new { c.AssetCostAccountId, c.AccumulatedDepreciationAccountId })
            .ToArrayAsync(cancellationToken);

        var costAccountIds = categoryAccounts
            .Select(c => c.AssetCostAccountId)
            .Distinct()
            .ToArray();
        var accumDeprAccountIds = categoryAccounts
            .Select(c => c.AccumulatedDepreciationAccountId)
            .Distinct()
            .ToArray();

        var postedJournalStatus = (byte)JournalStatus.Posted;
        var glAssetCostBalance = 0m;
        if (costAccountIds.Length > 0)
        {
            glAssetCostBalance = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      costAccountIds.Contains(line.AccountId) &&
                      entry.Status == postedJournalStatus &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;
        }

        var glAccumDeprBalance = 0m;
        if (accumDeprAccountIds.Length > 0)
        {
            glAccumDeprBalance = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      accumDeprAccountIds.Contains(line.AccountId) &&
                      entry.Status == postedJournalStatus &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Credit - line.Debit))
                .SumAsync(cancellationToken) ?? 0m;
        }

        return new FixedAssetRegisterReportData(
            company,
            rows,
            glAssetCostBalance,
            glAccumDeprBalance);
    }
}
