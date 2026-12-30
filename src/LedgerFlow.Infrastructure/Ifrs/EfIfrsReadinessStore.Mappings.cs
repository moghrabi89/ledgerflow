using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Ifrs;

public sealed partial class EfIfrsReadinessStore
{
    public async Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
        long companyId,
        string? mappingCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query = context.ReportMappingVersions
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(mappingCode))
        {
            var normalizedCode = mappingCode.Trim();
            query = query.Where(m => m.MappingCode == normalizedCode);
        }

        var records = await query
            .OrderBy(m => m.MappingCode)
            .ThenByDescending(m => m.VersionNumber)
            .ToArrayAsync(cancellationToken);

        return await MapReportMappingVersionsAsync(context, companyId, records, cancellationToken);
    }

    public async Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.ReportMappingVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.CompanyId == companyId && m.Id == reportMappingVersionId,
                cancellationToken);

        if (record is null)
        {
            return null;
        }

        var mapped = await MapReportMappingVersionsAsync(context, companyId, [record], cancellationToken);
        return mapped[0];
    }

    public async Task<MappingActivationWorkflowContext?> GetMappingActivationWorkflowContextAsync(
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var record = await context.ReportMappingVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.CompanyId == companyId && m.Id == reportMappingVersionId,
                cancellationToken);

        return record is null
            ? null
            : new MappingActivationWorkflowContext(
                record.Id,
                record.MappingCode,
                (IfrsEntityReportingProfile)record.EntityProfile,
                record.VersionNumber,
                record.EffectiveFrom,
                record.EffectiveTo,
                (ReportMappingVersionStatus)record.Status,
                record.RowVersion.ToArray());
    }

    public async Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
        long companyId,
        CreateReportMappingVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.MappingCode?.Trim() ?? string.Empty;
        var normalizedNameEn = command.NameEn?.Trim() ?? string.Empty;
        var normalizedNameAr = command.NameAr?.Trim() ?? string.Empty;
        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);

        ValidateCreateMappingDraftInputs(
            normalizedCode,
            normalizedNameEn,
            normalizedNameAr,
            command.EntityProfile,
            command.EffectiveFrom,
            command.EffectiveTo,
            command.Lines,
            command.AccountMappings);

        var canonicalLines = string.Join(
            ';',
            command.Lines
                .OrderBy(l => l.LineCode.Trim(), StringComparer.Ordinal)
                .Select(l => $"{l.LineCode.Trim()}|{(byte)l.StatementKind}|{l.SectionCode.Trim()}|{l.DisplayOrder}|{l.NameEn.Trim()}|{(l.NameAr ?? l.NameEn).Trim()}|{(byte)l.ExpectedAccountClass}|{l.IsContraAllowed}|{l.LinkedPolicyCode?.Trim() ?? string.Empty}"));
        var canonicalMappings = string.Join(
            ';',
            command.AccountMappings
                .OrderBy(a => a.AccountId)
                .ThenBy(a => a.LineCode.Trim(), StringComparer.Ordinal)
                .Select(a => $"{a.AccountId}|{a.LineCode.Trim()}"));

        var requestHash = ComputeRequestHash(
            $"{CommandTypeCreateMappingDraft}|{companyId}|{normalizedCode}|{normalizedNameEn}|{normalizedNameAr}|{(byte)command.EntityProfile}|{command.EffectiveFrom:yyyy-MM-dd}|{command.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}|{normalizedReviewer ?? string.Empty}|{canonicalLines}|{canonicalMappings}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeCreateMappingDraft, requestHash);
            return await LoadReportMappingVersionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        await EnsureCompanyExistsAsync(context, companyId, cancellationToken);

        var accountIds = command.AccountMappings.Select(a => a.AccountId).Distinct().ToArray();
        if (accountIds.Length > 0)
        {
            var existingAccountIds = await context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
                .Select(a => a.Id)
                .ToArrayAsync(cancellationToken);

            var existingSet = existingAccountIds.ToHashSet();
            var missingAccountId = accountIds.FirstOrDefault(id => !existingSet.Contains(id));
            if (missingAccountId != 0)
            {
                throw new IfrsDomainException(
                    ResourceNotFoundErrorCode,
                    $"Account {missingAccountId} was not found for company {companyId}.");
            }
        }

        var existingSeries = await LockMappingSeriesAsync(
            context,
            companyId,
            normalizedCode,
            cancellationToken);

        var nextVersionNumber = existingSeries.Length == 0
            ? 1
            : existingSeries.Max(m => m.VersionNumber) + 1;

        var versionRecord = new ReportMappingVersionRecord
        {
            CompanyId = companyId,
            MappingCode = normalizedCode,
            NameEn = normalizedNameEn,
            NameAr = normalizedNameAr,
            EntityProfile = (byte)command.EntityProfile,
            VersionNumber = nextVersionNumber,
            EffectiveFrom = command.EffectiveFrom,
            EffectiveTo = command.EffectiveTo,
            Status = (byte)ReportMappingVersionStatus.Draft,
            ReviewerReference = normalizedReviewer,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.ReportMappingVersions.Add(versionRecord);
        await SaveWithConcurrencyGuardAsync(context, TargetTypeReportMappingVersion, cancellationToken);

        var lineRecordsByCode = new Dictionary<string, ReportMappingLineRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in command.Lines)
        {
            var lineCode = line.LineCode.Trim();
            var lineRecord = new ReportMappingLineRecord
            {
                CompanyId = companyId,
                ReportMappingVersionId = versionRecord.Id,
                LineCode = lineCode,
                StatementKind = (byte)line.StatementKind,
                SectionCode = line.SectionCode.Trim(),
                DisplayOrder = line.DisplayOrder,
                NameEn = line.NameEn.Trim(),
                NameAr = string.IsNullOrWhiteSpace(line.NameAr) ? line.NameEn.Trim() : line.NameAr.Trim(),
                ExpectedAccountClass = (byte)line.ExpectedAccountClass,
                IsContraAllowed = line.IsContraAllowed,
                LinkedPolicyCode = line.LinkedPolicyCode?.Trim() ?? string.Empty
            };

            context.ReportMappingLines.Add(lineRecord);
            lineRecordsByCode[lineCode] = lineRecord;
        }

        await SaveWithConcurrencyGuardAsync(context, TargetTypeReportMappingVersion, cancellationToken);

        foreach (var accountMapping in command.AccountMappings)
        {
            var targetLine = lineRecordsByCode[accountMapping.LineCode.Trim()];
            context.ReportAccountMappings.Add(new ReportAccountMappingRecord
            {
                CompanyId = companyId,
                ReportMappingVersionId = versionRecord.Id,
                ReportMappingLineId = targetLine.Id,
                AccountId = accountMapping.AccountId,
                MappedByUserId = userId,
                MappedAtUtc = occurredAtUtc
            });
        }

        var afterJson = JsonSerializer.Serialize(new
        {
            versionRecord.Id,
            versionRecord.MappingCode,
            versionRecord.VersionNumber,
            entityProfile = command.EntityProfile.ToString(),
            versionRecord.EffectiveFrom,
            versionRecord.EffectiveTo,
            lineCount = command.Lines.Count,
            accountMappingCount = command.AccountMappings.Count,
            status = ReportMappingVersionStatus.Draft.ToString()
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeCreateMappingDraft,
            TargetTypeReportMappingVersion,
            versionRecord.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_MAPPING_CREATED",
            TargetTypeReportMappingVersion,
            versionRecord.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            null,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeReportMappingVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadReportMappingVersionOrThrowAsync(context, companyId, versionRecord.Id, cancellationToken);
    }

    public async Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
        long companyId,
        long reportMappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await EvaluateReportMappingCompletenessInternalAsync(
            context,
            companyId,
            reportMappingVersionId,
            fiscalYearId,
            cancellationToken);
    }

    public async Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
        long companyId,
        ActivateReportMappingVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var normalizedReviewer = NormalizeOptional(command.ReviewerReference);
        var requestHash = ComputeRequestHash(
            $"{CommandTypeActivateMapping}|{companyId}|{command.ReportMappingVersionId}|{command.FiscalYearId}|{command.RowVersion.Trim()}|{command.SupersedePriorActiveVersion}|{normalizedReviewer ?? string.Empty}|{command.WorkflowApprovalRequestId?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, CommandTypeActivateMapping, requestHash);
            return await LoadReportMappingVersionOrThrowAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var draft = await LockMappingVersionAsync(context, companyId, command.ReportMappingVersionId, cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Report mapping version {command.ReportMappingVersionId} was not found.");

        EnsureRowVersionMatch(draft.RowVersion, expectedRowVersion, TargetTypeReportMappingVersion);

        if ((ReportMappingVersionStatus)draft.Status != ReportMappingVersionStatus.Draft)
        {
            throw new IfrsDomainException(
                InvalidStateTransitionErrorCode,
                $"Report mapping version '{draft.MappingCode}' v{draft.VersionNumber} is {(ReportMappingVersionStatus)draft.Status} and cannot be activated; only Draft versions can be activated.");
        }

        var completeness = await EvaluateReportMappingCompletenessInternalAsync(
            context,
            companyId,
            draft.Id,
            command.FiscalYearId,
            cancellationToken);

        if (!completeness.IsComplete)
        {
            var firstBlocker = completeness.Issues.FirstOrDefault(i => i.IsBlocker)?.Message
                ?? "Report mapping completeness check failed.";
            throw new IfrsDomainException(
                MappingIncompleteErrorCode,
                $"Report mapping version '{draft.MappingCode}' v{draft.VersionNumber} failed completeness check for fiscal year '{completeness.FiscalYearCode}' ({completeness.Issues.Count(i => i.IsBlocker)} blocking issue(s)): {firstBlocker}");
        }

        var series = await LockMappingSeriesAsync(
            context,
            companyId,
            draft.MappingCode,
            cancellationToken);

        var supersededIds = new List<long>();
        if (command.SupersedePriorActiveVersion)
        {
            var priorActives = series
                .Where(m => m.Id != draft.Id && m.Status == (byte)ReportMappingVersionStatus.Active)
                .ToArray();

            foreach (var prior in priorActives)
            {
                if (draft.EffectiveFrom <= prior.EffectiveFrom)
                {
                    throw new IfrsDomainException(
                        MappingDateOverlapErrorCode,
                        $"Report mapping '{draft.MappingCode}' v{draft.VersionNumber} effective-from date ({draft.EffectiveFrom:yyyy-MM-dd}) must be strictly after prior active v{prior.VersionNumber} effective-from date ({prior.EffectiveFrom:yyyy-MM-dd}) so historical periods are never mutated.");
                }

                prior.EffectiveTo = draft.EffectiveFrom.AddDays(-1);
                prior.Status = (byte)ReportMappingVersionStatus.Superseded;
                supersededIds.Add(prior.Id);
            }
        }

        var draftStart = draft.EffectiveFrom;
        var draftEnd = draft.EffectiveTo ?? DateOnly.MaxValue;
        foreach (var existing in series.Where(m =>
            m.Id != draft.Id &&
            (m.Status == (byte)ReportMappingVersionStatus.Active ||
             m.Status == (byte)ReportMappingVersionStatus.Superseded)))
        {
            var existingStart = existing.EffectiveFrom;
            var existingEnd = existing.EffectiveTo ?? DateOnly.MaxValue;
            if (draftStart <= existingEnd && existingStart <= draftEnd)
            {
                throw new IfrsDomainException(
                    MappingDateOverlapErrorCode,
                    $"Report mapping '{draft.MappingCode}' v{draft.VersionNumber} ({draftStart:yyyy-MM-dd}..{(draft.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "open")}) overlaps existing {(ReportMappingVersionStatus)existing.Status} v{existing.VersionNumber} ({existingStart:yyyy-MM-dd}..{(existing.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "open")}).");
            }
        }

        var effectiveReviewer = normalizedReviewer ?? draft.ReviewerReference;
        var beforeJson = JsonSerializer.Serialize(new
        {
            status = ReportMappingVersionStatus.Draft.ToString(),
            draft.CompletenessSha256,
            draft.ReviewerReference,
            draft.WorkflowApprovalRequestId
        }, AuditJsonOptions);

        draft.Status = (byte)ReportMappingVersionStatus.Active;
        draft.CompletenessSha256 = completeness.ContentSha256;
        draft.ReviewerReference = effectiveReviewer;
        draft.WorkflowApprovalRequestId = resolvedWorkflowRequestId;
        draft.ActivatedByUserId = userId;
        draft.ActivatedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            draft.Id,
            draft.MappingCode,
            draft.VersionNumber,
            status = ReportMappingVersionStatus.Active.ToString(),
            draft.CompletenessSha256,
            fiscalYearId = command.FiscalYearId,
            mappedAccountCount = completeness.MappedAccountCount,
            draft.ReviewerReference,
            draft.WorkflowApprovalRequestId,
            supersededMappingVersionIds = supersededIds,
            activatedByUserId = userId,
            activatedAtUtc = occurredAtUtc
        }, AuditJsonOptions);

        AddCommandExecution(
            context,
            companyId,
            command.CommandId,
            CommandTypeActivateMapping,
            TargetTypeReportMappingVersion,
            draft.Id,
            requestHash,
            userId,
            occurredAtUtc);

        AddAuditEvent(
            context,
            companyId,
            userId,
            "IFRS_MAPPING_ACTIVATED",
            TargetTypeReportMappingVersion,
            draft.Id,
            occurredAtUtc,
            clientMachine,
            command.CommandId,
            null,
            beforeJson,
            afterJson,
            requestHash);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeReportMappingVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await LoadReportMappingVersionOrThrowAsync(context, companyId, draft.Id, cancellationToken);
    }

    private static async Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        long reportMappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Company {companyId} was not found.");

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == fiscalYearId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {fiscalYearId} was not found.");

        var version = await context.ReportMappingVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.CompanyId == companyId && m.Id == reportMappingVersionId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Report mapping version {reportMappingVersionId} was not found.");

        var lineRecords = await context.ReportMappingLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.ReportMappingVersionId == reportMappingVersionId)
            .OrderBy(l => l.StatementKind)
            .ThenBy(l => l.DisplayOrder)
            .ThenBy(l => l.LineCode)
            .ToArrayAsync(cancellationToken);

        var mappingRecords = await context.ReportAccountMappings
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.ReportMappingVersionId == reportMappingVersionId)
            .ToArrayAsync(cancellationToken);

        var approvedPolicyCodes = await context.AccountingPolicyVersions
            .AsNoTracking()
            .Where(p =>
                p.CompanyId == companyId &&
                (p.Status == (byte)PolicyVersionStatus.Active ||
                 p.Status == (byte)PolicyVersionStatus.Superseded))
            .Select(p => p.PolicyCode)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var yearEndCloseType = (byte)JournalType.YearEndClose;
        var reversalType = (byte)JournalType.Reversal;
        var revenueClass = (byte)AccountClass.Revenue;
        var expenseClass = (byte)AccountClass.Expense;
        var assetClass = (byte)AccountClass.Asset;
        var liabilityClass = (byte)AccountClass.Liability;
        var equityClass = (byte)AccountClass.Equity;

        var yearEndCloseEntryIds = await context.JournalEntries
            .AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId &&
                e.JournalType == yearEndCloseType &&
                (e.Status == postedStatus || e.Status == reversedStatus))
            .Select(e => e.Id)
            .ToArrayAsync(cancellationToken);

        // P&L accounts: fiscal year window, excluding YearEndClose and any Reversal of YearEndClose so closed/reopened years retain exact 1x P&L.
        var pnlLinesQuery =
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId }
                equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.JournalType != yearEndCloseType &&
                  entry.PostingDate >= fiscalYear.StartDate &&
                  entry.PostingDate <= fiscalYear.EndDate &&
                  (account.AccountClass == revenueClass || account.AccountClass == expenseClass)
            select new { line, entry, account };

        if (yearEndCloseEntryIds.Length > 0)
        {
            pnlLinesQuery = pnlLinesQuery.Where(x =>
                !(x.entry.JournalType == reversalType &&
                  x.entry.ReversalOfJournalEntryId.HasValue &&
                  yearEndCloseEntryIds.Contains(x.entry.ReversalOfJournalEntryId.Value)));
        }

        var pnlRawBalances = await pnlLinesQuery
            .GroupBy(x => new
            {
                x.account.Id,
                x.account.Code,
                x.account.NameEn,
                x.account.AccountClass,
                x.account.IsPostingAccount
            })
            .Select(g => new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.NameEn,
                g.Key.AccountClass,
                g.Key.IsPostingAccount,
                TotalDebit = g.Sum(x => x.line.Debit),
                TotalCredit = g.Sum(x => x.line.Credit)
            })
            .ToArrayAsync(cancellationToken);

        // Balance Sheet accounts: cumulative continuous-ledger balance through fiscal year end including YearEndClose.
        var balanceSheetRawBalances = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId }
                equals new { account.CompanyId, account.Id }
            where line.CompanyId == companyId &&
                  (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate <= fiscalYear.EndDate &&
                  (account.AccountClass == assetClass ||
                   account.AccountClass == liabilityClass ||
                   account.AccountClass == equityClass)
            group line by new
            {
                account.Id,
                account.Code,
                account.NameEn,
                account.AccountClass,
                account.IsPostingAccount
            } into g
            select new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.NameEn,
                g.Key.AccountClass,
                g.Key.IsPostingAccount,
                TotalDebit = g.Sum(x => x.Debit),
                TotalCredit = g.Sum(x => x.Credit)
            })
            .ToArrayAsync(cancellationToken);

        var trialBalanceSnapshots = new List<AccountBalanceSnapshotForMapping>(
            pnlRawBalances.Length + balanceSheetRawBalances.Length);

        foreach (var raw in pnlRawBalances.Concat(balanceSheetRawBalances))
        {
            var net = raw.TotalDebit - raw.TotalCredit;
            var netDebit = net > 0m ? net : 0m;
            var netCredit = net < 0m ? -net : 0m;
            trialBalanceSnapshots.Add(new AccountBalanceSnapshotForMapping(
                raw.Id,
                raw.Code,
                raw.NameEn,
                (AccountClass)raw.AccountClass,
                raw.IsPostingAccount,
                netDebit,
                netCredit));
        }

        var balanceByAccountId = trialBalanceSnapshots.ToDictionary(s => s.AccountId);

        var mappedAccountIds = mappingRecords.Select(m => m.AccountId).Distinct().ToArray();
        var mappedAccountsById = mappedAccountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && mappedAccountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, cancellationToken);

        var lineCodeById = lineRecords.ToDictionary(l => l.Id, l => l.LineCode);

        var lineSpecs = lineRecords
            .Select(l => new ReportMappingLineSpec(
                LineCode: l.LineCode,
                StatementKind: (ReportStatementKind)l.StatementKind,
                SectionCode: l.SectionCode,
                DisplayOrder: l.DisplayOrder,
                NameEn: l.NameEn,
                NameAr: l.NameAr,
                ExpectedAccountClass: (AccountClass)l.ExpectedAccountClass,
                IsContraAllowed: l.IsContraAllowed,
                LinkedPolicyCode: string.IsNullOrWhiteSpace(l.LinkedPolicyCode) ? null : l.LinkedPolicyCode))
            .ToArray();

        var accountMappingSpecs = mappingRecords
            .Select(m =>
            {
                mappedAccountsById.TryGetValue(m.AccountId, out var account);
                balanceByAccountId.TryGetValue(m.AccountId, out var balance);
                lineCodeById.TryGetValue(m.ReportMappingLineId, out var lineCode);

                return new ReportAccountMappingSpec(
                    AccountId: m.AccountId,
                    AccountCode: account?.Code ?? m.AccountId.ToString(CultureInfo.InvariantCulture),
                    AccountClass: account is not null ? (AccountClass)account.AccountClass : AccountClass.Asset,
                    IsPostingAccount: account?.IsPostingAccount ?? false,
                    LineCode: lineCode ?? string.Empty,
                    NetDebit: balance?.NetDebit ?? 0m,
                    NetCredit: balance?.NetCredit ?? 0m);
            })
            .ToArray();

        var evaluation = IfrsReadinessRules.EvaluateReportMappingCompleteness(
            lineSpecs,
            accountMappingSpecs,
            trialBalanceSnapshots,
            approvedPolicyCodes,
            company.CurrencyScale);

        return new ReportMappingCompletenessResultDto(
            ReportMappingVersionId: version.Id,
            MappingCode: version.MappingCode,
            VersionNumber: version.VersionNumber,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            FiscalYearStartDate: fiscalYear.StartDate,
            FiscalYearEndDate: fiscalYear.EndDate,
            IsComplete: evaluation.IsComplete,
            MappedAccountCount: evaluation.MappedAccountCount,
            UnmappedNonZeroAccountCount: evaluation.UnmappedNonZeroAccountCount,
            DuplicateAccountCount: evaluation.DuplicateAccountCount,
            TotalMappedDebit: evaluation.TotalMappedDebit,
            TotalMappedCredit: evaluation.TotalMappedCredit,
            ContentSha256: evaluation.ContentSha256,
            Issues: evaluation.Issues,
            LineSignedBalances: evaluation.LineSignedBalances ?? new Dictionary<string, decimal>(StringComparer.Ordinal));
    }

    private static void ValidateCreateMappingDraftInputs(
        string mappingCode,
        string nameEn,
        string nameAr,
        IfrsEntityReportingProfile entityProfile,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        IReadOnlyList<ReportMappingLineInput> lines,
        IReadOnlyList<ReportAccountMappingInput> accountMappings)
    {
        if (string.IsNullOrEmpty(mappingCode))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Mapping code is required.");
        }

        if (string.IsNullOrEmpty(nameEn))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "English mapping name is required.");
        }

        if (string.IsNullOrEmpty(nameAr))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Arabic mapping name is required.");
        }

        if (!Enum.IsDefined(entityProfile))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                $"Entity reporting profile '{entityProfile}' is invalid.");
        }

        if (effectiveFrom == default)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Mapping effective-from date is required.");
        }

        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidEffectiveDateRangeErrorCode,
                $"Mapping '{mappingCode}' effective-to date ({effectiveTo.Value:yyyy-MM-dd}) cannot precede effective-from date ({effectiveFrom:yyyy-MM-dd}).");
        }

        if (lines is null || lines.Count == 0)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "At least one report mapping line is required.");
        }

        if (accountMappings is null)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Account mappings collection is required.");
        }

        var seenLineCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            var lineCode = line.LineCode?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(lineCode))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    "Report mapping line code is required.");
            }

            if (!seenLineCodes.Add(lineCode))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"Duplicate report mapping line code '{lineCode}'.");
            }

            if (!Enum.IsDefined(line.StatementKind))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"Report statement kind '{line.StatementKind}' is invalid for line '{lineCode}'.");
            }

            if (string.IsNullOrWhiteSpace(line.SectionCode))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"Section code is required for line '{lineCode}'.");
            }

            if (line.DisplayOrder < 1)
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"Display order must be at least 1 for line '{lineCode}'.");
            }

            if (string.IsNullOrWhiteSpace(line.NameEn))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"English line name is required for line '{lineCode}'.");
            }

            if (!Enum.IsDefined(line.ExpectedAccountClass))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    $"Expected account class '{line.ExpectedAccountClass}' is invalid for line '{lineCode}'.");
            }
        }

        var seenAccountIds = new HashSet<long>();
        foreach (var mapping in accountMappings)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            if (mapping.AccountId < 1)
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    "AccountId must be a positive identifier.");
            }

            if (!seenAccountIds.Add(mapping.AccountId))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.DuplicateAccountMappingIssueCode,
                    $"Account {mapping.AccountId} cannot be mapped more than once in the same report mapping version.");
            }

            var lineCode = mapping.LineCode?.Trim() ?? string.Empty;
            if (!seenLineCodes.Contains(lineCode))
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.UnknownMappingLineIssueCode,
                    $"Account {mapping.AccountId} references unknown report mapping line '{lineCode}'.");
            }
        }
    }

    private static async Task EnsureCompanyExistsAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken)
    {
        var exists = await context.Companies
            .AsNoTracking()
            .AnyAsync(c => c.Id == companyId, cancellationToken);
        if (!exists)
        {
            throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }
    }

    private static async Task<AccountingPolicyVersionRecord?> LockPolicyVersionAsync(
        LedgerFlowDbContext context,
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken) =>
        await context.AccountingPolicyVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPolicyVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {policyVersionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<AccountingPolicyVersionRecord[]> LockPolicySeriesAsync(
        LedgerFlowDbContext context,
        long companyId,
        string policyCode,
        byte entityProfile,
        CancellationToken cancellationToken) =>
        await context.AccountingPolicyVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPolicyVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [PolicyCode] = {policyCode}
                   AND [EntityProfile] = {entityProfile}
                 """)
            .ToArrayAsync(cancellationToken);

    private static async Task<ReportMappingVersionRecord?> LockMappingVersionAsync(
        LedgerFlowDbContext context,
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken) =>
        await context.ReportMappingVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[ReportMappingVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {reportMappingVersionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<ReportMappingVersionRecord[]> LockMappingSeriesAsync(
        LedgerFlowDbContext context,
        long companyId,
        string mappingCode,
        CancellationToken cancellationToken) =>
        await context.ReportMappingVersions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[ReportMappingVersion] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [MappingCode] = {mappingCode}
                 """)
            .ToArrayAsync(cancellationToken);

    private static async Task<Ifrs18ReadinessAssessmentRecord?> LockIfrs18AssessmentAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken) =>
        await context.Ifrs18ReadinessAssessments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[Ifrs18ReadinessAssessment] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [FiscalYearId] = {fiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<AccountingPolicyVersionDto> LoadPolicyVersionOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long policyVersionId,
        CancellationToken cancellationToken)
    {
        var record = await context.AccountingPolicyVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == policyVersionId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Accounting policy version {policyVersionId} was not found.");

        return MapPolicyVersion(record);
    }

    private static async Task<ReportMappingVersionDto> LoadReportMappingVersionOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long reportMappingVersionId,
        CancellationToken cancellationToken)
    {
        var record = await context.ReportMappingVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.CompanyId == companyId && m.Id == reportMappingVersionId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"Report mapping version {reportMappingVersionId} was not found.");

        var mapped = await MapReportMappingVersionsAsync(context, companyId, [record], cancellationToken);
        return mapped[0];
    }

    private static async Task<IfrsAuthorityVerificationDto> LoadAuthorityVerificationOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long verificationId,
        DateOnly evaluationDate,
        CancellationToken cancellationToken)
    {
        var record = await context.IfrsAuthorityVerifications
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == verificationId,
                cancellationToken)
            ?? throw new IfrsDomainException(
                ResourceNotFoundErrorCode,
                $"IFRS authority verification {verificationId} was not found.");

        return MapAuthorityVerification(record, evaluationDate);
    }

    private static async Task<IReadOnlyList<ReportMappingVersionDto>> MapReportMappingVersionsAsync(
        LedgerFlowDbContext context,
        long companyId,
        ReportMappingVersionRecord[] versions,
        CancellationToken cancellationToken)
    {
        if (versions.Length == 0)
        {
            return [];
        }

        var versionIds = versions.Select(v => v.Id).ToArray();

        var lines = await context.ReportMappingLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && versionIds.Contains(l.ReportMappingVersionId))
            .OrderBy(l => l.StatementKind)
            .ThenBy(l => l.DisplayOrder)
            .ThenBy(l => l.LineCode)
            .ToArrayAsync(cancellationToken);

        var accountMappings = await context.ReportAccountMappings
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && versionIds.Contains(m.ReportMappingVersionId))
            .OrderBy(m => m.AccountId)
            .ToArrayAsync(cancellationToken);

        var accountIds = accountMappings.Select(m => m.AccountId).Distinct().ToArray();
        var accountsById = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, cancellationToken);

        var lineCodeById = lines.ToDictionary(l => l.Id, l => l.LineCode);

        var linesByVersion = lines
            .GroupBy(l => l.ReportMappingVersionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ReportMappingLineDto>)g.Select(l => new ReportMappingLineDto(
                    Id: l.Id,
                    ReportMappingVersionId: l.ReportMappingVersionId,
                    LineCode: l.LineCode,
                    StatementKind: (ReportStatementKind)l.StatementKind,
                    SectionCode: l.SectionCode,
                    DisplayOrder: l.DisplayOrder,
                    NameEn: l.NameEn,
                    NameAr: l.NameAr,
                    ExpectedAccountClass: (AccountClass)l.ExpectedAccountClass,
                    IsContraAllowed: l.IsContraAllowed,
                    LinkedPolicyCode: l.LinkedPolicyCode)).ToArray());

        var mappingsByVersion = accountMappings
            .GroupBy(m => m.ReportMappingVersionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ReportAccountMappingDto>)g.Select(m =>
                {
                    accountsById.TryGetValue(m.AccountId, out var account);
                    lineCodeById.TryGetValue(m.ReportMappingLineId, out var lineCode);
                    return new ReportAccountMappingDto(
                        Id: m.Id,
                        ReportMappingVersionId: m.ReportMappingVersionId,
                        ReportMappingLineId: m.ReportMappingLineId,
                        LineCode: lineCode ?? string.Empty,
                        AccountId: m.AccountId,
                        AccountCode: account?.Code ?? m.AccountId.ToString(CultureInfo.InvariantCulture),
                        AccountNameEn: account?.NameEn ?? string.Empty,
                        AccountClass: account is not null ? (AccountClass)account.AccountClass : AccountClass.Asset,
                        IsPostingAccount: account?.IsPostingAccount ?? false,
                        MappedByUserId: m.MappedByUserId,
                        MappedAtUtc: m.MappedAtUtc);
                }).ToArray());

        return versions.Select(v => new ReportMappingVersionDto(
            Id: v.Id,
            CompanyId: v.CompanyId,
            MappingCode: v.MappingCode,
            NameEn: v.NameEn,
            NameAr: v.NameAr,
            EntityProfile: (IfrsEntityReportingProfile)v.EntityProfile,
            VersionNumber: v.VersionNumber,
            EffectiveFrom: v.EffectiveFrom,
            EffectiveTo: v.EffectiveTo,
            Status: (ReportMappingVersionStatus)v.Status,
            CompletenessSha256: v.CompletenessSha256,
            ReviewerReference: v.ReviewerReference,
            WorkflowApprovalRequestId: v.WorkflowApprovalRequestId,
            CreatedByUserId: v.CreatedByUserId,
            CreatedAtUtc: v.CreatedAtUtc,
            ActivatedByUserId: v.ActivatedByUserId,
            ActivatedAtUtc: v.ActivatedAtUtc,
            RowVersion: EncodeRowVersion(v.RowVersion),
            Lines: linesByVersion.GetValueOrDefault(v.Id, []),
            AccountMappings: mappingsByVersion.GetValueOrDefault(v.Id, []))).ToArray();
    }

    private static AccountingPolicyVersionDto MapPolicyVersion(AccountingPolicyVersionRecord record) =>
        new(
            Id: record.Id,
            CompanyId: record.CompanyId,
            PolicyCode: record.PolicyCode,
            Title: record.Title,
            Scope: (AccountingPolicyScope)record.Scope,
            EntityProfile: (IfrsEntityReportingProfile)record.EntityProfile,
            StandardReference: record.StandardReference,
            StandardVersion: record.StandardVersion,
            VersionNumber: record.VersionNumber,
            EffectiveFrom: record.EffectiveFrom,
            EffectiveTo: record.EffectiveTo,
            ApprovedTreatment: record.ApprovedTreatment,
            ReportMappingImpact: record.ReportMappingImpact,
            ReviewerReference: record.ReviewerReference,
            Status: (PolicyVersionStatus)record.Status,
            WorkflowApprovalRequestId: record.WorkflowApprovalRequestId,
            CreatedByUserId: record.CreatedByUserId,
            CreatedAtUtc: record.CreatedAtUtc,
            ActivatedByUserId: record.ActivatedByUserId,
            ActivatedAtUtc: record.ActivatedAtUtc,
            SupersededAtUtc: record.SupersededAtUtc,
            RowVersion: EncodeRowVersion(record.RowVersion));

    private static ExistingPolicyInterval ToExistingPolicyInterval(AccountingPolicyVersionRecord record) =>
        new(
            PolicyVersionId: record.Id,
            PolicyCode: record.PolicyCode,
            VersionNumber: record.VersionNumber,
            EffectiveFrom: record.EffectiveFrom,
            EffectiveTo: record.EffectiveTo,
            Status: (PolicyVersionStatus)record.Status,
            EntityProfile: (IfrsEntityReportingProfile)record.EntityProfile);

    private static IfrsAuthorityVerificationDto MapAuthorityVerification(
        IfrsAuthorityVerificationRecord record,
        DateOnly evaluationDate)
    {
        var evaluatedStatus = IfrsReadinessRules.EvaluateAuthorityStatus(
            new AuthorityVerificationInput(
                record.AuthorityCode,
                record.SourceTitle,
                record.VerifiedAtUtc,
                record.NextReviewDueDate,
                record.EvidenceReference,
                record.HasConflict),
            evaluationDate);

        return new IfrsAuthorityVerificationDto(
            Id: record.Id,
            CompanyId: record.CompanyId,
            AuthorityCode: record.AuthorityCode,
            SourceTitle: record.SourceTitle,
            SourceReference: record.SourceReference,
            VerifiedAtUtc: record.VerifiedAtUtc,
            NextReviewDueDate: record.NextReviewDueDate,
            HasConflict: record.HasConflict,
            EvidenceReference: record.EvidenceReference,
            PrIfrsApproved: record.PrIfrsApproved,
            PrIfrsReviewerReference: record.PrIfrsReviewerReference,
            EvaluatedStatus: evaluatedStatus,
            RecordedByUserId: record.RecordedByUserId,
            RecordedAtUtc: record.RecordedAtUtc);
    }

    private static void AddCommandExecution(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        string commandType,
        string targetEntityType,
        long targetEntityId,
        byte[] requestHash,
        long userId,
        DateTimeOffset occurredAtUtc)
    {
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });
    }

    private static void AddAuditEvent(
        LedgerFlowDbContext context,
        long companyId,
        long userId,
        string eventType,
        string entityType,
        long entityId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        Guid correlationId,
        string? reason,
        string? beforeJson,
        string afterJson,
        byte[] payloadHash)
    {
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = correlationId,
            Reason = reason,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            PayloadHash = payloadHash
        });
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;

    private static byte[] DecodeRowVersion(string rowVersion)
    {
        try
        {
            var decoded = Convert.FromBase64String(rowVersion.Trim());
            if (decoded.Length != 8)
            {
                throw new IfrsDomainException(
                    IfrsReadinessRules.InvalidInputErrorCode,
                    "RowVersion must be a valid 8-byte Base64 concurrency token.");
            }

            return decoded;
        }
        catch (FormatException ex)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "RowVersion must be a valid Base64 concurrency token.",
                ex);
        }
    }

    private static void EnsureRowVersionMatch(byte[] actual, byte[] expected, string entityName)
    {
        if (!actual.SequenceEqual(expected))
        {
            throw new IfrsDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.");
        }
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(
        CommandExecution existing,
        string expectedCommandType,
        byte[] requestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new IfrsDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new IfrsDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static async Task SaveWithConcurrencyGuardAsync(
        LedgerFlowDbContext context,
        string entityName,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new IfrsDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} was modified concurrently by another user or process.",
                ex);
        }
    }
}
