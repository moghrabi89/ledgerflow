using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Application.Treasury;

public sealed class TreasuryService(
    ITreasuryStore store,
    TimeProvider? timeProvider = null,
    WorkflowApprovalGate? workflowApprovalGate = null) : ITreasuryService
{
    public const string PermissionDeniedErrorCode = "TREASURY_PERMISSION_DENIED";
    public const string WorkflowApprovalRequiredErrorCode = "TREASURY_WORKFLOW_APPROVAL_REQUIRED";
    public const string AdjustmentWorkflowPolicyKey = "treasury-adjustment";
    public const string TransferWorkflowPolicyKey = "treasury-transfer";
    public const string AccountWorkflowSubjectType = "TreasuryAccount";
    public const string CompanyNotFoundErrorCode = "TREASURY_COMPANY_NOT_FOUND";
    public const string AccountNotFoundErrorCode = "TREASURY_ACCOUNT_NOT_FOUND";
    public const string GlAccountNotFoundErrorCode = "TREASURY_GL_ACCOUNT_NOT_FOUND";
    public const string GlAccountAlreadyLinkedErrorCode = "TREASURY_GL_ACCOUNT_ALREADY_LINKED";
    public const string CurrencyNotFoundErrorCode = "TREASURY_CURRENCY_NOT_FOUND";
    public const string StatementNotFoundErrorCode = "TREASURY_STATEMENT_NOT_FOUND";
    public const string StaleStatementErrorCode = "TREASURY_STALE_STATEMENT";
    public const string ReconciliationNotFoundErrorCode = "TREASURY_RECONCILIATION_NOT_FOUND";
    public const string ReconciliationStatusConflictErrorCode = "TREASURY_RECONCILIATION_STATUS_CONFLICT";
    public const string StatementLineNotFoundErrorCode = "TREASURY_STATEMENT_LINE_NOT_FOUND";
    public const string BookLineNotFoundErrorCode = "TREASURY_BOOK_LINE_NOT_FOUND";
    public const string ChequeNotFoundErrorCode = "TREASURY_CHEQUE_NOT_FOUND";
    public const string TransferNotFoundErrorCode = "TREASURY_TRANSFER_NOT_FOUND";
    public const string AdjustmentNotFoundErrorCode = "TREASURY_ADJUSTMENT_NOT_FOUND";
    public const string InvalidCommandErrorCode = "TREASURY_INVALID_COMMAND";
    public const string InvalidRowVersionErrorCode = "TREASURY_INVALID_ROW_VERSION";
    public const string InvalidAdjustmentErrorCode = "TREASURY_INVALID_ADJUSTMENT";
    public const string BaseCurrencyRateMustBeOneErrorCode = "TREASURY_BASE_CURRENCY_RATE_MUST_BE_ONE";
    public const string DestinationExchangeRateRequiredErrorCode = "TREASURY_DESTINATION_EXCHANGE_RATE_REQUIRED";
    public const string ExchangeRateMismatchErrorCode = "TREASURY_EXCHANGE_RATE_MISMATCH";
    public const string ControlAccountNotAllowedErrorCode = "TREASURY_CONTROL_ACCOUNT_NOT_ALLOWED";
    public const string PartyRequiredForControlAccountErrorCode = "TREASURY_PARTY_REQUIRED_FOR_CONTROL_ACCOUNT";
    public const string FxGainLossAccountRequiredErrorCode = "TREASURY_FX_GAIN_LOSS_ACCOUNT_REQUIRED";

    private readonly ITreasuryStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;

    public static WorkflowPayloadBinding BuildAdjustmentWorkflowBinding(
        long treasuryAccountId,
        long offsetAccountId,
        TreasuryAdjustmentKind kind,
        DateOnly adjustmentDate,
        decimal amount)
    {
        var canonicalJson = JsonSerializer.Serialize(new[]
        {
            "adjustment",
            treasuryAccountId.ToString(CultureInfo.InvariantCulture),
            offsetAccountId.ToString(CultureInfo.InvariantCulture),
            kind.ToString(),
            adjustmentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            amount.ToString(CultureInfo.InvariantCulture)
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return new WorkflowPayloadBinding(1L, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public static WorkflowPayloadBinding BuildTransferWorkflowBinding(
        long sourceTreasuryAccountId,
        long destinationTreasuryAccountId,
        DateOnly transferDate,
        decimal sourceAmount,
        decimal destinationAmount)
    {
        var canonicalJson = JsonSerializer.Serialize(new[]
        {
            "transfer",
            sourceTreasuryAccountId.ToString(CultureInfo.InvariantCulture),
            destinationTreasuryAccountId.ToString(CultureInfo.InvariantCulture),
            transferDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            sourceAmount.ToString(CultureInfo.InvariantCulture),
            destinationAmount.ToString(CultureInfo.InvariantCulture)
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return new WorkflowPayloadBinding(1L, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public async Task<TreasuryAccountView> CreateAccountAsync(
        TreasuryActor actor,
        CreateTreasuryAccountCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryManage);

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var normalizedCurrency = NormalizeCurrencyCode(command.CurrencyCode);
        var currency = await ResolveCurrencyAsync(actor.CompanyId, normalizedCurrency, company, cancellationToken);

        var glAccount = await _store.GetGlAccountAsync(actor.CompanyId, command.GlAccountId, cancellationToken);
        if (glAccount is null)
        {
            throw new TreasuryDomainException(
                GlAccountNotFoundErrorCode,
                $"GL account {command.GlAccountId} was not found.");
        }

        var existingLink = await _store.GetTreasuryAccountByGlAccountIdAsync(
            actor.CompanyId,
            command.GlAccountId,
            cancellationToken);
        if (existingLink is not null)
        {
            throw new TreasuryDomainException(
                GlAccountAlreadyLinkedErrorCode,
                $"GL account {command.GlAccountId} is already linked to treasury account '{existingLink.Code}'.");
        }

        var setup = new TreasuryAccountSetup(
            command.Code,
            command.Name,
            command.Kind,
            currency.Code,
            currency.Scale,
            glAccount.IsActive,
            glAccount.IsPostingAccount,
            glAccount.IsControlAccount,
            glAccount.RequiresParty,
            glAccount.IsBankAccount,
            glAccount.IsCashAccount,
            command.BankName,
            command.AccountNumberOrIban,
            command.OverdraftLimit,
            command.ImprestLimit);

        TreasuryAccountRules.EnsureValidSetup(setup);

        var now = _timeProvider.GetUtcNow();
        var record = new TreasuryAccountRecord
        {
            CompanyId = actor.CompanyId,
            Code = command.Code.Trim(),
            Name = command.Name.Trim(),
            Kind = (int)command.Kind,
            GlAccountId = command.GlAccountId,
            CurrencyCode = currency.Code,
            BankName = NormalizeOptional(command.BankName),
            AccountNumberOrIban = NormalizeOptional(command.AccountNumberOrIban),
            SwiftBic = NormalizeOptional(command.SwiftBic),
            OverdraftLimit = command.OverdraftLimit,
            ImprestLimit = command.ImprestLimit,
            CustodianUserId = command.CustodianUserId,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.CreateTreasuryAccountAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapAccountView(created);
    }

    public async Task<IReadOnlyList<TreasuryAccountView>> ListAccountsAsync(
        TreasuryActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.TreasuryView);

        var accounts = await _store.ListTreasuryAccountsAsync(actor.CompanyId, cancellationToken);
        return accounts.Select(MapAccountView).ToArray();
    }

    public async Task<BankStatementImportView> ImportBankStatementAsync(
        TreasuryActor actor,
        ImportBankStatementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryManage);

        if (string.IsNullOrWhiteSpace(command.StatementReference))
        {
            throw new TreasuryDomainException(
                BankStatementParserRules.InvalidStatementDataErrorCode,
                "Statement reference is required.");
        }

        if (string.IsNullOrWhiteSpace(command.CsvContent))
        {
            throw new TreasuryDomainException(
                BankStatementParserRules.InvalidStatementDataErrorCode,
                "CSV statement content is required.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var account = await RequireTreasuryAccountAsync(actor.CompanyId, command.TreasuryAccountId, cancellationToken);
        var currency = await ResolveCurrencyAsync(actor.CompanyId, account.CurrencyCode, company, cancellationToken);

        var lastFinalizedEndDate = await _store.GetLastFinalizedStatementEndDateAsync(
            actor.CompanyId,
            account.Id,
            cancellationToken);
        var existingFingerprints = await _store.GetStatementFingerprintsAsync(
            actor.CompanyId,
            account.Id,
            cancellationToken);

        var rawRows = ParseCsvRows(command.CsvContent);
        var profile = new BankStatementColumnProfile(
            string.IsNullOrWhiteSpace(command.DateColumn) ? "Date" : command.DateColumn.Trim(),
            string.IsNullOrWhiteSpace(command.DescriptionColumn) ? "Description" : command.DescriptionColumn.Trim(),
            NormalizeOptional(command.ReferenceColumn),
            string.IsNullOrWhiteSpace(command.DebitColumn) ? "Debit" : command.DebitColumn.Trim(),
            string.IsNullOrWhiteSpace(command.CreditColumn) ? "Credit" : command.CreditColumn.Trim(),
            NormalizeOptional(command.BalanceColumn));

        var parseRequest = new BankStatementImportRequest(
            ToDeterministicGuid(account.Id),
            currency.Code,
            currency.Scale,
            command.StatementStartDate,
            command.StatementEndDate,
            command.OpeningBalance,
            command.ClosingBalance,
            profile,
            rawRows,
            lastFinalizedEndDate,
            existingFingerprints);

        var evaluation = BankStatementParserRules.ParseAndValidate(parseRequest);
        if (!evaluation.IsValid || evaluation.Statement is null)
        {
            var errorCode = string.Equals(
                evaluation.ErrorCode,
                BankStatementParserRules.StaleStatementPeriodErrorCode,
                StringComparison.Ordinal)
                ? StaleStatementErrorCode
                : evaluation.ErrorCode ?? BankStatementParserRules.InvalidStatementDataErrorCode;

            throw new TreasuryDomainException(
                errorCode,
                string.Join(" ", evaluation.Errors));
        }

        var parsed = evaluation.Statement;
        var now = _timeProvider.GetUtcNow();

        var importRecord = new BankStatementImportRecord
        {
            CompanyId = actor.CompanyId,
            TreasuryAccountId = account.Id,
            StatementReference = command.StatementReference.Trim(),
            FingerprintSha256 = parsed.FingerprintSha256,
            StatementStartDate = parsed.StatementStartDate,
            StatementEndDate = parsed.StatementEndDate,
            OpeningBalance = parsed.OpeningBalance,
            ClosingBalance = parsed.ClosingBalance,
            LineCount = parsed.Lines.Count,
            ImportedAtUtc = now,
            ImportedByUserId = actor.UserId
        };

        var lineRecords = parsed.Lines
            .Select(line => new BankStatementLineRecord
            {
                CompanyId = actor.CompanyId,
                LineNumber = line.LineNumber,
                BookingDate = line.ValueDate,
                ValueDate = line.ValueDate,
                Description = line.Description,
                Reference = line.Reference,
                DebitAmount = line.DebitAmount,
                CreditAmount = line.CreditAmount,
                SignedAmount = line.SignedAmount,
                RunningBalance = line.RunningBalance,
                Status = (int)BankStatementLineStatus.Unmatched
            })
            .ToArray();

        var (savedImport, savedLines) = await _store.ImportBankStatementAsync(
            importRecord,
            lineRecords,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);

        return new BankStatementImportView(
            savedImport.Id,
            savedImport.TreasuryAccountId,
            savedImport.StatementReference,
            savedImport.FingerprintSha256,
            savedImport.StatementStartDate,
            savedImport.StatementEndDate,
            savedImport.OpeningBalance,
            savedImport.ClosingBalance,
            savedImport.LineCount,
            savedLines.Select(MapStatementLineView).ToArray());
    }

    public async Task<BankReconciliationView> StartReconciliationAsync(
        TreasuryActor actor,
        StartBankReconciliationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryReconcile);

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var account = await RequireTreasuryAccountAsync(actor.CompanyId, command.TreasuryAccountId, cancellationToken);
        var statement = await _store.GetBankStatementImportAsync(
            actor.CompanyId,
            command.BankStatementImportId,
            cancellationToken);
        if (statement is null || statement.TreasuryAccountId != account.Id)
        {
            throw new TreasuryDomainException(
                StatementNotFoundErrorCode,
                $"Bank statement import {command.BankStatementImportId} was not found for treasury account {account.Id}.");
        }

        if (command.StatementDate == default)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "Statement date is required to start bank reconciliation.");
        }

        var bookBalance = await _store.GetGlBookBalanceAsync(
            actor.CompanyId,
            account.GlAccountId,
            command.StatementDate,
            account.CurrencyCode,
            company.BaseCurrencyCode,
            cancellationToken);

        var now = _timeProvider.GetUtcNow();
        var record = new BankReconciliationRecord
        {
            CompanyId = actor.CompanyId,
            TreasuryAccountId = account.Id,
            BankStatementImportId = statement.Id,
            StatementDate = command.StatementDate,
            BookBalance = bookBalance,
            StatementClosingBalance = statement.ClosingBalance,
            OutstandingDepositsTotal = 0m,
            UnpresentedChequesTotal = 0m,
            Difference = bookBalance - statement.ClosingBalance,
            Status = (int)BankReconciliationStatus.InProgress,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.StartReconciliationAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);

        var bundle = await _store.GetReconciliationBundleAsync(actor.CompanyId, created.Id, cancellationToken)
            ?? throw new TreasuryDomainException(
                ReconciliationNotFoundErrorCode,
                $"Bank reconciliation {created.Id} was not found.");

        return MapReconciliationView(bundle);
    }

    public async Task<BankReconciliationView?> GetReconciliationAsync(
        TreasuryActor actor,
        long reconciliationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.TreasuryView);

        var bundle = await _store.GetReconciliationBundleAsync(actor.CompanyId, reconciliationId, cancellationToken);
        return bundle is null ? null : MapReconciliationView(bundle);
    }

    public async Task<IReadOnlyList<BankReconciliationMatchSuggestionView>> GetMatchSuggestionsAsync(
        TreasuryActor actor,
        long reconciliationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.TreasuryView);

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var bundle = await RequireReconciliationBundleAsync(actor.CompanyId, reconciliationId, cancellationToken);

        var bookLines = await _store.GetBookLinesForReconciliationAsync(
            actor.CompanyId,
            bundle.Account.GlAccountId,
            bundle.Reconciliation.StatementDate,
            bundle.Account.CurrencyCode,
            company.BaseCurrencyCode,
            cancellationToken);

        var statementInputs = bundle.StatementLines
            .Select(line => new ReconciliationStatementLine(
                ToDeterministicGuid(line.Id),
                line.ValueDate,
                line.SignedAmount,
                line.Reference,
                line.Description,
                (BankStatementLineStatus)line.Status))
            .ToArray();

        var bookInputs = bookLines
            .Select(line => new ReconciliationBookLine(
                ToDeterministicGuid(line.JournalEntryLineId),
                line.PostingDate,
                line.SignedAmount,
                line.ReferenceNo,
                line.Description,
                line.IsMatched))
            .ToArray();

        var suggestions = BankReconciliationEngine.SuggestMatches(statementInputs, bookInputs);

        return suggestions
            .Select(s => new BankReconciliationMatchSuggestionView(
                FromDeterministicGuid(s.StatementLineId),
                s.BookLineIds.Select(FromDeterministicGuid).ToArray(),
                s.MatchedAmount,
                s.MatchKind.ToString(),
                s.Score,
                s.EvidenceReason))
            .ToArray();
    }

    public async Task<BankReconciliationView> ApplyManualMatchAsync(
        TreasuryActor actor,
        ApplyManualReconciliationMatchCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryReconcile);

        if (command.CommandId.HasValue && command.CommandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        byte[]? expectedRowVersion = string.IsNullOrWhiteSpace(command.RowVersion)
            ? null
            : ParseRowVersion(command.RowVersion);

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var bundle = await RequireReconciliationBundleAsync(actor.CompanyId, command.ReconciliationId, cancellationToken);

        var statementLine = bundle.StatementLines.SingleOrDefault(line => line.Id == command.BankStatementLineId);
        if (statementLine is null)
        {
            throw new TreasuryDomainException(
                StatementLineNotFoundErrorCode,
                $"Bank statement line {command.BankStatementLineId} does not belong to reconciliation {command.ReconciliationId}.");
        }

        var isPotentialIdempotentReplay =
            command.CommandId.HasValue &&
            ((BankReconciliationStatus)bundle.Reconciliation.Status != BankReconciliationStatus.InProgress ||
             (BankStatementLineStatus)statementLine.Status != BankStatementLineStatus.Unmatched);

        if (!isPotentialIdempotentReplay &&
            (BankReconciliationStatus)bundle.Reconciliation.Status != BankReconciliationStatus.InProgress)
        {
            throw new TreasuryDomainException(
                ReconciliationStatusConflictErrorCode,
                "Matches can only be applied to an InProgress bank reconciliation.");
        }

        var bookLines = await _store.GetBookLinesForReconciliationAsync(
            actor.CompanyId,
            bundle.Account.GlAccountId,
            bundle.Reconciliation.StatementDate,
            bundle.Account.CurrencyCode,
            company.BaseCurrencyCode,
            cancellationToken);

        var bookLineById = bookLines.ToDictionary(line => line.JournalEntryLineId);
        var selectedBookInputs = new List<ReconciliationBookLine>(command.JournalEntryLineIds.Count);

        foreach (var journalLineId in command.JournalEntryLineIds)
        {
            if (!bookLineById.TryGetValue(journalLineId, out var bookLine))
            {
                throw new TreasuryDomainException(
                    BookLineNotFoundErrorCode,
                    $"Posted GL line {journalLineId} was not found for account {bundle.Account.GlAccountId} on or before {bundle.Reconciliation.StatementDate:yyyy-MM-dd}.");
            }

            selectedBookInputs.Add(new ReconciliationBookLine(
                ToDeterministicGuid(bookLine.JournalEntryLineId),
                bookLine.PostingDate,
                bookLine.SignedAmount,
                bookLine.ReferenceNo,
                bookLine.Description,
                bookLine.IsMatched));
        }

        if (!isPotentialIdempotentReplay)
        {
            var alreadyMatchedStatementIds = bundle.Matches
                .Select(m => ToDeterministicGuid(m.BankStatementLineId))
                .ToHashSet();
            var alreadyMatchedBookIds = bundle.Matches
                .Select(m => ToDeterministicGuid(m.JournalEntryLineId))
                .ToHashSet();

            var statementInput = new ReconciliationStatementLine(
                ToDeterministicGuid(statementLine.Id),
                statementLine.ValueDate,
                statementLine.SignedAmount,
                statementLine.Reference,
                statementLine.Description,
                (BankStatementLineStatus)statementLine.Status);

            BankReconciliationEngine.EnsureValidManualMatch(
                statementInput,
                selectedBookInputs,
                alreadyMatchedStatementIds,
                alreadyMatchedBookIds);
        }

        var now = _timeProvider.GetUtcNow();
        var evidence = string.IsNullOrWhiteSpace(command.Evidence)
            ? $"Manual match ({command.JournalEntryLineIds.Count} GL line(s))"
            : command.Evidence.Trim();

        var matchRecords = command.JournalEntryLineIds
            .Select(id =>
            {
                var bl = bookLineById[id];
                return new BankReconciliationMatchRecord
                {
                    CompanyId = actor.CompanyId,
                    BankReconciliationId = bundle.Reconciliation.Id,
                    BankStatementLineId = statementLine.Id,
                    JournalEntryLineId = id,
                    MatchedAmount = bl.SignedAmount,
                    MatchEvidence = evidence,
                    CreatedAtUtc = now
                };
            })
            .ToArray();

        var updated = await _store.ApplyManualMatchAsync(
            actor.CompanyId,
            bundle.Reconciliation.Id,
            statementLine.Id,
            matchRecords,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken,
            command.CommandId,
            expectedRowVersion);

        return MapReconciliationView(updated);
    }

    public async Task<BankReconciliationView> FinalizeReconciliationAsync(
        TreasuryActor actor,
        FinalizeBankReconciliationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryReconcile);

        if (command.CommandId.HasValue && command.CommandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        var expectedRowVersion = ParseRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var bundle = await RequireReconciliationBundleAsync(actor.CompanyId, command.ReconciliationId, cancellationToken);

        decimal adjustedBookBalance = 0m;
        decimal statementClosingBalance = 0m;
        decimal totalOutstandingDeposits = 0m;
        decimal totalUnpresentedCheques = 0m;
        decimal difference = 0m;

        var isPotentialIdempotentReplay =
            command.CommandId.HasValue &&
            (BankReconciliationStatus)bundle.Reconciliation.Status != BankReconciliationStatus.InProgress;

        if (!isPotentialIdempotentReplay)
        {
            if ((BankReconciliationStatus)bundle.Reconciliation.Status != BankReconciliationStatus.InProgress)
            {
                throw new TreasuryDomainException(
                    ReconciliationStatusConflictErrorCode,
                    "Only an InProgress bank reconciliation can be finalized.");
            }

            var currency = await ResolveCurrencyAsync(
                actor.CompanyId,
                bundle.Account.CurrencyCode,
                company,
                cancellationToken);

            var bookLines = await _store.GetBookLinesForReconciliationAsync(
                actor.CompanyId,
                bundle.Account.GlAccountId,
                bundle.Reconciliation.StatementDate,
                bundle.Account.CurrencyCode,
                company.BaseCurrencyCode,
                cancellationToken);

            var bookBalance = CurrencyRules.RoundMonetary(
                bookLines.Sum(line => line.SignedAmount),
                currency.Scale);

            var outstandingDeposits = new List<ReconciliationCarryForwardItem>();
            var unpresentedCheques = new List<ReconciliationCarryForwardItem>();

            foreach (var line in bookLines.Where(l => !l.IsMatched && l.SignedAmount != 0m))
            {
                if (line.SignedAmount > 0m)
                {
                    outstandingDeposits.Add(new ReconciliationCarryForwardItem(
                        ToDeterministicGuid(line.JournalEntryLineId),
                        ReconciliationCarryForwardKind.OutstandingDeposit,
                        line.PostingDate,
                        line.ReferenceNo ?? string.Empty,
                        line.Description,
                        line.SignedAmount));
                }
                else
                {
                    unpresentedCheques.Add(new ReconciliationCarryForwardItem(
                        ToDeterministicGuid(line.JournalEntryLineId),
                        ReconciliationCarryForwardKind.UnpresentedCheque,
                        line.PostingDate,
                        line.ReferenceNo ?? string.Empty,
                        line.Description,
                        Math.Abs(line.SignedAmount)));
                }
            }

            var proof = BankReconciliationEngine.EvaluateProof(
                openingBookBalance: bookBalance,
                periodBookMovements: 0m,
                outstandingDeposits,
                unpresentedCheques,
                bundle.StatementImport.ClosingBalance,
                currency.Scale);

            BankReconciliationEngine.EnsureBalancedProof(proof);

            adjustedBookBalance = proof.AdjustedBookBalance;
            statementClosingBalance = proof.StatementClosingBalance;
            totalOutstandingDeposits = proof.TotalOutstandingDeposits;
            totalUnpresentedCheques = proof.TotalUnpresentedCheques;
            difference = proof.Difference;
        }

        var finalized = await _store.FinalizeReconciliationAsync(
            actor.CompanyId,
            bundle.Reconciliation.Id,
            adjustedBookBalance,
            statementClosingBalance,
            totalOutstandingDeposits,
            totalUnpresentedCheques,
            difference,
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken,
            command.CommandId);

        return MapReconciliationView(finalized);
    }

    public async Task<BankReconciliationView> ReverseReconciliationAsync(
        TreasuryActor actor,
        ReverseBankReconciliationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryReconcile);

        if (command.CommandId.HasValue && command.CommandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A reversal reason is required to reverse a finalized bank reconciliation.");
        }

        var expectedRowVersion = ParseRowVersion(command.RowVersion);
        var bundle = await RequireReconciliationBundleAsync(actor.CompanyId, command.ReconciliationId, cancellationToken);

        if (!command.CommandId.HasValue &&
            (BankReconciliationStatus)bundle.Reconciliation.Status != BankReconciliationStatus.Finalized)
        {
            throw new TreasuryDomainException(
                ReconciliationStatusConflictErrorCode,
                "Only a Finalized bank reconciliation can be reversed.");
        }

        var reversed = await _store.ReverseReconciliationAsync(
            actor.CompanyId,
            bundle.Reconciliation.Id,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken,
            command.CommandId);

        return MapReconciliationView(reversed);
    }

    public async Task<ChequeView> RegisterChequeAsync(
        TreasuryActor actor,
        RegisterChequeCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryManage);

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var account = await RequireTreasuryAccountAsync(actor.CompanyId, command.TreasuryAccountId, cancellationToken);
        var normalizedCurrency = NormalizeCurrencyCode(command.CurrencyCode);
        var currency = await ResolveCurrencyAsync(actor.CompanyId, normalizedCurrency, company, cancellationToken);

        if (!string.Equals(account.CurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase))
        {
            throw new TreasuryDomainException(
                ChequeLifecycleRules.InvalidChequeErrorCode,
                $"Cheque currency '{currency.Code}' must match treasury account currency '{account.CurrencyCode}'.");
        }

        ChequeLifecycleRules.EnsureValidRegistration(new ChequeRegistrationRequest(
            command.ChequeNumber,
            command.Direction,
            currency.Code,
            currency.Scale,
            command.Amount,
            command.IssueDate,
            command.MaturityDate));

        var now = _timeProvider.GetUtcNow();
        var record = new ChequeRegisterRecord
        {
            CompanyId = actor.CompanyId,
            TreasuryAccountId = account.Id,
            Direction = (int)command.Direction,
            ChequeNumber = command.ChequeNumber.Trim(),
            PartyId = command.PartyId,
            VoucherId = command.VoucherId,
            IssueDate = command.IssueDate,
            MaturityDate = command.MaturityDate,
            Amount = command.Amount,
            CurrencyCode = currency.Code,
            Status = (int)ChequeStatus.Registered,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var saved = await _store.RegisterChequeAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapChequeView(saved);
    }

    public async Task<IReadOnlyList<ChequeView>> ListChequesAsync(
        TreasuryActor actor,
        long? treasuryAccountId,
        ChequeStatus? status,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.TreasuryView);

        var cheques = await _store.ListChequesAsync(
            actor.CompanyId,
            treasuryAccountId,
            status,
            cancellationToken);
        return cheques.Select(MapChequeView).ToArray();
    }

    public async Task<ChequeView> TransitionChequeAsync(
        TreasuryActor actor,
        TransitionChequeCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (command.TargetStatus == ChequeStatus.Cleared)
        {
            EnsurePermission(actor, PermissionKeys.TreasuryPost);
        }
        else
        {
            EnsurePermission(actor, PermissionKeys.TreasuryManage);
        }

        var expectedRowVersion = ParseRowVersion(command.RowVersion);
        var cheque = await _store.GetChequeByIdAsync(actor.CompanyId, command.ChequeId, cancellationToken);
        if (cheque is null)
        {
            throw new TreasuryDomainException(
                ChequeNotFoundErrorCode,
                $"Cheque {command.ChequeId} was not found.");
        }

        var direction = (ChequeDirection)cheque.Direction;
        var currentStatus = (ChequeStatus)cheque.Status;

        ChequeLifecycleRules.EnsureValidTransition(
            direction,
            currentStatus,
            command.TargetStatus,
            cheque.MaturityDate,
            command.ActionDate);

        if (command.TargetStatus == ChequeStatus.Cleared)
        {
            if (command.CommandId == Guid.Empty)
            {
                throw new TreasuryDomainException(
                    InvalidCommandErrorCode,
                    "A non-empty CommandId is required to clear a cheque.");
            }

            if (!command.OffsetAccountId.HasValue || command.OffsetAccountId.Value <= 0)
            {
                throw new TreasuryDomainException(
                    InvalidCommandErrorCode,
                    "OffsetAccountId is required when clearing a cheque.");
            }

            var offsetAccount = await _store.GetGlAccountAsync(
                actor.CompanyId,
                command.OffsetAccountId.Value,
                cancellationToken);
            if (offsetAccount is null || !offsetAccount.IsActive || !offsetAccount.IsPostingAccount)
            {
                throw new TreasuryDomainException(
                    GlAccountNotFoundErrorCode,
                    $"Offset GL account {command.OffsetAccountId.Value} must be an active posting account.");
            }

            if ((offsetAccount.IsControlAccount || offsetAccount.RequiresParty) && !cheque.PartyId.HasValue)
            {
                throw new TreasuryDomainException(
                    PartyRequiredForControlAccountErrorCode,
                    $"Cheque '{cheque.ChequeNumber}' requires a PartyId when clearing against control or party-required GL account '{offsetAccount.Code}'.");
            }
        }

        var updated = await _store.TransitionChequeAsync(
            actor.CompanyId,
            cheque.Id,
            command.CommandId,
            command.TargetStatus,
            command.ActionDate,
            command.OffsetAccountId,
            NormalizeOptional(command.Reason),
            NormalizeOptional(command.ReplacementChequeNumber),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapChequeView(updated);
    }

    public async Task<TreasuryTransferView> PostTransferAsync(
        TreasuryActor actor,
        PostTreasuryTransferCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required to post a treasury transfer.");
        }

        if (string.IsNullOrWhiteSpace(command.Description))
        {
            throw new TreasuryDomainException(
                TreasuryTransferRules.InvalidTransferErrorCode,
                "Transfer description is required.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var sourceAccount = await RequireTreasuryAccountAsync(
            actor.CompanyId,
            command.SourceTreasuryAccountId,
            cancellationToken);
        var destinationAccount = await RequireTreasuryAccountAsync(
            actor.CompanyId,
            command.DestinationTreasuryAccountId,
            cancellationToken);

        var baseCurrency = new CurrencyDefinition(company.BaseCurrencyCode, company.BaseCurrencyScale);
        var sourceCurrencyInfo = await ResolveCurrencyAsync(
            actor.CompanyId,
            sourceAccount.CurrencyCode,
            company,
            cancellationToken);
        var destinationCurrencyInfo = await ResolveCurrencyAsync(
            actor.CompanyId,
            destinationAccount.CurrencyCode,
            company,
            cancellationToken);

        var sourceCurrency = new CurrencyDefinition(sourceCurrencyInfo.Code, sourceCurrencyInfo.Scale);
        var destinationCurrency = new CurrencyDefinition(destinationCurrencyInfo.Code, destinationCurrencyInfo.Scale);

        if (command.FxGainLossAccountId.HasValue)
        {
            var fxAccount = await _store.GetGlAccountAsync(
                actor.CompanyId,
                command.FxGainLossAccountId.Value,
                cancellationToken);
            if (fxAccount is null || !fxAccount.IsActive || !fxAccount.IsPostingAccount)
            {
                throw new TreasuryDomainException(
                    GlAccountNotFoundErrorCode,
                    $"FX gain/loss GL account {command.FxGainLossAccountId.Value} must be an active posting account.");
            }

            if (fxAccount.IsControlAccount || fxAccount.RequiresParty)
            {
                throw new TreasuryDomainException(
                    ControlAccountNotAllowedErrorCode,
                    $"FX gain/loss GL account '{fxAccount.Code}' cannot be a control or party-required account.");
            }
        }

        var sourceIsBase = string.Equals(sourceCurrency.Code, baseCurrency.Code, StringComparison.Ordinal);
        var destinationIsBase = string.Equals(destinationCurrency.Code, baseCurrency.Code, StringComparison.Ordinal);
        var sameCurrency = string.Equals(sourceCurrency.Code, destinationCurrency.Code, StringComparison.Ordinal);

        ExchangeRateQuote? sourceToBaseQuote = null;
        ExchangeRateQuote? destinationToBaseQuote = null;
        decimal effectiveRate;
        decimal? appliedDestinationRate = null;

        if (sourceIsBase && destinationIsBase)
        {
            if (command.ExchangeRate != 1m ||
                (command.DestinationExchangeRate.HasValue && command.DestinationExchangeRate.Value != 1m))
            {
                throw new TreasuryDomainException(
                    BaseCurrencyRateMustBeOneErrorCode,
                    "Exchange rate must be 1 for base-currency treasury transfers.");
            }

            effectiveRate = 1m;
        }
        else if (sourceIsBase && !destinationIsBase)
        {
            var destRate = command.DestinationExchangeRate ?? command.ExchangeRate;
            await EnsureMatchesActiveExchangeRateAsync(
                actor.CompanyId,
                destinationCurrency.Code,
                baseCurrency.Code,
                command.TransferDate,
                destRate,
                cancellationToken);

            destinationToBaseQuote = new ExchangeRateQuote(
                destinationCurrency.Code,
                baseCurrency.Code,
                destRate,
                command.TransferDate,
                "TreasuryTransfer",
                null);
            effectiveRate = destRate;
            appliedDestinationRate = destRate;
        }
        else if (!sourceIsBase && destinationIsBase)
        {
            if (command.DestinationExchangeRate.HasValue && command.DestinationExchangeRate.Value != 1m)
            {
                throw new TreasuryDomainException(
                    BaseCurrencyRateMustBeOneErrorCode,
                    "Destination exchange rate must be 1 when transferring into a base-currency account.");
            }

            await EnsureMatchesActiveExchangeRateAsync(
                actor.CompanyId,
                sourceCurrency.Code,
                baseCurrency.Code,
                command.TransferDate,
                command.ExchangeRate,
                cancellationToken);

            sourceToBaseQuote = new ExchangeRateQuote(
                sourceCurrency.Code,
                baseCurrency.Code,
                command.ExchangeRate,
                command.TransferDate,
                "TreasuryTransfer",
                null);
            effectiveRate = command.ExchangeRate;
        }
        else if (sameCurrency)
        {
            await EnsureMatchesActiveExchangeRateAsync(
                actor.CompanyId,
                sourceCurrency.Code,
                baseCurrency.Code,
                command.TransferDate,
                command.ExchangeRate,
                cancellationToken);

            sourceToBaseQuote = new ExchangeRateQuote(
                sourceCurrency.Code,
                baseCurrency.Code,
                command.ExchangeRate,
                command.TransferDate,
                "TreasuryTransfer",
                null);
            effectiveRate = command.ExchangeRate;
            appliedDestinationRate = command.ExchangeRate;
        }
        else
        {
            await EnsureMatchesActiveExchangeRateAsync(
                actor.CompanyId,
                sourceCurrency.Code,
                baseCurrency.Code,
                command.TransferDate,
                command.ExchangeRate,
                cancellationToken);

            var activeDestRate = await _store.GetActiveExchangeRateAsync(
                actor.CompanyId,
                destinationCurrency.Code,
                baseCurrency.Code,
                command.TransferDate,
                cancellationToken);

            decimal destRate;
            if (command.DestinationExchangeRate.HasValue)
            {
                destRate = command.DestinationExchangeRate.Value;
                if (activeDestRate.HasValue && destRate != activeDestRate.Value)
                {
                    throw new TreasuryDomainException(
                        ExchangeRateMismatchErrorCode,
                        $"Destination exchange rate {destRate} for {destinationCurrency.Code}/{baseCurrency.Code} does not match the active registered rate {activeDestRate.Value} on or before {command.TransferDate:yyyy-MM-dd}.");
                }
            }
            else if (activeDestRate.HasValue)
            {
                destRate = activeDestRate.Value;
            }
            else
            {
                throw new TreasuryDomainException(
                    DestinationExchangeRateRequiredErrorCode,
                    $"Destination exchange rate for {destinationCurrency.Code} to {baseCurrency.Code} is required for cross-foreign-currency transfers.");
            }

            sourceToBaseQuote = new ExchangeRateQuote(
                sourceCurrency.Code,
                baseCurrency.Code,
                command.ExchangeRate,
                command.TransferDate,
                "TreasuryTransfer",
                null);
            destinationToBaseQuote = new ExchangeRateQuote(
                destinationCurrency.Code,
                baseCurrency.Code,
                destRate,
                command.TransferDate,
                "TreasuryTransfer",
                null);
            effectiveRate = command.ExchangeRate;
            appliedDestinationRate = destRate;
        }

        var legs = TreasuryTransferRules.EnsureValidTransfer(new TreasuryTransferRequest(
            ToDeterministicGuid(sourceAccount.Id),
            ToDeterministicGuid(destinationAccount.Id),
            command.TransferDate,
            command.SourceAmount,
            sourceCurrency,
            destinationCurrency,
            baseCurrency,
            sourceToBaseQuote,
            destinationToBaseQuote));

        var occurredAtUtc = _timeProvider.GetUtcNow();
        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            TransferWorkflowPolicyKey,
            AccountWorkflowSubjectType,
            sourceAccount.Id,
            BuildTransferWorkflowBinding(
                sourceAccount.Id,
                destinationAccount.Id,
                legs.TransferDate,
                legs.SourceAmount.Amount,
                legs.DestinationAmount.Amount),
            occurredAtUtc,
            cancellationToken);

        var saved = await _store.PostTransferAsync(
            actor.CompanyId,
            command.CommandId,
            sourceAccount,
            destinationAccount,
            legs.TransferDate,
            legs.SourceAmount.Amount,
            legs.DestinationAmount.Amount,
            effectiveRate,
            legs.DebitAmountBase,
            baseCurrency.Code,
            command.Description.Trim(),
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken,
            appliedDestinationRate,
            command.FxGainLossAccountId);

        return MapTransferView(saved);
    }

    public async Task<TreasuryTransferView> ReverseTransferAsync(
        TreasuryActor actor,
        ReverseTreasuryTransferCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required to reverse a treasury transfer.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A reversal reason is required to reverse a treasury transfer.");
        }

        var expectedRowVersion = ParseRowVersion(command.RowVersion);
        var saved = await _store.ReverseTransferAsync(
            actor.CompanyId,
            command.TransferId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapTransferView(saved);
    }

    public async Task<TreasuryAdjustmentView> PostAdjustmentAsync(
        TreasuryActor actor,
        PostTreasuryAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required to post a treasury adjustment.");
        }

        if (!Enum.IsDefined(command.Kind))
        {
            throw new TreasuryDomainException(
                InvalidAdjustmentErrorCode,
                $"Treasury adjustment kind '{command.Kind}' is not supported.");
        }

        if (command.AdjustmentDate == default)
        {
            throw new TreasuryDomainException(
                InvalidAdjustmentErrorCode,
                "Adjustment date is required.");
        }

        if (string.IsNullOrWhiteSpace(command.Description))
        {
            throw new TreasuryDomainException(
                InvalidAdjustmentErrorCode,
                "Adjustment description is required.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var account = await RequireTreasuryAccountAsync(
            actor.CompanyId,
            command.TreasuryAccountId,
            cancellationToken);

        var offsetAccount = await _store.GetGlAccountAsync(
            actor.CompanyId,
            command.OffsetAccountId,
            cancellationToken);
        if (offsetAccount is null || !offsetAccount.IsActive || !offsetAccount.IsPostingAccount)
        {
            throw new TreasuryDomainException(
                GlAccountNotFoundErrorCode,
                $"Offset GL account {command.OffsetAccountId} must be an active posting account.");
        }

        if (offsetAccount.IsControlAccount || offsetAccount.RequiresParty)
        {
            throw new TreasuryDomainException(
                ControlAccountNotAllowedErrorCode,
                $"Offset GL account '{offsetAccount.Code}' cannot be a control or party-required account.");
        }

        if (offsetAccount.Id == account.GlAccountId)
        {
            throw new TreasuryDomainException(
                InvalidAdjustmentErrorCode,
                "Offset GL account must differ from the treasury account's linked GL account.");
        }

        var baseCurrency = new CurrencyDefinition(company.BaseCurrencyCode, company.BaseCurrencyScale);
        var currencyInfo = await ResolveCurrencyAsync(
            actor.CompanyId,
            account.CurrencyCode,
            company,
            cancellationToken);
        var currency = new CurrencyDefinition(currencyInfo.Code, currencyInfo.Scale);

        if (command.Amount <= 0m || !CurrencyRules.HasScale(command.Amount, currency.Scale))
        {
            throw new TreasuryDomainException(
                InvalidAdjustmentErrorCode,
                $"Adjustment amount must be positive and not exceed {currency.Scale} decimal places.");
        }

        if (command.Kind == TreasuryAdjustmentKind.PettyCashReplenishment)
        {
            if ((TreasuryAccountKind)account.Kind != TreasuryAccountKind.PettyCashFund)
            {
                throw new TreasuryDomainException(
                    TreasuryAccountRules.InvalidPettyCashReplenishmentErrorCode,
                    "Petty cash replenishment is only valid for PettyCashFund treasury accounts.");
            }

            var currentBalance = await _store.GetGlBookBalanceAsync(
                actor.CompanyId,
                account.GlAccountId,
                command.AdjustmentDate,
                account.CurrencyCode,
                company.BaseCurrencyCode,
                cancellationToken);

            TreasuryAccountRules.EnsureValidPettyCashReplenishment(
                currentBalance,
                command.Amount,
                account.ImprestLimit,
                currency.Scale);
        }

        decimal baseAmount;
        decimal effectiveRate;
        if (string.Equals(currency.Code, baseCurrency.Code, StringComparison.Ordinal))
        {
            if (command.ExchangeRate != 1m)
            {
                throw new TreasuryDomainException(
                    BaseCurrencyRateMustBeOneErrorCode,
                    "Exchange rate must be 1 for base-currency treasury adjustments.");
            }

            baseAmount = CurrencyRules.RoundMonetary(command.Amount, baseCurrency.Scale);
            effectiveRate = 1m;
        }
        else
        {
            await EnsureMatchesActiveExchangeRateAsync(
                actor.CompanyId,
                currency.Code,
                baseCurrency.Code,
                command.AdjustmentDate,
                command.ExchangeRate,
                cancellationToken);

            var quote = new ExchangeRateQuote(
                currency.Code,
                baseCurrency.Code,
                command.ExchangeRate,
                command.AdjustmentDate,
                "TreasuryAdjustment",
                null);
            var conversion = CurrencyMath.ConvertToBase(
                new CurrencyAmount(currency.Code, command.Amount),
                currency,
                baseCurrency,
                quote);
            if (!conversion.IsValid || conversion.Result is null)
            {
                throw new TreasuryDomainException(
                    InvalidAdjustmentErrorCode,
                    string.Join(" ", conversion.Errors));
            }

            baseAmount = conversion.Result.BaseAmount.Amount;
            effectiveRate = command.ExchangeRate;
        }

        var occurredAtUtc = _timeProvider.GetUtcNow();
        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            AdjustmentWorkflowPolicyKey,
            AccountWorkflowSubjectType,
            account.Id,
            BuildAdjustmentWorkflowBinding(
                account.Id,
                offsetAccount.Id,
                command.Kind,
                command.AdjustmentDate,
                command.Amount),
            occurredAtUtc,
            cancellationToken);

        var saved = await _store.PostAdjustmentAsync(
            actor.CompanyId,
            command.CommandId,
            account,
            offsetAccount.Id,
            command.Kind,
            command.AdjustmentDate,
            command.Amount,
            effectiveRate,
            baseAmount,
            baseCurrency.Code,
            command.Description.Trim(),
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);

        return MapAdjustmentView(saved);
    }

    public async Task<TreasuryAdjustmentView> ReverseAdjustmentAsync(
        TreasuryActor actor,
        ReverseTreasuryAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.TreasuryPost);

        if (command.CommandId == Guid.Empty)
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required to reverse a treasury adjustment.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new TreasuryDomainException(
                InvalidCommandErrorCode,
                "A reversal reason is required to reverse a treasury adjustment.");
        }

        var expectedRowVersion = ParseRowVersion(command.RowVersion);
        var saved = await _store.ReverseAdjustmentAsync(
            actor.CompanyId,
            command.AdjustmentId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapAdjustmentView(saved);
    }

    public async Task<TreasuryCashPositionView> GetCashPositionAsync(
        TreasuryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.TreasuryView);

        if (asOfDate == default)
        {
            asOfDate = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        }

        var data = await _store.LoadCashPositionDataAsync(actor.CompanyId, asOfDate, cancellationToken);
        if (data is null)
        {
            throw new TreasuryDomainException(
                CompanyNotFoundErrorCode,
                $"Company {actor.CompanyId} was not found.");
        }

        var baseCurrency = new CurrencyDefinition(
            data.Company.BaseCurrencyCode,
            data.Company.BaseCurrencyScale);

        CurrencyDefinition ResolveCurrencyDef(string code)
        {
            var normalized = NormalizeCurrencyCode(code);
            var scale = data.CurrencyScales.TryGetValue(normalized, out var configuredScale)
                ? configuredScale
                : string.Equals(normalized, baseCurrency.Code, StringComparison.Ordinal)
                    ? baseCurrency.Scale
                    : (byte)2;
            return new CurrencyDefinition(normalized, scale);
        }

        ExchangeRateQuote? ResolveQuote(string code)
        {
            var normalized = NormalizeCurrencyCode(code);
            if (string.Equals(normalized, baseCurrency.Code, StringComparison.Ordinal))
            {
                return null;
            }

            if (data.LatestRatesToBase.TryGetValue(normalized, out var rate) && rate > 0m)
            {
                return new ExchangeRateQuote(
                    normalized,
                    baseCurrency.Code,
                    rate,
                    asOfDate,
                    "LatestRate",
                    null);
            }

            return null;
        }

        var accountSnapshots = data.Accounts
            .Select(item =>
            {
                var currencyDef = ResolveCurrencyDef(item.Account.CurrencyCode);
                return new TreasuryAccountBalanceSnapshot(
                    ToDeterministicGuid(item.Account.Id),
                    item.Account.Code,
                    item.Account.Name,
                    (TreasuryAccountKind)item.Account.Kind,
                    currencyDef,
                    CurrencyRules.RoundMonetary(item.NativeBalance, currencyDef.Scale),
                    ResolveQuote(currencyDef.Code));
            })
            .ToArray();

        var chequeItems = data.ActiveCheques
            .Select(cheque =>
            {
                var currencyDef = ResolveCurrencyDef(cheque.CurrencyCode);
                return new ForecastChequeItem(
                    ToDeterministicGuid(cheque.Id),
                    cheque.ChequeNumber,
                    (ChequeDirection)cheque.Direction,
                    (ChequeStatus)cheque.Status,
                    cheque.MaturityDate,
                    currencyDef,
                    CurrencyRules.RoundMonetary(cheque.Amount, currencyDef.Scale),
                    ResolveQuote(currencyDef.Code));
            })
            .ToArray();

        var openDocItems = data.OpenDocuments
            .Select(doc =>
            {
                var currencyDef = ResolveCurrencyDef(doc.CurrencyCode);
                return new ForecastOpenDocumentItem(
                    ToDeterministicGuid(doc.DocumentId),
                    doc.DocumentNumber,
                    doc.IsReceivable,
                    doc.DueDate,
                    currencyDef,
                    CurrencyRules.RoundMonetary(doc.OpenAmount, currencyDef.Scale),
                    ResolveQuote(currencyDef.Code));
            })
            .ToArray();

        var report = CashPositionAndForecastRules.Calculate(
            asOfDate,
            baseCurrency,
            accountSnapshots,
            chequeItems,
            openDocItems);

        return new TreasuryCashPositionView(
            report.AsOfDate,
            report.BaseCurrencyCode,
            report.TotalConsolidatedBalanceBase,
            report.AccountPositions
                .Select(pos => new CashPositionAccountView(
                    FromDeterministicGuid(pos.TreasuryAccountId),
                    pos.AccountCode,
                    pos.AccountName,
                    pos.Kind.ToString(),
                    pos.NativeCurrencyCode,
                    pos.NativeBalance,
                    pos.BaseBalance))
                .ToArray(),
            report.ForecastBuckets
                .Select(bucket => new CashForecastBucketView(
                    $"Next {bucket.HorizonDays} Days",
                    bucket.HorizonDays,
                    bucket.TotalInflowsBase,
                    bucket.TotalOutflowsBase,
                    bucket.NetBucketMovementBase,
                    bucket.ProjectedClosingBalanceBase))
                .ToArray());
    }

    private async Task<TreasuryCompanyContext> RequireCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        var company = await _store.GetCompanyContextAsync(companyId, cancellationToken);
        if (company is null)
        {
            throw new TreasuryDomainException(
                CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }

        return company;
    }

    private async Task<TreasuryAccountRecord> RequireTreasuryAccountAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken)
    {
        var account = await _store.GetTreasuryAccountByIdAsync(companyId, treasuryAccountId, cancellationToken);
        if (account is null)
        {
            throw new TreasuryDomainException(
                AccountNotFoundErrorCode,
                $"Treasury account {treasuryAccountId} was not found.");
        }

        return account;
    }

    private async Task<TreasuryReconciliationBundle> RequireReconciliationBundleAsync(
        long companyId,
        long reconciliationId,
        CancellationToken cancellationToken)
    {
        var bundle = await _store.GetReconciliationBundleAsync(companyId, reconciliationId, cancellationToken);
        if (bundle is null)
        {
            throw new TreasuryDomainException(
                ReconciliationNotFoundErrorCode,
                $"Bank reconciliation {reconciliationId} was not found.");
        }

        return bundle;
    }

    private async Task<TreasuryCurrencyInfo> ResolveCurrencyAsync(
        long companyId,
        string currencyCode,
        TreasuryCompanyContext company,
        CancellationToken cancellationToken)
    {
        var currency = await _store.GetCurrencyAsync(companyId, currencyCode, cancellationToken);
        if (currency is not null)
        {
            if (!currency.IsActive)
            {
                throw new TreasuryDomainException(
                    CurrencyNotFoundErrorCode,
                    $"Currency '{currencyCode}' is inactive.");
            }

            return currency;
        }

        if (string.Equals(currencyCode, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return new TreasuryCurrencyInfo(company.BaseCurrencyCode, company.BaseCurrencyScale, true);
        }

        throw new TreasuryDomainException(
            CurrencyNotFoundErrorCode,
            $"Currency '{currencyCode}' is not configured for this company.");
    }

    private async Task EnsureMatchesActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        decimal requestedRate,
        CancellationToken cancellationToken)
    {
        var activeRate = await _store.GetActiveExchangeRateAsync(
            companyId,
            transactionCurrencyCode,
            baseCurrencyCode,
            effectiveDate,
            cancellationToken);
        if (activeRate.HasValue && requestedRate != activeRate.Value)
        {
            throw new TreasuryDomainException(
                ExchangeRateMismatchErrorCode,
                $"Exchange rate {requestedRate} for {transactionCurrencyCode}/{baseCurrencyCode} does not match the active registered rate {activeRate.Value} on or before {effectiveDate:yyyy-MM-dd}.");
        }
    }

    private static void EnsurePermission(TreasuryActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new TreasuryDomainException(
                PermissionDeniedErrorCode,
                $"Actor lacks required permission '{permission}'.");
        }
    }

    private static string NormalizeCurrencyCode(string currencyCode) =>
        string.IsNullOrWhiteSpace(currencyCode)
            ? string.Empty
            : currencyCode.Trim().ToUpperInvariant();

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] ParseRowVersion(string rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            throw new TreasuryDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion is required.");
        }

        try
        {
            var bytes = Convert.FromBase64String(rowVersion.Trim());
            if (bytes.Length == 0)
            {
                throw new TreasuryDomainException(
                    InvalidRowVersionErrorCode,
                    "RowVersion must not be empty.");
            }

            return bytes;
        }
        catch (FormatException ex)
        {
            throw new TreasuryDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion must be a valid base64 string.",
                ex);
        }
    }

    private static string EncodeRowVersion(byte[] rowVersion) =>
        rowVersion.Length == 0 ? string.Empty : Convert.ToBase64String(rowVersion);

    private static Guid ToDeterministicGuid(long id)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, id);
        bytes[15] = 1;
        return new Guid(bytes);
    }

    private static long FromDeterministicGuid(Guid guid)
    {
        Span<byte> bytes = stackalloc byte[16];
        guid.TryWriteBytes(bytes);
        return BinaryPrimitives.ReadInt64LittleEndian(bytes);
    }

    private static List<IReadOnlyList<string>> ParseCsvRows(string csvContent)
    {
        var rows = new List<IReadOnlyList<string>>();
        var currentRow = new List<string>();
        var currentField = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csvContent.Length; i++)
        {
            var c = csvContent[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csvContent.Length && csvContent[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < csvContent.Length && csvContent[i + 1] == '\n')
                    {
                        i++;
                    }

                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else
                {
                    currentField.Append(c);
                }
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            rows.Add(currentRow.ToArray());
        }

        return rows;
    }

    private static TreasuryAccountView MapAccountView(TreasuryAccountRecord record) =>
        new(
            record.Id,
            record.CompanyId,
            record.Code,
            record.Name,
            ((TreasuryAccountKind)record.Kind).ToString(),
            record.GlAccountId,
            record.CurrencyCode,
            record.BankName,
            record.AccountNumberOrIban,
            record.SwiftBic,
            record.OverdraftLimit,
            record.ImprestLimit,
            record.CustodianUserId,
            record.IsActive,
            EncodeRowVersion(record.RowVersion));

    private static BankStatementLineView MapStatementLineView(BankStatementLineRecord line) =>
        new(
            line.Id,
            line.LineNumber,
            line.BookingDate,
            line.ValueDate,
            line.Description,
            line.Reference,
            line.DebitAmount,
            line.CreditAmount,
            line.SignedAmount,
            ((BankStatementLineStatus)line.Status).ToString());

    private static BankReconciliationView MapReconciliationView(TreasuryReconciliationBundle bundle)
    {
        var rec = bundle.Reconciliation;
        var matchedStatementCount = bundle.StatementLines.Count(
            l => (BankStatementLineStatus)l.Status == BankStatementLineStatus.Matched);
        var unmatchedStatementCount = bundle.StatementLines.Count(
            l => (BankStatementLineStatus)l.Status == BankStatementLineStatus.Unmatched);

        return new BankReconciliationView(
            rec.Id,
            rec.TreasuryAccountId,
            rec.BankStatementImportId,
            rec.StatementDate,
            rec.BookBalance,
            rec.StatementClosingBalance,
            rec.OutstandingDepositsTotal,
            rec.UnpresentedChequesTotal,
            rec.Difference,
            ((BankReconciliationStatus)rec.Status).ToString(),
            matchedStatementCount,
            unmatchedStatementCount,
            rec.FinalizedAtUtc,
            EncodeRowVersion(rec.RowVersion));
    }

    private static ChequeView MapChequeView(ChequeRegisterRecord cheque) =>
        new(
            cheque.Id,
            cheque.TreasuryAccountId,
            ((ChequeDirection)cheque.Direction).ToString(),
            cheque.ChequeNumber,
            cheque.PartyId,
            cheque.VoucherId,
            cheque.ClearingJournalEntryId,
            cheque.IssueDate,
            cheque.MaturityDate,
            ChequeLifecycleRules.IsPostDated(cheque.IssueDate, cheque.MaturityDate),
            cheque.Amount,
            cheque.CurrencyCode,
            ((ChequeStatus)cheque.Status).ToString(),
            cheque.BounceReason,
            EncodeRowVersion(cheque.RowVersion));

    private static TreasuryTransferView MapTransferView(TreasuryTransferRecord transfer) =>
        new(
            transfer.Id,
            transfer.TransferNumber,
            transfer.SourceTreasuryAccountId,
            transfer.DestinationTreasuryAccountId,
            transfer.TransferDate,
            transfer.SourceAmount,
            transfer.SourceCurrencyCode,
            transfer.ExchangeRate,
            transfer.BaseAmount,
            transfer.JournalEntryId,
            ((TreasuryTransferStatus)transfer.Status).ToString(),
            transfer.Description,
            EncodeRowVersion(transfer.RowVersion));

    private static TreasuryAdjustmentView MapAdjustmentView(TreasuryAdjustmentRecord adjustment) =>
        new(
            adjustment.Id,
            adjustment.AdjustmentNumber,
            adjustment.TreasuryAccountId,
            adjustment.OffsetAccountId,
            ((TreasuryAdjustmentKind)adjustment.Kind).ToString(),
            adjustment.AdjustmentDate,
            adjustment.Amount,
            adjustment.CurrencyCode,
            adjustment.ExchangeRate,
            adjustment.BaseAmount,
            adjustment.JournalEntryId,
            ((TreasuryTransferStatus)adjustment.Status).ToString(),
            adjustment.Description,
            EncodeRowVersion(adjustment.RowVersion));

    private async Task EnsureWorkflowApprovedIfRequiredAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        WorkflowPayloadBinding binding,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (_workflowApprovalGate is null)
        {
            return;
        }

        var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
            companyId,
            policyKey,
            occurredAtUtc.UtcDateTime,
            cancellationToken);
        if (!isPolicyRequired)
        {
            return;
        }

        var gateResult = await _workflowApprovalGate.CheckAsync(
            companyId,
            policyKey,
            subjectType,
            subjectId,
            binding,
            cancellationToken);
        if (gateResult.Status != WorkflowApprovalGateStatus.Approved)
        {
            throw new TreasuryDomainException(
                WorkflowApprovalRequiredErrorCode,
                gateResult.Message ?? $"An approved '{policyKey}' workflow is required before posting this treasury operation.");
        }
    }
}
