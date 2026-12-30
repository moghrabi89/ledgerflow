using System.Data;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Vouchers;

public sealed partial class EfVoucherDraftStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : IVoucherDraftStore, IVoucherReversalStore
{
    private static readonly JsonSerializerOptions CommandResultJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;
    private readonly IFinancialTransactionFaultInjector _faultInjector =
        faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;

    public async Task<VoucherSnapshot?> GetAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadSnapshotAsync(context, companyId, voucherId, cancellationToken);
    }

    public async Task<VoucherStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        if (!Enum.IsDefined(mutation.VoucherType))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        var voucherTypeCode = VoucherTypeCode(mutation.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(mutation.VoucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = new Voucher
        {
            CompanyId = companyId,
            VoucherType = voucherTypeCode,
            VoucherNo = null,
            VoucherDate = mutation.VoucherDate,
            PostingDate = mutation.PostingDate,
            CashBankAccountId = mutation.CashBankAccountId,
            PrimaryPartyId = mutation.PrimaryPartyId,
            CounterpartyName = mutation.CounterpartyName,
            ReferenceNo = mutation.ReferenceNo,
            PaymentMethod = (byte)mutation.PaymentMethod,
            Description = mutation.Description,
            Amount = mutation.Amount,
            Status = (byte)VoucherStatus.Draft,
            JournalEntryId = null,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.Vouchers.Add(voucher);
        await context.SaveChangesAsync(cancellationToken);

        context.VoucherLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                voucher.Id,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_CREATED",
            EntityType = "Voucher",
            EntityId = voucher.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = AuditState(voucher, mutation.Lines)
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new VoucherStoreWriteResult(
            VoucherStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, voucher.Id, cancellationToken));
    }

    public async Task<VoucherStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!Enum.IsDefined(mutation.VoucherType))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        var voucherTypeCode = VoucherTypeCode(mutation.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(mutation.VoucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.NotFound, null);
        }

        if (!string.Equals(voucher.VoucherType, voucherTypeCode, StringComparison.Ordinal))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        if ((VoucherStatus)voucher.Status != VoucherStatus.Draft)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.LifecycleConflict, null);
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        var beforeLines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        var beforeJson = AuditState(voucher, beforeLines);

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        voucher.VoucherDate = mutation.VoucherDate;
        voucher.PostingDate = mutation.PostingDate;
        voucher.CashBankAccountId = mutation.CashBankAccountId;
        voucher.PrimaryPartyId = mutation.PrimaryPartyId;
        voucher.CounterpartyName = mutation.CounterpartyName;
        voucher.ReferenceNo = mutation.ReferenceNo;
        voucher.PaymentMethod = (byte)mutation.PaymentMethod;
        voucher.Description = mutation.Description;
        voucher.Amount = mutation.Amount;
        voucher.UpdatedByUserId = userId;
        voucher.UpdatedAtUtc = occurredAtUtc;

        await context.VoucherLines
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .ExecuteDeleteAsync(cancellationToken);

        context.VoucherLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                voucherId,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_EDITED",
            EntityType = "Voucher",
            EntityId = voucherId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson,
            AfterJson = AuditState(voucher, mutation.Lines)
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);

        return new VoucherStoreWriteResult(
            VoucherStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, voucherId, cancellationToken));
    }

    public async Task<VoucherStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.NotFound, null);
        }

        var voucherType = VoucherTypeFromCode(voucher.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(voucherType);

        if ((VoucherStatus)voucher.Status != VoucherStatus.Draft)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.LifecycleConflict, null);
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        var lines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        var beforeJson = AuditState(voucher, lines);

        await context.VoucherLines
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .ExecuteDeleteAsync(cancellationToken);

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        context.Vouchers.Remove(voucher);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_DISCARDED",
            EntityType = "Voucher",
            EntityId = voucherId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return new VoucherStoreWriteResult(VoucherStoreWriteStatus.Success, null);
    }

    private static async Task<Voucher?> LockVoucherAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken) =>
        await context.Vouchers
            .FromSql(
                $"SELECT * FROM [acct].[Voucher] WITH (UPDLOCK, HOLDLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {voucherId}")
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<VoucherSnapshot?> LoadSnapshotAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        var voucher = await context.Vouchers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.Id == voucherId,
                cancellationToken);

        if (voucher is null)
        {
            return null;
        }

        var lines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        return ToSnapshot(voucher, lines);
    }

    private static async Task<VoucherLine[]> LoadLinesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken) =>
        await context.VoucherLines
            .AsNoTracking()
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .OrderBy(line => line.LineNo)
            .ThenBy(line => line.Id)
            .ToArrayAsync(cancellationToken);

    private static VoucherLine NewLine(
        long companyId,
        long voucherId,
        VoucherLineMutation mutation,
        DateTime occurredAtUtc) =>
        new()
        {
            CompanyId = companyId,
            VoucherId = voucherId,
            LineNo = mutation.LineNo,
            AccountId = mutation.AccountId,
            PartyId = mutation.PartyId,
            Amount = mutation.Amount,
            Description = mutation.Description,
            ReferenceNo = mutation.ReferenceNo,
            CreatedAtUtc = occurredAtUtc
        };

    private static VoucherSnapshot ToSnapshot(
        Voucher voucher,
        IReadOnlyList<VoucherLine> lines) =>
        new(
            voucher.Id,
            voucher.CompanyId,
            string.Equals(voucher.VoucherType, "R", StringComparison.Ordinal)
                ? VoucherType.Receipt
                : VoucherType.Payment,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            (VoucherStatus)voucher.Status,
            voucher.JournalEntryId,
            voucher.CreatedByUserId,
            voucher.CreatedAtUtc,
            voucher.PostedByUserId,
            voucher.PostedAtUtc,
            voucher.RowVersion.ToArray(),
            lines.Select(line => new VoucherLineSnapshot(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private static async Task<VoucherPostingPreparation> ValidatePostingStateAsync(
        LedgerFlowDbContext context,
        Voucher voucher,
        VoucherLine[] voucherLines,
        VoucherPostingBehavior behavior,
        CancellationToken cancellationToken)
    {
        var issues = new List<VoucherIssue>();
        var voucherName = behavior.DisplayName;

        if (voucherLines.Length == 0)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ValidationFailed,
                $"A {voucherName} must contain at least one allocation line."));
        }

        var calculatedAmount = voucherLines.Sum(line => line.Amount);
        if (calculatedAmount != voucher.Amount)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.VoucherAmountMismatch,
                $"{voucherName} allocation line total does not equal the Voucher amount."));
        }

        var periodCandidates = await (
            from period in context.AccountingPeriods
            join fiscalYear in context.FiscalYears
                on new { period.CompanyId, period.FiscalYearId }
                equals new { fiscalYear.CompanyId, FiscalYearId = fiscalYear.Id }
            where
                period.CompanyId == voucher.CompanyId &&
                period.StartDate <= voucher.PostingDate &&
                period.EndDate >= voucher.PostingDate
            select new
            {
                FiscalYear = fiscalYear,
                Period = period
            })
            .ToArrayAsync(cancellationToken);

        long fiscalYearId = 0;
        long accountingPeriodId = 0;
        if (periodCandidates.Length != 1)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.PeriodNotFound,
                periodCandidates.Length == 0
                    ? $"{voucherName} posting date does not belong to an accounting period."
                    : $"{voucherName} posting date resolves to more than one accounting period."));
        }
        else
        {
            var candidate = periodCandidates[0];
            fiscalYearId = candidate.FiscalYear.Id;
            accountingPeriodId = candidate.Period.Id;

            if (candidate.FiscalYear.Status != 0 ||
                candidate.FiscalYear.ClosedAtUtc.HasValue ||
                voucher.PostingDate < candidate.FiscalYear.StartDate ||
                voucher.PostingDate > candidate.FiscalYear.EndDate)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PostingDateOutsidePeriod,
                    $"{voucherName} posting date does not resolve to an open fiscal year."));
            }

            if (candidate.Period.Status != (byte)AccountingPeriodStatus.Open)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PeriodLocked,
                    candidate.Period.Status == (byte)AccountingPeriodStatus.SoftClosed
                        ? $"{voucherName} posting period is soft-closed."
                        : $"{voucherName} posting period is locked."));
            }
        }

        var accountIds = voucherLines
            .Select(line => line.AccountId)
            .Append(voucher.CashBankAccountId)
            .Distinct()
            .ToArray();
        var accounts = await context.Accounts
            .Where(account =>
                account.CompanyId == voucher.CompanyId &&
                accountIds.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, cancellationToken);

        if (!accounts.TryGetValue(voucher.CashBankAccountId, out var cashBankAccount))
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ResourceNotFound,
                "Cash/Bank Account was not found in the authenticated company."));
        }
        else
        {
            if (!cashBankAccount.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInactive,
                    "Cash/Bank Account is inactive."));
            }

            if (!cashBankAccount.IsPostingAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountNotPosting,
                    "Cash/Bank Account is not a posting account."));
            }

            if (!cashBankAccount.IsCashAccount && !cashBankAccount.IsBankAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.CashBankAccountInvalid,
                    $"{voucherName} CashBankAccountId must reference a Cash or Bank account."));
            }
            else
            {
                var treasuryAccount = await context.TreasuryAccounts
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        account =>
                            account.CompanyId == voucher.CompanyId &&
                            account.GlAccountId == voucher.CashBankAccountId,
                        cancellationToken);
                if (treasuryAccount is not null)
                {
                    var baseCurrencyCode = await context.Companies
                        .AsNoTracking()
                        .Where(company => company.Id == voucher.CompanyId)
                        .Select(company => company.BaseCurrencyCode)
                        .SingleOrDefaultAsync(cancellationToken);
                    if (!string.IsNullOrWhiteSpace(baseCurrencyCode) &&
                        !string.Equals(
                            treasuryAccount.CurrencyCode,
                            baseCurrencyCode,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        issues.Add(new VoucherIssue(
                            VoucherIssueCodes.FxBankAccountNotSupported,
                            $"{voucherName} cannot post directly to foreign-currency treasury account '{treasuryAccount.Code}' ({treasuryAccount.CurrencyCode}); base currency is {baseCurrencyCode}."));
                    }
                }
            }
        }

        var partyIds = voucherLines
            .Where(line => line.PartyId.HasValue)
            .Select(line => line.PartyId.GetValueOrDefault())
            .Append(voucher.PrimaryPartyId.GetValueOrDefault())
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        var parties = await context.Parties
            .Where(party =>
                party.CompanyId == voucher.CompanyId &&
                partyIds.Contains(party.Id))
            .ToDictionaryAsync(party => party.Id, cancellationToken);

        if (voucher.PrimaryPartyId is { } primaryPartyId)
        {
            if (!parties.TryGetValue(primaryPartyId, out var primaryParty))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    "Primary Party was not found in the authenticated company."));
            }
            else
            {
                if (!primaryParty.IsActive)
                {
                    issues.Add(new VoucherIssue(
                        VoucherIssueCodes.PartyInactive,
                        "Primary Party is inactive."));
                }

                var primaryPartyType = (PartyType)primaryParty.PartyType;
                var validPrimaryRole = behavior.VoucherType switch
                {
                    VoucherType.Receipt =>
                        primaryPartyType is PartyType.Customer or PartyType.Both,
                    VoucherType.Payment =>
                        primaryPartyType is PartyType.Supplier or PartyType.Both,
                    _ => false
                };
                if (!validPrimaryRole)
                {
                    var expectedRole = behavior.VoucherType == VoucherType.Receipt
                        ? "Customer or Both"
                        : "Supplier or Both";
                    issues.Add(new VoucherIssue(
                        VoucherIssueCodes.PartyInvalidRole,
                        $"{voucherName} Primary Party must be {expectedRole}."));
                }
            }
        }

        foreach (var line in voucherLines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Account was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!account.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInactive,
                    $"{voucherName} allocation Account is inactive.",
                    line.LineNo));
            }

            if (!account.IsPostingAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountNotPosting,
                    $"{voucherName} allocation Account is not a posting account.",
                    line.LineNo));
            }

            var requiredRole = RequiredPartyRole(account);
            var partyRequired = account.RequiresParty ||
                                (account.IsControlAccount &&
                                 (ControlAccountType)account.ControlAccountType is
                                     ControlAccountType.AccountsReceivable or
                                     ControlAccountType.AccountsPayable);

            if (HasInvalidPartyConfiguration(account))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInvalidControlType,
                    $"{voucherName} allocation Account has inconsistent Party/control-account configuration.",
                    line.LineNo));
            }

            if (partyRequired && line.PartyId is null)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountPartyRequired,
                    $"{voucherName} allocation Account requires a Party.",
                    line.LineNo));
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!parties.TryGetValue(partyId, out var party))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Party was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!party.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PartyInactive,
                    $"{voucherName} allocation Party is inactive.",
                    line.LineNo));
            }

            if (!IsPartyRoleAllowed(requiredRole, (PartyType)party.PartyType))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PartyInvalidRole,
                    $"{voucherName} allocation Party role is incompatible with the Account requirement.",
                    line.LineNo));
            }
        }

        var generatedDefinition = new JournalDraftDefinition(
            behavior.JournalType,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.ReferenceNo,
            voucher.Description,
            BuildJournalDefinitions(
                voucher,
                voucherLines,
                behavior.VoucherType));

        foreach (var error in JournalRules.ValidateForPosting(generatedDefinition))
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ValidationFailed,
                error));
        }

        return new VoucherPostingPreparation(
            fiscalYearId,
            accountingPeriodId,
            issues);
    }

    private static List<JournalLineDefinition> BuildJournalDefinitions(
        Voucher voucher,
        IReadOnlyList<VoucherLine> voucherLines,
        VoucherType voucherType)
    {
        if (voucherType == VoucherType.Receipt)
        {
            var receiptLines = new List<JournalLineDefinition>
            {
                new(
                    1,
                    voucher.CashBankAccountId,
                    null,
                    voucher.Amount,
                    0m,
                    voucher.Description,
                    voucher.ReferenceNo)
            };

            receiptLines.AddRange(
                voucherLines
                    .OrderBy(line => line.LineNo)
                    .Select((line, index) => new JournalLineDefinition(
                        index + 2,
                        line.AccountId,
                        line.PartyId,
                        0m,
                        line.Amount,
                        line.Description,
                        line.ReferenceNo)));

            return receiptLines;
        }

        if (voucherType != VoucherType.Payment)
        {
            throw new InvalidOperationException("Unknown Voucher type.");
        }

        var paymentLines = voucherLines
            .OrderBy(line => line.LineNo)
            .Select((line, index) => new JournalLineDefinition(
                index + 1,
                line.AccountId,
                line.PartyId,
                line.Amount,
                0m,
                line.Description,
                line.ReferenceNo))
            .ToList();

        paymentLines.Add(new JournalLineDefinition(
            paymentLines.Count + 1,
            voucher.CashBankAccountId,
            null,
            0m,
            voucher.Amount,
            voucher.Description,
            voucher.ReferenceNo));

        return paymentLines;
    }

    private static JournalEntryLine[] BuildJournalLines(
        long companyId,
        long journalId,
        Voucher voucher,
        IReadOnlyList<VoucherLine> voucherLines,
        VoucherType voucherType,
        DateTime occurredAtUtc)
    {
        if (voucherType == VoucherType.Receipt)
        {
            var receiptLines = new List<JournalEntryLine>
            {
                new()
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = 1,
                    AccountId = voucher.CashBankAccountId,
                    PartyId = null,
                    SourceVoucherLineId = null,
                    Debit = voucher.Amount,
                    Credit = 0m,
                    Description = voucher.Description,
                    ReferenceNo = voucher.ReferenceNo,
                    CreatedAtUtc = occurredAtUtc
                }
            };

            receiptLines.AddRange(
                voucherLines
                    .OrderBy(line => line.LineNo)
                    .Select((line, index) => new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journalId,
                        LineNo = index + 2,
                        AccountId = line.AccountId,
                        PartyId = line.PartyId,
                        SourceVoucherLineId = line.Id,
                        Debit = 0m,
                        Credit = line.Amount,
                        Description = line.Description,
                        ReferenceNo = line.ReferenceNo,
                        CreatedAtUtc = occurredAtUtc
                    }));

            return receiptLines.ToArray();
        }

        if (voucherType != VoucherType.Payment)
        {
            throw new InvalidOperationException("Unknown Voucher type.");
        }

        var paymentLines = voucherLines
            .OrderBy(line => line.LineNo)
            .Select((line, index) => new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journalId,
                LineNo = index + 1,
                AccountId = line.AccountId,
                PartyId = line.PartyId,
                SourceVoucherLineId = line.Id,
                Debit = line.Amount,
                Credit = 0m,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredAtUtc
            })
            .ToList();

        paymentLines.Add(new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journalId,
            LineNo = paymentLines.Count + 1,
            AccountId = voucher.CashBankAccountId,
            PartyId = null,
            SourceVoucherLineId = null,
            Debit = 0m,
            Credit = voucher.Amount,
            Description = voucher.Description,
            ReferenceNo = voucher.ReferenceNo,
            CreatedAtUtc = occurredAtUtc
        });

        return paymentLines.ToArray();
    }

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

    private static bool HasInvalidPartyConfiguration(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement == PartyRoleRequirement.None
                : (PartyRoleRequirement)account.PartyRoleRequirement != PartyRoleRequirement.None;
        }

        if (!account.RequiresParty)
        {
            return true;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.CustomerOrBoth or PartyRoleRequirement.AnyParty),
            ControlAccountType.AccountsPayable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.SupplierOrBoth or PartyRoleRequirement.AnyParty),
            _ => true
        };
    }

    private static bool IsPartyRoleAllowed(
        PartyRoleRequirement requirement,
        PartyType partyType) =>
        requirement switch
        {
            PartyRoleRequirement.None => true,
            PartyRoleRequirement.AnyParty => true,
            PartyRoleRequirement.CustomerOrBoth =>
                partyType is PartyType.Customer or PartyType.Both,
            PartyRoleRequirement.SupplierOrBoth =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };

    private static string VoucherTypeCode(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => "R",
            VoucherType.Payment => "P",
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static VoucherType VoucherTypeFromCode(string voucherType) =>
        voucherType switch
        {
            "R" => VoucherType.Receipt,
            "P" => VoucherType.Payment,
            _ => throw new InvalidOperationException("Unknown persisted Voucher type.")
        };

    private static string VoucherAuditPrefix(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => "RECEIPT",
            VoucherType.Payment => "PAYMENT",
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static string AuditState(
        Voucher voucher,
        IReadOnlyList<VoucherLineMutation> lines) =>
        JsonSerializer.Serialize(new
        {
            voucher.Id,
            voucher.VoucherType,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            PaymentMethod = (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            Status = (VoucherStatus)voucher.Status,
            Lines = lines
        });

    private static string AuditState(
        Voucher voucher,
        IReadOnlyList<VoucherLine> lines) =>
        JsonSerializer.Serialize(new
        {
            voucher.Id,
            voucher.VoucherType,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            PaymentMethod = (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            Status = (VoucherStatus)voucher.Status,
            Lines = lines.Select(line => new
            {
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo
            }).ToArray()
        });

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow database connection string is not configured.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
