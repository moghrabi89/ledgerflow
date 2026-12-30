using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FinancialStatements;

public sealed partial class EfFinancialStatementStore : IFinancialStatementStore
{
    public const string ResourceNotFoundErrorCode = "FS_RESOURCE_NOT_FOUND";
    public const string CommandIdReuseMismatchErrorCode = "FS_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "FS_COMMAND_IN_PROGRESS";
    public const string ConcurrencyConflictErrorCode = "FS_CONCURRENCY_CONFLICT";
    public const string DimensionalPublishRejectedErrorCode = "FS_DIMENSIONAL_PUBLISH_REJECTED";
    public const string PublishContentDriftErrorCode = "FS_PUBLISH_CONTENT_DRIFT";

    private const string CommandTypePublishPackage = "PublishFinancialStatementPackage";
    private const string TargetTypePackage = "FinancialStatementPackage";
    private const string AuditEventPublished = "FINANCIAL_STATEMENT_PACKAGE_PUBLISHED";

    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfFinancialStatementStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfFinancialStatementStore(DbContextOptions<LedgerFlowDbContext> options)
        : this(() => new LedgerFlowDbContext(options))
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    private EfFinancialStatementStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public async Task<FinancialStatementPackageDto> GeneratePackageAsync(
        long companyId,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();
        return await GeneratePackageInternalAsync(context, companyId, query, cancellationToken);
    }

    public async Task<FinancialStatementNotesDto> GetNotesAsync(
        long companyId,
        long? fiscalYearId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var fiscalYear = await ResolveFiscalYearOrNullAsync(context, companyId, fiscalYearId, asOfDate, cancellationToken);
        return await BuildNotesInternalAsync(context, company, fiscalYear, asOfDate, cancellationToken);
    }

    public async Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
        long companyId,
        FinancialStatementDrilldownQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();

        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);
        var mappingVersion = await context.ReportMappingVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.CompanyId == companyId && m.Id == query.ReportMappingVersionId,
                cancellationToken)
            ?? throw new FinancialStatementDomainException(
                ResourceNotFoundErrorCode,
                $"Report mapping version {query.ReportMappingVersionId} was not found.");

        var normalizedLineCode = query.LineCode.Trim();
        var lineRecords = await context.ReportMappingLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.ReportMappingVersionId == mappingVersion.Id)
            .ToArrayAsync(cancellationToken);

        var lineRecord = lineRecords.SingleOrDefault(
            l => string.Equals(l.LineCode.Trim(), normalizedLineCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new FinancialStatementDomainException(
                ResourceNotFoundErrorCode,
                $"Report mapping line '{normalizedLineCode}' was not found in mapping version {mappingVersion.Id}.");

        var dimensionLabel = await ResolveDimensionLabelAsync(
            context,
            companyId,
            query.DimensionKind,
            query.DimensionId,
            cancellationToken);

        var mappedAccountIds = await context.ReportAccountMappings
            .AsNoTracking()
            .Where(m =>
                m.CompanyId == companyId &&
                m.ReportMappingVersionId == mappingVersion.Id &&
                m.ReportMappingLineId == lineRecord.Id)
            .Select(m => m.AccountId)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var statementKind = (ReportStatementKind)lineRecord.StatementKind;
        if (mappedAccountIds.Length == 0)
        {
            return new FinancialStatementDrilldownDto(
                ReportMappingVersionId: mappingVersion.Id,
                MappingCode: mappingVersion.MappingCode,
                StatementKind: statementKind,
                SectionCode: lineRecord.SectionCode,
                LineCode: lineRecord.LineCode,
                NameEn: lineRecord.NameEn,
                NameAr: lineRecord.NameAr,
                FromDate: query.FromDate,
                ToDate: query.ToDate,
                DimensionKind: query.DimensionKind,
                DimensionId: query.DimensionId,
                DimensionLabel: dimensionLabel,
                TotalDebit: 0m,
                TotalCredit: 0m,
                SignedLineAmount: 0m,
                Entries: []);
        }

        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;
        var yearEndCloseType = (byte)JournalType.YearEndClose;

        var yecIds = await LoadYearEndCloseJournalIdsAsync(context, companyId, cancellationToken);

        var filteredLines = context.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && mappedAccountIds.Contains(l.AccountId));
        filteredLines = ApplyDrilldownDimensionFilter(filteredLines, query.DimensionKind, query.DimensionId);

        var filteredEntries = context.JournalEntries
            .AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId &&
                (e.Status == postedStatus || e.Status == reversedStatus) &&
                e.PostingDate <= query.ToDate);

        if (statementKind == ReportStatementKind.StatementOfProfitOrLossAndOci)
        {
            filteredEntries = filteredEntries.Where(e => e.PostingDate >= query.FromDate);
        }

        var rawRows = await (
            from line in filteredLines
            join entry in filteredEntries
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
            orderby entry.PostingDate, entry.Id, line.LineNo
            select new DrilldownRawRow(
                entry.Id,
                entry.JournalNo,
                entry.PostingDate,
                entry.JournalType,
                entry.Status,
                entry.ReversalOfJournalEntryId,
                entry.Description,
                entry.ReferenceNo,
                line.Id,
                line.LineNo,
                line.AccountId,
                account.Code,
                account.NameEn,
                account.NameAr,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo,
                line.BranchId,
                line.DepartmentId,
                line.CostCenterId,
                line.ProjectId,
                line.ProfitCenterId))
            .ToArrayAsync(cancellationToken);

        var filteredRows = statementKind == ReportStatementKind.StatementOfProfitOrLossAndOci
            ? rawRows.Where(r => !IsYearEndCloseOrReversal(r.JournalType, r.ReversalOfJournalEntryId, yearEndCloseType, yecIds)).ToArray()
            : rawRows;

        var scale = company.CurrencyScale;
        var entries = filteredRows
            .Select(r => new FinancialStatementDrilldownEntryDto(
                JournalEntryId: r.JournalEntryId,
                JournalEntryNumber: string.IsNullOrWhiteSpace(r.JournalNo)
                    ? r.JournalEntryId.ToString(CultureInfo.InvariantCulture)
                    : r.JournalNo,
                PostingDate: r.PostingDate,
                JournalType: (JournalType)r.JournalType,
                JournalStatus: (JournalStatus)r.JournalStatus,
                JournalEntryLineId: r.JournalEntryLineId,
                LineNo: r.LineNo,
                AccountId: r.AccountId,
                AccountCode: r.AccountCode,
                AccountNameEn: r.AccountNameEn,
                AccountNameAr: r.AccountNameAr,
                Debit: CurrencyRules.RoundMonetary(r.Debit, scale),
                Credit: CurrencyRules.RoundMonetary(r.Credit, scale),
                Description: string.IsNullOrWhiteSpace(r.LineDescription) ? r.EntryDescription : r.LineDescription,
                ReferenceNo: string.IsNullOrWhiteSpace(r.LineReferenceNo) ? r.EntryReferenceNo : r.LineReferenceNo))
            .ToArray();

        var totalDebit = CurrencyRules.RoundMonetary(entries.Sum(e => e.Debit), scale);
        var totalCredit = CurrencyRules.RoundMonetary(entries.Sum(e => e.Credit), scale);
        var signedLineAmount = IfrsReadinessRules.ComputeSignedLineBalance(
            (AccountClass)lineRecord.ExpectedAccountClass,
            totalDebit,
            totalCredit,
            scale);

        return new FinancialStatementDrilldownDto(
            ReportMappingVersionId: mappingVersion.Id,
            MappingCode: mappingVersion.MappingCode,
            StatementKind: statementKind,
            SectionCode: lineRecord.SectionCode,
            LineCode: lineRecord.LineCode,
            NameEn: lineRecord.NameEn,
            NameAr: lineRecord.NameAr,
            FromDate: query.FromDate,
            ToDate: query.ToDate,
            DimensionKind: query.DimensionKind,
            DimensionId: query.DimensionId,
            DimensionLabel: dimensionLabel,
            TotalDebit: totalDebit,
            TotalCredit: totalCredit,
            SignedLineAmount: signedLineAmount,
            Entries: entries);
    }

    private static async Task<FinancialStatementPackageDto> GeneratePackageInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken)
    {
        var company = await LoadCompanyOrThrowAsync(context, companyId, cancellationToken);

        var fiscalYear = await ResolveFiscalYearOrThrowAsync(
            context,
            companyId,
            query.FiscalYearId,
            query.ToDate,
            cancellationToken);

        var fromDate = query.FromDate ?? fiscalYear.StartDate;
        var toDate = query.ToDate ?? fiscalYear.EndDate;
        if (toDate < fromDate)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"ToDate ({toDate:yyyy-MM-dd}) cannot precede FromDate ({fromDate:yyyy-MM-dd}).");
        }

        FiscalYear? comparativeFiscalYear = null;
        DateOnly? comparativeFromDate = null;
        DateOnly? comparativeToDate = null;
        if (query.ComparativeFiscalYearId.HasValue ||
            (query.ComparativeFromDate.HasValue && query.ComparativeToDate.HasValue))
        {
            comparativeFiscalYear = await ResolveFiscalYearOrNullAsync(
                context,
                companyId,
                query.ComparativeFiscalYearId,
                query.ComparativeToDate,
                cancellationToken);

            if (query.ComparativeFiscalYearId.HasValue && comparativeFiscalYear is null)
            {
                throw new FinancialStatementDomainException(
                    ResourceNotFoundErrorCode,
                    $"Comparative fiscal year {query.ComparativeFiscalYearId.Value} was not found.");
            }

            comparativeFromDate = query.ComparativeFromDate ?? comparativeFiscalYear!.StartDate;
            comparativeToDate = query.ComparativeToDate ?? comparativeFiscalYear!.EndDate;
            if (comparativeToDate.Value < comparativeFromDate.Value)
            {
                throw new FinancialStatementDomainException(
                    FinancialStatementRules.InvalidInputErrorCode,
                    $"ComparativeToDate ({comparativeToDate.Value:yyyy-MM-dd}) cannot precede ComparativeFromDate ({comparativeFromDate.Value:yyyy-MM-dd}).");
            }
        }

        var dimensionLabel = await ResolveDimensionLabelAsync(
            context,
            companyId,
            query.DimensionKind,
            query.DimensionId,
            cancellationToken);
        var isDimensionalSubset = query.DimensionKind != FinancialStatementDimensionKind.None && query.DimensionId.HasValue;

        var currentMapping = await ResolveReportMappingVersionOrThrowAsync(
            context,
            companyId,
            query.ReportMappingVersionId,
            toDate,
            cancellationToken);

        ReportMappingVersionRecord? comparativeMapping = null;
        var comparativeMappingDrifted = false;
        if (comparativeToDate.HasValue)
        {
            comparativeMapping = await ResolveEffectiveMappingVersionOrNullAsync(
                context,
                companyId,
                comparativeToDate.Value,
                cancellationToken);

            if (comparativeMapping is not null &&
                (comparativeMapping.Id != currentMapping.Id ||
                 !string.Equals(
                     comparativeMapping.CompletenessSha256 ?? string.Empty,
                     currentMapping.CompletenessSha256 ?? string.Empty,
                     StringComparison.OrdinalIgnoreCase)))
            {
                comparativeMappingDrifted = true;
            }
        }

        var mappingLines = await context.ReportMappingLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.ReportMappingVersionId == currentMapping.Id)
            .OrderBy(l => l.StatementKind)
            .ThenBy(l => l.DisplayOrder)
            .ThenBy(l => l.LineCode)
            .ToArrayAsync(cancellationToken);

        var accountMappings = await context.ReportAccountMappings
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.ReportMappingVersionId == currentMapping.Id)
            .ToArrayAsync(cancellationToken);

        var lineCodeById = mappingLines.ToDictionary(l => l.Id, l => l.LineCode);
        var lineSpecs = mappingLines
            .Select(l => new ReportMappingLineSpec(
                LineCode: l.LineCode,
                StatementKind: (ReportStatementKind)l.StatementKind,
                SectionCode: l.SectionCode,
                DisplayOrder: l.DisplayOrder,
                NameEn: l.NameEn,
                NameAr: l.NameAr,
                ExpectedAccountClass: (AccountClass)l.ExpectedAccountClass,
                IsContraAllowed: l.IsContraAllowed,
                LinkedPolicyCode: l.LinkedPolicyCode))
            .ToArray();

        var mappingEntries = accountMappings
            .Where(m => lineCodeById.ContainsKey(m.ReportMappingLineId))
            .Select(m => new StatementAccountMappingEntry(
                AccountId: m.AccountId,
                LineCode: lineCodeById[m.ReportMappingLineId]))
            .ToArray();

        var mappingCompletenessSha256 = !string.IsNullOrWhiteSpace(currentMapping.CompletenessSha256)
            ? currentMapping.CompletenessSha256.Trim().ToLowerInvariant()
            : ComputeFallbackMappingSha256(currentMapping, lineSpecs, mappingEntries);

        var postingAccounts = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.IsPostingAccount)
            .OrderBy(a => a.Code)
            .ToArrayAsync(cancellationToken);

        var maxToDate = comparativeToDate.HasValue && comparativeToDate.Value > toDate
            ? comparativeToDate.Value
            : toDate;

        var yecIds = await LoadYearEndCloseJournalIdsAsync(context, companyId, cancellationToken);
        var journalAggregates = await LoadJournalAggregatesAsync(
            context,
            companyId,
            maxToDate,
            query.DimensionKind,
            query.DimensionId,
            cancellationToken);

        var isYearClosed = await IsFiscalYearClosedAsync(context, companyId, fiscalYear, cancellationToken);
        var currentAccounts = BuildAccountStatementInputs(
            postingAccounts,
            journalAggregates,
            fromDate,
            toDate,
            yecIds);

        var currentPeriod = new StatementPeriodInput(
            Label: fiscalYear.Code,
            FromDate: fromDate,
            ToDate: toDate,
            IsYearClosed: isYearClosed,
            Accounts: currentAccounts);

        StatementPeriodInput? comparativePeriod = null;
        bool? comparativeIsYearClosed = null;
        if (comparativeFromDate.HasValue && comparativeToDate.HasValue)
        {
            comparativeIsYearClosed = comparativeFiscalYear is not null &&
                await IsFiscalYearClosedAsync(context, companyId, comparativeFiscalYear, cancellationToken);
            var comparativeAccounts = BuildAccountStatementInputs(
                postingAccounts,
                journalAggregates,
                comparativeFromDate.Value,
                comparativeToDate.Value,
                yecIds);

            comparativePeriod = new StatementPeriodInput(
                Label: comparativeFiscalYear?.Code ?? $"{comparativeFromDate.Value:yyyy-MM-dd}..{comparativeToDate.Value:yyyy-MM-dd}",
                FromDate: comparativeFromDate.Value,
                ToDate: comparativeToDate.Value,
                IsYearClosed: comparativeIsYearClosed.Value,
                Accounts: comparativeAccounts);
        }

        var buildRequest = new FinancialStatementBuildRequest(
            MappingVersionId: currentMapping.Id,
            MappingCode: currentMapping.MappingCode,
            MappingVersionNumber: currentMapping.VersionNumber,
            MappingCompletenessSha256: mappingCompletenessSha256,
            EntityProfile: (IfrsEntityReportingProfile)currentMapping.EntityProfile,
            Lines: lineSpecs,
            AccountMappings: mappingEntries,
            CurrentPeriod: currentPeriod,
            ComparativePeriod: comparativePeriod,
            DimensionKind: query.DimensionKind,
            DimensionId: query.DimensionId,
            DimensionLabel: dimensionLabel,
            IsDimensionalSubset: isDimensionalSubset,
            ComparativeMappingDrifted: comparativeMappingDrifted,
            BaseCurrencyScale: company.CurrencyScale);

        var result = FinancialStatementRules.BuildPackage(buildRequest);

        FinancialStatementNotesDto? notes = null;
        if (query.IncludeNotes)
        {
            notes = await BuildNotesInternalAsync(context, company, fiscalYear, toDate, cancellationToken);
        }

        return new FinancialStatementPackageDto(
            CompanyId: companyId,
            FiscalYearId: fiscalYear.Id,
            FiscalYearCode: fiscalYear.Code,
            FromDate: fromDate,
            ToDate: toDate,
            IsYearClosed: isYearClosed,
            ComparativeFiscalYearId: comparativeFiscalYear?.Id,
            ComparativeFiscalYearCode: comparativeFiscalYear?.Code,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ComparativeIsYearClosed: comparativeIsYearClosed,
            ReportMappingVersionId: currentMapping.Id,
            MappingCode: currentMapping.MappingCode,
            MappingVersionNumber: currentMapping.VersionNumber,
            MappingCompletenessSha256: mappingCompletenessSha256,
            ComparativeReportMappingVersionId: comparativeMapping?.Id,
            ComparativeMappingCode: comparativeMapping?.MappingCode,
            ComparativeMappingVersionNumber: comparativeMapping?.VersionNumber,
            ComparativeMappingDrifted: comparativeMappingDrifted,
            EntityProfile: (IfrsEntityReportingProfile)currentMapping.EntityProfile,
            DimensionKind: query.DimensionKind,
            DimensionId: query.DimensionId,
            DimensionLabel: dimensionLabel,
            IsDimensionalSubset: result.IsDimensionalSubset,
            BaseCurrencyCode: company.BaseCurrencyCode,
            BaseCurrencyScale: company.CurrencyScale,
            Sofp: result.Sofp,
            Sopl: result.Sopl,
            Soce: result.Soce,
            CashFlows: result.CashFlows,
            HasComparative: result.HasComparative,
            Warnings: result.Warnings,
            ContentSha256: result.ContentSha256,
            LegalClaimDisclaimer: result.LegalClaimDisclaimer,
            Notes: notes);
    }

    private static async Task<FinancialStatementNotesDto> BuildNotesInternalAsync(
        LedgerFlowDbContext context,
        Company company,
        FiscalYear? fiscalYear,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        var companyId = company.Id;
        var scale = company.CurrencyScale;

        // 1. Active effective-dated AccountingPolicyVersions as of asOfDate
        var policyRecords = await context.AccountingPolicyVersions
            .AsNoTracking()
            .Where(p =>
                p.CompanyId == companyId &&
                (p.Status == (byte)PolicyVersionStatus.Active || p.Status == (byte)PolicyVersionStatus.Superseded) &&
                p.EffectiveFrom <= asOfDate &&
                (p.EffectiveTo == null || p.EffectiveTo >= asOfDate))
            .OrderBy(p => p.PolicyCode)
            .ThenBy(p => p.EntityProfile)
            .ThenByDescending(p => p.VersionNumber)
            .ToArrayAsync(cancellationToken);

        var activePolicies = policyRecords
            .GroupBy(p => (p.PolicyCode.Trim().ToUpperInvariant(), p.EntityProfile))
            .Select(g => g.First())
            .OrderBy(p => p.PolicyCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.EntityProfile)
            .Select(p => new FinancialStatementPolicyNoteDto(
                PolicyVersionId: p.Id,
                PolicyCode: p.PolicyCode,
                Title: p.Title,
                Scope: (AccountingPolicyScope)p.Scope,
                EntityProfile: (IfrsEntityReportingProfile)p.EntityProfile,
                StandardReference: p.StandardReference,
                StandardVersion: p.StandardVersion,
                VersionNumber: p.VersionNumber,
                EffectiveFrom: p.EffectiveFrom,
                EffectiveTo: p.EffectiveTo,
                ApprovedTreatment: p.ApprovedTreatment,
                ReportMappingImpact: p.ReportMappingImpact))
            .ToArray();

        // 2. ProductionActivationEvaluation (PR-IFRS gate status)
        var allAuthorities = await context.IfrsAuthorityVerifications
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderByDescending(a => a.VerifiedAtUtc)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var latestAuthorities = allAuthorities
            .GroupBy(a => a.AuthorityCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToArray();

        var hasAnyActivePolicies = await context.AccountingPolicyVersions
            .AsNoTracking()
            .AnyAsync(
                p => p.CompanyId == companyId && p.Status == (byte)PolicyVersionStatus.Active,
                cancellationToken);

        var hasCompleteActiveMapping = await context.ReportMappingVersions
            .AsNoTracking()
            .AnyAsync(
                m => m.CompanyId == companyId &&
                     m.Status == (byte)ReportMappingVersionStatus.Active &&
                     m.CompletenessSha256 != null &&
                     m.CompletenessSha256 != string.Empty,
                cancellationToken);

        var prIfrsSignOff = latestAuthorities
            .Where(a => a.PrIfrsApproved && !string.IsNullOrWhiteSpace(a.PrIfrsReviewerReference))
            .OrderByDescending(a => a.VerifiedAtUtc)
            .ThenByDescending(a => a.Id)
            .FirstOrDefault();

        var authorityInputs = latestAuthorities
            .Select(a => new AuthorityVerificationInput(
                a.AuthorityCode,
                a.SourceTitle,
                a.VerifiedAtUtc,
                a.NextReviewDueDate,
                a.EvidenceReference,
                a.HasConflict))
            .ToArray();

        var gateEvaluation = IfrsReadinessRules.EvaluateProductionActivationGate(
            evaluationDate: asOfDate,
            authorities: authorityInputs,
            prIfrsApproved: prIfrsSignOff is not null,
            prIfrsReviewerEvidenceReference: prIfrsSignOff?.PrIfrsReviewerReference,
            hasActivePolicies: hasAnyActivePolicies,
            hasCompleteActiveMapping: hasCompleteActiveMapping);

        // 3. PPE subledger disclosure (historical as-of-date)
        var draftAssetStatus = (byte)FixedAssetStatus.Draft;
        var reversedAssetStatus = (byte)FixedAssetStatus.Reversed;
        var candidateAssets = await context.FixedAssets
            .AsNoTracking()
            .Where(a =>
                a.CompanyId == companyId &&
                a.AcquisitionDate <= asOfDate &&
                a.Status != draftAssetStatus)
            .Select(a => new
            {
                a.Id,
                a.AcquisitionCostBase,
                a.Status,
                a.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedDisposalStatus = (byte)FixedAssetDisposalStatus.Posted;
        var reversedDisposalStatus = (byte)FixedAssetDisposalStatus.Reversed;
        var candidateDisposals = await context.FixedAssetDisposals
            .AsNoTracking()
            .Where(d =>
                d.CompanyId == companyId &&
                d.DisposalDate <= asOfDate &&
                (d.Status == postedDisposalStatus || d.Status == reversedDisposalStatus))
            .Select(d => new
            {
                d.FixedAssetId,
                d.Status,
                d.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedRunStatus = (byte)DepreciationRunStatus.Posted;
        var reversedRunStatus = (byte)DepreciationRunStatus.Reversed;
        var candidateDeprLines = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join run in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { line.CompanyId, Id = line.DepreciationRunId }
                equals new { run.CompanyId, run.Id }
            where line.CompanyId == companyId &&
                  run.RunDate <= asOfDate &&
                  (run.Status == postedRunStatus || run.Status == reversedRunStatus)
            select new
            {
                line.FixedAssetId,
                line.DepreciationAmountBase,
                RunStatus = run.Status,
                run.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var reversedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Reversed;
        var candidateImpairments = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i =>
                i.CompanyId == companyId &&
                i.ImpairmentDate <= asOfDate &&
                (i.Status == postedImpairmentStatus || i.Status == reversedImpairmentStatus))
            .Select(i => new
            {
                i.FixedAssetId,
                i.ImpairmentAmountBase,
                i.Status,
                i.ReversalJournalEntryId
            })
            .ToArrayAsync(cancellationToken);

        var faReversalJournalIds = candidateAssets
            .Where(a => a.Status == reversedAssetStatus && a.ReversalJournalEntryId.HasValue)
            .Select(a => a.ReversalJournalEntryId!.Value)
            .Concat(candidateDisposals
                .Where(d => d.Status == reversedDisposalStatus && d.ReversalJournalEntryId.HasValue)
                .Select(d => d.ReversalJournalEntryId!.Value))
            .Concat(candidateDeprLines
                .Where(l => l.RunStatus == reversedRunStatus && l.ReversalJournalEntryId.HasValue)
                .Select(l => l.ReversalJournalEntryId!.Value))
            .Concat(candidateImpairments
                .Where(i => i.Status == reversedImpairmentStatus && i.ReversalJournalEntryId.HasValue)
                .Select(i => i.ReversalJournalEntryId!.Value))
            .Distinct()
            .ToArray();

        var faReversalDates = faReversalJournalIds.Length == 0
            ? new Dictionary<long, DateOnly>()
            : await context.JournalEntries
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId && faReversalJournalIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.PostingDate, cancellationToken);

        bool IsFaReversedOnOrBeforeAsOf(long? reversalJournalEntryId) =>
            !reversalJournalEntryId.HasValue ||
            (faReversalDates.TryGetValue(reversalJournalEntryId.Value, out var revDate) && revDate <= asOfDate);

        var disposedAssetIds = candidateDisposals
            .Where(d => d.Status == postedDisposalStatus || !IsFaReversedOnOrBeforeAsOf(d.ReversalJournalEntryId))
            .Select(d => d.FixedAssetId)
            .ToHashSet();

        var ppeAssets = candidateAssets
            .Where(a =>
                (a.Status != reversedAssetStatus || !IsFaReversedOnOrBeforeAsOf(a.ReversalJournalEntryId)) &&
                !disposedAssetIds.Contains(a.Id))
            .ToArray();

        var ppeAssetIds = ppeAssets.Select(a => a.Id).ToHashSet();
        var ppeGrossCost = CurrencyRules.RoundMonetary(ppeAssets.Sum(a => a.AcquisitionCostBase), scale);
        var ppeAccumDepr = CurrencyRules.RoundMonetary(
            candidateDeprLines
                .Where(l =>
                    ppeAssetIds.Contains(l.FixedAssetId) &&
                    (l.RunStatus == postedRunStatus || !IsFaReversedOnOrBeforeAsOf(l.ReversalJournalEntryId)))
                .Sum(l => l.DepreciationAmountBase) +
            candidateImpairments
                .Where(i =>
                    ppeAssetIds.Contains(i.FixedAssetId) &&
                    (i.Status == postedImpairmentStatus || !IsFaReversedOnOrBeforeAsOf(i.ReversalJournalEntryId)))
                .Sum(i => i.ImpairmentAmountBase),
            scale);

        var ppeDisclosure = new FinancialStatementPpeDisclosureDto(
            ActiveAssetCount: ppeAssets.Length,
            GrossCostBase: ppeGrossCost,
            AccumulatedDepreciationBase: ppeAccumDepr,
            NetBookValueBase: CurrencyRules.RoundMonetary(ppeGrossCost - ppeAccumDepr, scale));

        // 4. Inventory subledger disclosure (historical as-of-date)
        var postedInvStatus = (int)InventoryDocumentStatus.Posted;
        var reversedInvStatus = (int)InventoryDocumentStatus.Reversed;
        var stockMovements = await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId &&
                e.MovementDate <= asOfDate &&
                (e.Status == postedInvStatus || e.Status == reversedInvStatus))
            .Select(e => new { e.ItemId, e.MovementType, e.QuantityBaseUom, e.TotalCostBase })
            .ToArrayAsync(cancellationToken);

        static bool IsInboundMovement(StockMovementType movementType) =>
            movementType is StockMovementType.Receipt
                or StockMovementType.TransferIn
                or StockMovementType.AdjustmentIncrease
                or StockMovementType.SalesReturn;

        var stockedItemCount = stockMovements
            .GroupBy(e => e.ItemId)
            .Count(g => g.Sum(e => IsInboundMovement((StockMovementType)e.MovementType)
                ? e.QuantityBaseUom
                : -e.QuantityBaseUom) != 0m);

        var inventoryCarryingValue = CurrencyRules.RoundMonetary(
            stockMovements.Sum(e => IsInboundMovement((StockMovementType)e.MovementType)
                ? e.TotalCostBase
                : -e.TotalCostBase),
            scale);

        var activeInventoryPolicy = await context.InventoryValuationPolicies
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.EffectiveFromDate <= asOfDate)
            .OrderByDescending(p => p.EffectiveFromDate)
            .ThenByDescending(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var inventoryDisclosure = new FinancialStatementInventoryDisclosureDto(
            StockedItemCount: stockedItemCount,
            TotalCarryingValueBase: inventoryCarryingValue,
            ActiveValuationMethod: activeInventoryPolicy is not null
                ? (InventoryValuationMethod)activeInventoryPolicy.ValuationMethod
                : null,
            PolicyEffectiveFromDate: activeInventoryPolicy?.EffectiveFromDate,
            AllowNegativeStock: activeInventoryPolicy?.AllowNegativeStock);

        // 5. Cash & Bank accounts disclosure
        var cashBankAccounts = await context.Accounts
            .AsNoTracking()
            .Where(a =>
                a.CompanyId == companyId &&
                a.IsPostingAccount &&
                (a.IsCashAccount || a.IsBankAccount))
            .OrderBy(a => a.Code)
            .ToArrayAsync(cancellationToken);

        var cashBankDisclosures = Array.Empty<FinancialStatementCashBankAccountDisclosureDto>();
        if (cashBankAccounts.Length > 0)
        {
            var cashAccountIds = cashBankAccounts.Select(a => a.Id).ToArray();
            var postedStatus = (byte)JournalStatus.Posted;
            var reversedStatus = (byte)JournalStatus.Reversed;

            var cashTotals = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      cashAccountIds.Contains(line.AccountId) &&
                      (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                      entry.PostingDate <= asOfDate
                group line by line.AccountId into g
                select new
                {
                    AccountId = g.Key,
                    TotalDebit = g.Sum(x => x.Debit),
                    TotalCredit = g.Sum(x => x.Credit)
                })
                .ToDictionaryAsync(x => x.AccountId, cancellationToken);

            cashBankDisclosures = cashBankAccounts
                .Select(a =>
                {
                    var closingBalance = cashTotals.TryGetValue(a.Id, out var totals)
                        ? CurrencyRules.RoundMonetary(totals.TotalDebit - totals.TotalCredit, scale)
                        : 0m;
                    return new FinancialStatementCashBankAccountDisclosureDto(
                        AccountId: a.Id,
                        AccountCode: a.Code,
                        AccountNameEn: a.NameEn,
                        AccountNameAr: a.NameAr,
                        IsCashAccount: a.IsCashAccount,
                        IsBankAccount: a.IsBankAccount,
                        ClosingBalance: closingBalance);
                })
                .ToArray();
        }

        // 6. Period / Year-End Close status
        FinancialStatementPeriodCloseStatusDto closeStatus;
        if (fiscalYear is not null)
        {
            var periods = await context.AccountingPeriods
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.FiscalYearId == fiscalYear.Id)
                .Select(p => p.Status)
                .ToArrayAsync(cancellationToken);

            var latestYearEndRun = await context.YearEndCloseRuns
                .AsNoTracking()
                .Where(r => r.CompanyId == companyId && r.FiscalYearId == fiscalYear.Id)
                .OrderByDescending(r => r.ClosedAtUtc)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var isClosed = fiscalYear.Status == (byte)FiscalYearStatus.Closed ||
                           (latestYearEndRun is not null && latestYearEndRun.Status == (byte)YearEndCloseStatus.Completed);

            closeStatus = new FinancialStatementPeriodCloseStatusDto(
                FiscalYearId: fiscalYear.Id,
                FiscalYearCode: fiscalYear.Code,
                IsYearClosed: isClosed,
                LatestYearEndCloseStatus: latestYearEndRun is not null
                    ? (YearEndCloseStatus)latestYearEndRun.Status
                    : null,
                ClosedAtUtc: latestYearEndRun?.ClosedAtUtc,
                OpenPeriodCount: periods.Count(s => s == (byte)AccountingPeriodStatus.Open),
                SoftClosedPeriodCount: periods.Count(s => s == (byte)AccountingPeriodStatus.SoftClosed),
                HardClosedPeriodCount: periods.Count(s => s == (byte)AccountingPeriodStatus.Locked));
        }
        else
        {
            closeStatus = new FinancialStatementPeriodCloseStatusDto(
                FiscalYearId: null,
                FiscalYearCode: null,
                IsYearClosed: false,
                LatestYearEndCloseStatus: null,
                ClosedAtUtc: null,
                OpenPeriodCount: 0,
                SoftClosedPeriodCount: 0,
                HardClosedPeriodCount: 0);
        }

        return new FinancialStatementNotesDto(
            AsOfDate: asOfDate,
            ActivePolicies: activePolicies,
            ProductionActivationGate: gateEvaluation,
            PropertyPlantAndEquipment: ppeDisclosure,
            Inventory: inventoryDisclosure,
            CashAndBankAccounts: cashBankDisclosures,
            PeriodCloseStatus: closeStatus);
    }

    private static async Task<HashSet<long>> LoadYearEndCloseJournalIdsAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken)
    {
        var yearEndCloseType = (byte)JournalType.YearEndClose;
        var ids = await context.JournalEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.JournalType == yearEndCloseType)
            .Select(e => e.Id)
            .ToArrayAsync(cancellationToken);

        return ids.ToHashSet();
    }

    private static async Task<JournalAggregateRow[]> LoadJournalAggregatesAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly maxToDate,
        FinancialStatementDimensionKind dimensionKind,
        long? dimensionId,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)JournalStatus.Posted;
        var reversedStatus = (byte)JournalStatus.Reversed;

        var linesQuery = context.JournalEntryLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId);

        if (dimensionKind != FinancialStatementDimensionKind.None && dimensionId.HasValue)
        {
            var id = dimensionId.Value;
            linesQuery = dimensionKind switch
            {
                FinancialStatementDimensionKind.Branch => linesQuery.Where(l => l.BranchId == id),
                FinancialStatementDimensionKind.Department => linesQuery.Where(l => l.DepartmentId == id),
                FinancialStatementDimensionKind.CostCenter => linesQuery.Where(l => l.CostCenterId == id),
                FinancialStatementDimensionKind.Project => linesQuery.Where(l => l.ProjectId == id),
                FinancialStatementDimensionKind.ProfitCenter => linesQuery.Where(l => l.ProfitCenterId == id),
                _ => linesQuery
            };
        }

        var query =
            from line in linesQuery
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
            where (entry.Status == postedStatus || entry.Status == reversedStatus) &&
                  entry.PostingDate <= maxToDate
            group line by new
            {
                line.AccountId,
                entry.PostingDate,
                entry.JournalType,
                entry.ReversalOfJournalEntryId
            } into g
            select new JournalAggregateRow(
                g.Key.AccountId,
                g.Key.PostingDate,
                g.Key.JournalType,
                g.Key.ReversalOfJournalEntryId,
                g.Sum(x => x.Debit),
                g.Sum(x => x.Credit));

        return await query.ToArrayAsync(cancellationToken);
    }

    private static AccountStatementInput[] BuildAccountStatementInputs(
        Account[] postingAccounts,
        JournalAggregateRow[] aggregates,
        DateOnly fromDate,
        DateOnly toDate,
        HashSet<long> yecIds)
    {
        var yearEndCloseType = (byte)JournalType.YearEndClose;
        var totalsByAccountId = new Dictionary<long, AccountBalanceAccumulator>(postingAccounts.Length);

        foreach (var row in aggregates)
        {
            if (row.PostingDate > toDate)
            {
                continue;
            }

            if (!totalsByAccountId.TryGetValue(row.AccountId, out var acc))
            {
                acc = new AccountBalanceAccumulator();
                totalsByAccountId[row.AccountId] = acc;
            }

            // Closing: PostingDate <= toDate (INCLUDING YEC & RX(YEC))
            acc.ClosingDebit += row.Debit;
            acc.ClosingCredit += row.Credit;

            if (row.PostingDate < fromDate)
            {
                // Opening: PostingDate < fromDate (INCLUDING YEC & RX(YEC))
                acc.OpeningDebit += row.Debit;
                acc.OpeningCredit += row.Credit;
            }
            else
            {
                // Period Incl YEC: PostingDate >= fromDate && PostingDate <= toDate (INCLUDING YEC & RX(YEC))
                acc.PeriodDebitInclYec += row.Debit;
                acc.PeriodCreditInclYec += row.Credit;

                // Period Ex YEC: PostingDate >= fromDate && PostingDate <= toDate EXCLUDING YEC & RX(YEC)
                if (!IsYearEndCloseOrReversal(row.JournalType, row.ReversalOfJournalEntryId, yearEndCloseType, yecIds))
                {
                    acc.PeriodDebitExYec += row.Debit;
                    acc.PeriodCreditExYec += row.Credit;
                }
            }
        }

        var result = new AccountStatementInput[postingAccounts.Length];
        for (var i = 0; i < postingAccounts.Length; i++)
        {
            var account = postingAccounts[i];
            totalsByAccountId.TryGetValue(account.Id, out var acc);

            result[i] = new AccountStatementInput(
                AccountId: account.Id,
                AccountCode: account.Code,
                AccountNameEn: account.NameEn,
                AccountNameAr: account.NameAr ?? account.NameEn,
                AccountClass: (AccountClass)account.AccountClass,
                IsPostingAccount: account.IsPostingAccount,
                IsCashAccount: account.IsCashAccount,
                IsBankAccount: account.IsBankAccount,
                ClosingDebit: acc?.ClosingDebit ?? 0m,
                ClosingCredit: acc?.ClosingCredit ?? 0m,
                OpeningDebit: acc?.OpeningDebit ?? 0m,
                OpeningCredit: acc?.OpeningCredit ?? 0m,
                PeriodDebitExYec: acc?.PeriodDebitExYec ?? 0m,
                PeriodCreditExYec: acc?.PeriodCreditExYec ?? 0m,
                PeriodDebitInclYec: acc?.PeriodDebitInclYec ?? 0m,
                PeriodCreditInclYec: acc?.PeriodCreditInclYec ?? 0m);
        }

        return result;
    }

    private static bool IsYearEndCloseOrReversal(
        byte journalType,
        long? reversalOfJournalEntryId,
        byte yearEndCloseType,
        HashSet<long> yecIds) =>
        journalType == yearEndCloseType ||
        (reversalOfJournalEntryId.HasValue && yecIds.Contains(reversalOfJournalEntryId.Value));

    private static IQueryable<JournalEntryLine> ApplyDrilldownDimensionFilter(
        IQueryable<JournalEntryLine> query,
        FinancialStatementDimensionKind dimensionKind,
        long? dimensionId)
    {
        if (dimensionKind == FinancialStatementDimensionKind.None || !dimensionId.HasValue)
        {
            return query;
        }

        var id = dimensionId.Value;
        return dimensionKind switch
        {
            FinancialStatementDimensionKind.Branch => query.Where(r => r.BranchId == id),
            FinancialStatementDimensionKind.Department => query.Where(r => r.DepartmentId == id),
            FinancialStatementDimensionKind.CostCenter => query.Where(r => r.CostCenterId == id),
            FinancialStatementDimensionKind.Project => query.Where(r => r.ProjectId == id),
            FinancialStatementDimensionKind.ProfitCenter => query.Where(r => r.ProfitCenterId == id),
            _ => query
        };
    }

    private static async Task<Company> LoadCompanyOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken) =>
        await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
        ?? throw new FinancialStatementDomainException(
            ResourceNotFoundErrorCode,
            $"Company {companyId} was not found.");

    private static async Task<FiscalYear> ResolveFiscalYearOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long? fiscalYearId,
        DateOnly? referenceDate,
        CancellationToken cancellationToken) =>
        await ResolveFiscalYearOrNullAsync(context, companyId, fiscalYearId, referenceDate, cancellationToken)
        ?? throw new FinancialStatementDomainException(
            ResourceNotFoundErrorCode,
            fiscalYearId.HasValue
                ? $"Fiscal year {fiscalYearId.Value} was not found."
                : "No fiscal year is configured for this company.");

    private static async Task<FiscalYear?> ResolveFiscalYearOrNullAsync(
        LedgerFlowDbContext context,
        long companyId,
        long? fiscalYearId,
        DateOnly? referenceDate,
        CancellationToken cancellationToken)
    {
        if (fiscalYearId.HasValue)
        {
            return await context.FiscalYears
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    fy => fy.CompanyId == companyId && fy.Id == fiscalYearId.Value,
                    cancellationToken);
        }

        if (referenceDate.HasValue)
        {
            var date = referenceDate.Value;
            var matching = await context.FiscalYears
                .AsNoTracking()
                .Where(fy => fy.CompanyId == companyId && fy.StartDate <= date && fy.EndDate >= date)
                .OrderByDescending(fy => fy.StartDate)
                .FirstOrDefaultAsync(cancellationToken);

            if (matching is not null)
            {
                return matching;
            }
        }

        return await context.FiscalYears
            .AsNoTracking()
            .Where(fy => fy.CompanyId == companyId && fy.IsCurrent)
            .OrderByDescending(fy => fy.EndDate)
            .FirstOrDefaultAsync(cancellationToken)
            ?? await context.FiscalYears
                .AsNoTracking()
                .Where(fy => fy.CompanyId == companyId)
                .OrderByDescending(fy => fy.EndDate)
                .FirstOrDefaultAsync(cancellationToken);
    }

    private static async Task<bool> IsFiscalYearClosedAsync(
        LedgerFlowDbContext context,
        long companyId,
        FiscalYear fiscalYear,
        CancellationToken cancellationToken)
    {
        if (fiscalYear.Status == (byte)FiscalYearStatus.Closed)
        {
            return true;
        }

        return await context.YearEndCloseRuns
            .AsNoTracking()
            .AnyAsync(
                r => r.CompanyId == companyId &&
                     r.FiscalYearId == fiscalYear.Id &&
                     r.Status == (byte)YearEndCloseStatus.Completed,
                cancellationToken);
    }

    private static async Task<ReportMappingVersionRecord> ResolveReportMappingVersionOrThrowAsync(
        LedgerFlowDbContext context,
        long companyId,
        long? reportMappingVersionId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        if (reportMappingVersionId.HasValue)
        {
            return await context.ReportMappingVersions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    m => m.CompanyId == companyId && m.Id == reportMappingVersionId.Value,
                    cancellationToken)
                ?? throw new FinancialStatementDomainException(
                    ResourceNotFoundErrorCode,
                    $"Report mapping version {reportMappingVersionId.Value} was not found.");
        }

        var resolved = await ResolveEffectiveMappingVersionOrNullAsync(context, companyId, asOfDate, cancellationToken);
        if (resolved is not null)
        {
            return resolved;
        }

        return await context.ReportMappingVersions
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.Status == (byte)ReportMappingVersionStatus.Active)
            .OrderByDescending(m => m.VersionNumber)
            .ThenByDescending(m => m.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new FinancialStatementDomainException(
                ResourceNotFoundErrorCode,
                "No active report mapping version is configured for this company.");
    }

    private static async Task<ReportMappingVersionRecord?> ResolveEffectiveMappingVersionOrNullAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        var activeStatus = (byte)ReportMappingVersionStatus.Active;
        var supersededStatus = (byte)ReportMappingVersionStatus.Superseded;

        return await context.ReportMappingVersions
            .AsNoTracking()
            .Where(m =>
                m.CompanyId == companyId &&
                (m.Status == activeStatus || m.Status == supersededStatus) &&
                m.EffectiveFrom <= asOfDate &&
                (m.EffectiveTo == null || m.EffectiveTo >= asOfDate))
            .OrderBy(m => m.Status == activeStatus ? 0 : 1)
            .ThenByDescending(m => m.VersionNumber)
            .ThenByDescending(m => m.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static async Task<string?> ResolveDimensionLabelAsync(
        LedgerFlowDbContext context,
        long companyId,
        FinancialStatementDimensionKind dimensionKind,
        long? dimensionId,
        CancellationToken cancellationToken)
    {
        if (dimensionKind == FinancialStatementDimensionKind.None)
        {
            return null;
        }

        if (!dimensionId.HasValue || dimensionId.Value < 1)
        {
            throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"A positive DimensionId is required when DimensionKind is '{dimensionKind}'.");
        }

        var id = dimensionId.Value;
        (string Code, string NameEn)? found = dimensionKind switch
        {
            FinancialStatementDimensionKind.Branch => await context.Branches
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == id)
                .Select(d => new ValueTuple<string, string>(d.Code, d.NameEn))
                .Cast<(string Code, string NameEn)?>()
                .SingleOrDefaultAsync(cancellationToken),
            FinancialStatementDimensionKind.Department => await context.Departments
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == id)
                .Select(d => new ValueTuple<string, string>(d.Code, d.NameEn))
                .Cast<(string Code, string NameEn)?>()
                .SingleOrDefaultAsync(cancellationToken),
            FinancialStatementDimensionKind.CostCenter => await context.CostCenters
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == id)
                .Select(d => new ValueTuple<string, string>(d.Code, d.NameEn))
                .Cast<(string Code, string NameEn)?>()
                .SingleOrDefaultAsync(cancellationToken),
            FinancialStatementDimensionKind.Project => await context.Projects
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == id)
                .Select(d => new ValueTuple<string, string>(d.Code, d.NameEn))
                .Cast<(string Code, string NameEn)?>()
                .SingleOrDefaultAsync(cancellationToken),
            FinancialStatementDimensionKind.ProfitCenter => await context.ProfitCenters
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == id)
                .Select(d => new ValueTuple<string, string>(d.Code, d.NameEn))
                .Cast<(string Code, string NameEn)?>()
                .SingleOrDefaultAsync(cancellationToken),
            _ => throw new FinancialStatementDomainException(
                FinancialStatementRules.InvalidInputErrorCode,
                $"Unsupported dimension kind '{dimensionKind}'.")
        };

        if (found is null)
        {
            throw new FinancialStatementDomainException(
                ResourceNotFoundErrorCode,
                $"{dimensionKind} dimension {id} was not found.");
        }

        return $"{found.Value.Code} - {found.Value.NameEn}";
    }

    private sealed record JournalAggregateRow(
        long AccountId,
        DateOnly PostingDate,
        byte JournalType,
        long? ReversalOfJournalEntryId,
        decimal Debit,
        decimal Credit);

    private sealed class AccountBalanceAccumulator
    {
        public decimal OpeningDebit;
        public decimal OpeningCredit;
        public decimal ClosingDebit;
        public decimal ClosingCredit;
        public decimal PeriodDebitInclYec;
        public decimal PeriodCreditInclYec;
        public decimal PeriodDebitExYec;
        public decimal PeriodCreditExYec;
    }

    private sealed record DrilldownRawRow(
        long JournalEntryId,
        string? JournalNo,
        DateOnly PostingDate,
        byte JournalType,
        byte JournalStatus,
        long? ReversalOfJournalEntryId,
        string EntryDescription,
        string? EntryReferenceNo,
        long JournalEntryLineId,
        int LineNo,
        long AccountId,
        string AccountCode,
        string AccountNameEn,
        string? AccountNameAr,
        decimal Debit,
        decimal Credit,
        string? LineDescription,
        string? LineReferenceNo,
        long? BranchId,
        long? DepartmentId,
        long? CostCenterId,
        long? ProjectId,
        long? ProfitCenterId);
}
