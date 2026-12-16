using System.Runtime.CompilerServices;
using LedgerFlow.Application.Reporting;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Reporting;

public sealed class EfPostedJournalReadStore(string? connectionString)
    : IPostedJournalReadStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<ReportAccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var account = await context.Accounts
            .AsNoTracking()
            .TagWith("LedgerFlow.Reporting.GetAccount")
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.Id == accountId,
                cancellationToken);

        return account is null
            ? null
            : new ReportAccountSnapshot(
                account.Id,
                account.CompanyId,
                account.Code,
                account.NameEn,
                account.NameAr,
                account.NormalBalance);
    }

    public Task<IReadOnlyList<PostedJournalLineSnapshot>> ListLinesAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId,
        CancellationToken cancellationToken) =>
        ListLinesAsync(
            companyId,
            fromDate,
            toDate,
            accountId,
            skip: null,
            take: null,
            cancellationToken);

    public async Task<IReadOnlyList<PostedJournalLineSnapshot>> ListLinesAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId,
        int? skip,
        int? take,
        CancellationToken cancellationToken)
    {
        ValidateWindow(skip, take);
        await using var context = CreateContext();

        var ordered = BuildOrderedLinesQuery(context, companyId, fromDate, toDate, accountId);
        ordered = ApplyWindow(ordered, skip, take);

        var rows = await ordered.ToArrayAsync(cancellationToken);

        return rows
            .Select(row => new PostedJournalLineSnapshot(
                row.JournalEntryId,
                row.JournalNo,
                row.JournalType,
                row.JournalStatus,
                row.PostingDate,
                row.JournalReferenceNo,
                row.JournalDescription,
                row.ReversalOfJournalEntryId,
                row.LineNo,
                row.AccountId,
                row.AccountCode,
                row.AccountNameEn,
                row.AccountNameAr,
                row.AccountNormalBalanceCode,
                row.PartyId,
                row.PartyCode,
                row.PartyNameEn,
                row.PartyNameAr,
                row.Debit,
                row.Credit,
                row.LineDescription,
                row.LineReferenceNo))
            .ToArray();
    }

    public async IAsyncEnumerable<PostedJournalLineSnapshot> StreamLinesAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId,
        int? skip = null,
        int? take = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ValidateWindow(skip, take);
        await using var context = CreateContext();

        var ordered = ApplyWindow(
            BuildOrderedLinesQuery(context, companyId, fromDate, toDate, accountId),
            skip,
            take);

        await foreach (var row in ordered.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            yield return new PostedJournalLineSnapshot(
                row.JournalEntryId,
                row.JournalNo,
                row.JournalType,
                row.JournalStatus,
                row.PostingDate,
                row.JournalReferenceNo,
                row.JournalDescription,
                row.ReversalOfJournalEntryId,
                row.LineNo,
                row.AccountId,
                row.AccountCode,
                row.AccountNameEn,
                row.AccountNameAr,
                row.AccountNormalBalanceCode,
                row.PartyId,
                row.PartyCode,
                row.PartyNameEn,
                row.PartyNameAr,
                row.Debit,
                row.Credit,
                row.LineDescription,
                row.LineReferenceNo);
        }
    }

    private static IQueryable<PostedJournalLineProjection> BuildOrderedLinesQuery(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId)
    {
        var query =
            from line in context.JournalEntryLines.AsNoTracking()
                .TagWith("LedgerFlow.Reporting.ListLines")
            join journal in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                equals new { journal.CompanyId, JournalEntryId = journal.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, AccountId = line.AccountId }
                equals new { account.CompanyId, AccountId = account.Id }
            join party in context.Parties.AsNoTracking()
                on new { line.CompanyId, PartyId = line.PartyId }
                equals new { party.CompanyId, PartyId = (long?)party.Id }
                into matchingParties
            from party in matchingParties.DefaultIfEmpty()
            where
                line.CompanyId == companyId &&
                journal.PostingDate >= fromDate &&
                journal.PostingDate <= toDate &&
                (journal.Status == (byte)JournalStatus.Posted ||
                 journal.Status == (byte)JournalStatus.Reversed)
            select new PostedJournalLineProjection(
                journal.Id,
                journal.JournalNo,
                journal.JournalType,
                journal.Status,
                journal.PostingDate,
                journal.ReferenceNo,
                journal.Description,
                journal.ReversalOfJournalEntryId,
                line.LineNo,
                line.AccountId,
                account.Code,
                account.NameEn,
                account.NameAr,
                account.NormalBalance,
                line.PartyId,
                party == null ? null : party.PartyCode,
                party == null ? null : party.NameEn,
                party == null ? null : party.NameAr,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo);

        if (accountId is { } requestedAccountId)
        {
            query = query.Where(row => row.AccountId == requestedAccountId);
        }

        return query
            .OrderBy(row => row.PostingDate)
            .ThenBy(row => row.JournalEntryId)
            .ThenBy(row => row.LineNo);
    }

    public async Task<ReportMovementTotals> GetAccountMovementBeforeAsync(
        long companyId,
        long accountId,
        DateOnly beforeDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var totals = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.GetAccountOpening")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                where
                    line.CompanyId == companyId &&
                    line.AccountId == accountId &&
                    journal.PostingDate < beforeDate &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                select new
                {
                    line.Debit,
                    line.Credit
                })
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Debit = group.Sum(line => line.Debit),
                Credit = group.Sum(line => line.Credit)
            })
            .SingleOrDefaultAsync(cancellationToken);

        return totals is null
            ? new ReportMovementTotals(0m, 0m)
            : new ReportMovementTotals(totals.Debit, totals.Credit);
    }


    public async Task<IReadOnlyList<TrialBalanceAccountSnapshot>> ListTrialBalanceAccountsAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var accounts = await context.Accounts
            .AsNoTracking()
            .TagWith("LedgerFlow.Reporting.TrialBalance.Accounts")
            .Where(account => account.CompanyId == companyId)
            .OrderBy(account => account.Code)
            .ThenBy(account => account.Id)
            .Select(account => new ReportAccountSnapshot(
                account.Id,
                account.CompanyId,
                account.Code,
                account.NameEn,
                account.NameAr,
                account.NormalBalance))
            .ToArrayAsync(cancellationToken);

        var openingMovements = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.TrialBalance.Opening")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                where
                    line.CompanyId == companyId &&
                    journal.PostingDate < fromDate &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                group line by line.AccountId
                into movement
                select new
                {
                    AccountId = movement.Key,
                    Debit = movement.Sum(line => line.Debit),
                    Credit = movement.Sum(line => line.Credit)
                })
            .ToDictionaryAsync(
                movement => movement.AccountId,
                movement => new ReportMovementTotals(
                    movement.Debit,
                    movement.Credit),
                cancellationToken);

        var periodMovements = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.TrialBalance.Period")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                where
                    line.CompanyId == companyId &&
                    journal.PostingDate >= fromDate &&
                    journal.PostingDate <= toDate &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                group line by line.AccountId
                into movement
                select new
                {
                    AccountId = movement.Key,
                    Debit = movement.Sum(line => line.Debit),
                    Credit = movement.Sum(line => line.Credit)
                })
            .ToDictionaryAsync(
                movement => movement.AccountId,
                movement => new ReportMovementTotals(
                    movement.Debit,
                    movement.Credit),
                cancellationToken);

        var rows = new List<TrialBalanceAccountSnapshot>(accounts.Length);
        foreach (var account in accounts)
        {
            openingMovements.TryGetValue(account.Id, out var opening);
            periodMovements.TryGetValue(account.Id, out var period);

            var openingDebit = opening?.Debit ?? 0m;
            var openingCredit = opening?.Credit ?? 0m;
            var periodDebit = period?.Debit ?? 0m;
            var periodCredit = period?.Credit ?? 0m;

            if (openingDebit == 0m &&
                openingCredit == 0m &&
                periodDebit == 0m &&
                periodCredit == 0m)
            {
                continue;
            }

            rows.Add(
                new TrialBalanceAccountSnapshot(
                    account.Id,
                    account.CompanyId,
                    account.Code,
                    account.NameEn,
                    account.NameAr,
                    account.NormalBalanceCode,
                    openingDebit,
                    openingCredit,
                    periodDebit,
                    periodCredit));
        }

        return rows;
    }


    public async Task<ReportPartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var party = await context.Parties
            .AsNoTracking()
            .TagWith("LedgerFlow.Reporting.GetParty")
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.Id == partyId,
                cancellationToken);

        return party is null
            ? null
            : new ReportPartySnapshot(
                party.Id,
                party.CompanyId,
                party.PartyCode,
                party.PartyType,
                party.NameEn,
                party.NameAr);
    }

    public Task<IReadOnlyList<PostedJournalLineSnapshot>> ListPartyControlLinesAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken) =>
        ListPartyControlLinesAsync(
            companyId,
            partyId,
            controlAccountType,
            fromDate,
            toDate,
            skip: null,
            take: null,
            cancellationToken);

    public async Task<IReadOnlyList<PostedJournalLineSnapshot>> ListPartyControlLinesAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly fromDate,
        DateOnly toDate,
        int? skip,
        int? take,
        CancellationToken cancellationToken)
    {
        ValidateControlAccountType(controlAccountType);
        ValidateWindow(skip, take);
        await using var context = CreateContext();

        IQueryable<PostedJournalLineSnapshot> query =
            from line in context.JournalEntryLines.AsNoTracking()
                .TagWith("LedgerFlow.Reporting.PartyControlLines")
            join journal in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                equals new { journal.CompanyId, JournalEntryId = journal.Id }
            join account in context.Accounts.AsNoTracking()
                on new { line.CompanyId, AccountId = line.AccountId }
                equals new { account.CompanyId, AccountId = account.Id }
            join party in context.Parties.AsNoTracking()
                on new { line.CompanyId, PartyId = line.PartyId }
                equals new { party.CompanyId, PartyId = (long?)party.Id }
            where
                line.CompanyId == companyId &&
                line.PartyId == partyId &&
                account.IsControlAccount &&
                account.ControlAccountType == (byte)controlAccountType &&
                journal.PostingDate >= fromDate &&
                journal.PostingDate <= toDate &&
                (journal.Status == (byte)JournalStatus.Posted ||
                 journal.Status == (byte)JournalStatus.Reversed)
            orderby journal.PostingDate, journal.Id, line.LineNo
            select new PostedJournalLineSnapshot(
                journal.Id,
                journal.JournalNo,
                journal.JournalType,
                journal.Status,
                journal.PostingDate,
                journal.ReferenceNo,
                journal.Description,
                journal.ReversalOfJournalEntryId,
                line.LineNo,
                line.AccountId,
                account.Code,
                account.NameEn,
                account.NameAr,
                account.NormalBalance,
                line.PartyId,
                party.PartyCode,
                party.NameEn,
                party.NameAr,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo);

        query = ApplyWindow(query, skip, take);

        return await query.ToArrayAsync(cancellationToken);
    }

    public async Task<ReportMovementTotals> GetPartyControlMovementBeforeAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly beforeDate,
        CancellationToken cancellationToken)
    {
        ValidateControlAccountType(controlAccountType);
        await using var context = CreateContext();

        var totals = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.PartyControlOpening")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                join account in context.Accounts.AsNoTracking()
                    on new { line.CompanyId, AccountId = line.AccountId }
                    equals new { account.CompanyId, AccountId = account.Id }
                where
                    line.CompanyId == companyId &&
                    line.PartyId == partyId &&
                    account.IsControlAccount &&
                    account.ControlAccountType == (byte)controlAccountType &&
                    journal.PostingDate < beforeDate &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                select new
                {
                    line.Debit,
                    line.Credit
                })
            .GroupBy(_ => 1)
            .Select(group => new
            {
                Debit = group.Sum(line => line.Debit),
                Credit = group.Sum(line => line.Credit)
            })
            .SingleOrDefaultAsync(cancellationToken);

        return totals is null
            ? new ReportMovementTotals(0m, 0m)
            : new ReportMovementTotals(totals.Debit, totals.Credit);
    }

    public async Task<IReadOnlyList<ControlAccountReconciliationSnapshot>> ListControlAccountReconciliationAsync(
        long companyId,
        ControlAccountType controlAccountType,
        CancellationToken cancellationToken)
    {
        ValidateControlAccountType(controlAccountType);
        await using var context = CreateContext();

        var requiredPartyType = controlAccountType == ControlAccountType.AccountsReceivable
            ? (byte)PartyType.Customer
            : (byte)PartyType.Supplier;
        var bothPartyType = (byte)PartyType.Both;

        var accounts = await context.Accounts
            .AsNoTracking()
            .TagWith("LedgerFlow.Reporting.Reconciliation.Accounts")
            .Where(account =>
                account.CompanyId == companyId &&
                account.IsControlAccount &&
                account.ControlAccountType == (byte)controlAccountType)
            .OrderBy(account => account.Code)
            .ThenBy(account => account.Id)
            .Select(account => new ReportAccountSnapshot(
                account.Id,
                account.CompanyId,
                account.Code,
                account.NameEn,
                account.NameAr,
                account.NormalBalance))
            .ToArrayAsync(cancellationToken);

        var generalLedgerMovements = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.Reconciliation.GeneralLedger")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                join account in context.Accounts.AsNoTracking()
                    on new { line.CompanyId, AccountId = line.AccountId }
                    equals new { account.CompanyId, AccountId = account.Id }
                where
                    line.CompanyId == companyId &&
                    account.IsControlAccount &&
                    account.ControlAccountType == (byte)controlAccountType &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                group line by line.AccountId
                into movement
                select new
                {
                    AccountId = movement.Key,
                    Debit = movement.Sum(line => line.Debit),
                    Credit = movement.Sum(line => line.Credit)
                })
            .ToDictionaryAsync(
                movement => movement.AccountId,
                movement => new ReportMovementTotals(
                    movement.Debit,
                    movement.Credit),
                cancellationToken);

        var subledgerMovements = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.Reconciliation.Subledger")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                join account in context.Accounts.AsNoTracking()
                    on new { line.CompanyId, AccountId = line.AccountId }
                    equals new { account.CompanyId, AccountId = account.Id }
                join party in context.Parties.AsNoTracking()
                    on new { line.CompanyId, PartyId = line.PartyId }
                    equals new { party.CompanyId, PartyId = (long?)party.Id }
                where
                    line.CompanyId == companyId &&
                    account.IsControlAccount &&
                    account.ControlAccountType == (byte)controlAccountType &&
                    (party.PartyType == requiredPartyType ||
                     party.PartyType == bothPartyType) &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                group line by line.AccountId
                into movement
                select new
                {
                    AccountId = movement.Key,
                    Debit = movement.Sum(line => line.Debit),
                    Credit = movement.Sum(line => line.Credit)
                })
            .ToDictionaryAsync(
                movement => movement.AccountId,
                movement => new ReportMovementTotals(
                    movement.Debit,
                    movement.Credit),
                cancellationToken);

        var invalidPartyCounts = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.Reconciliation.PartyIntegrity")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                join account in context.Accounts.AsNoTracking()
                    on new { line.CompanyId, AccountId = line.AccountId }
                    equals new { account.CompanyId, AccountId = account.Id }
                join party in context.Parties.AsNoTracking()
                    on new { line.CompanyId, PartyId = line.PartyId }
                    equals new { party.CompanyId, PartyId = (long?)party.Id }
                    into matchingParties
                from party in matchingParties.DefaultIfEmpty()
                where
                    line.CompanyId == companyId &&
                    account.IsControlAccount &&
                    account.ControlAccountType == (byte)controlAccountType &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed) &&
                    (line.PartyId == null ||
                     party == null ||
                     (party.PartyType != requiredPartyType &&
                      party.PartyType != bothPartyType))
                group line by line.AccountId
                into invalidLines
                select new
                {
                    AccountId = invalidLines.Key,
                    Count = invalidLines.Count()
                })
            .ToDictionaryAsync(
                item => item.AccountId,
                item => item.Count,
                cancellationToken);

        var rows = new List<ControlAccountReconciliationSnapshot>(accounts.Length);
        foreach (var account in accounts)
        {
            generalLedgerMovements.TryGetValue(account.Id, out var generalLedger);
            subledgerMovements.TryGetValue(account.Id, out var subledger);
            invalidPartyCounts.TryGetValue(account.Id, out var invalidPartyLineCount);

            rows.Add(
                new ControlAccountReconciliationSnapshot(
                    account.Id,
                    account.CompanyId,
                    account.Code,
                    account.NameEn,
                    account.NameAr,
                    account.NormalBalanceCode,
                    controlAccountType,
                    generalLedger?.Debit ?? 0m,
                    generalLedger?.Credit ?? 0m,
                    subledger?.Debit ?? 0m,
                    subledger?.Credit ?? 0m,
                    invalidPartyLineCount));
        }

        return rows;
    }

    public async Task<IReadOnlyList<OrganizationalDimensionMovementSnapshot>> ListOrganizationalDimensionMovementsAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(dimensionType))
        {
            throw new ArgumentOutOfRangeException(
                nameof(dimensionType),
                dimensionType,
                "Organizational dimension type is invalid.");
        }

        await using var context = CreateContext();

        var movements = await (
                from line in context.JournalEntryLines.AsNoTracking()
                    .TagWith("LedgerFlow.Reporting.OrganizationalDimensionSummary")
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, JournalEntryId = line.JournalEntryId }
                    equals new { journal.CompanyId, JournalEntryId = journal.Id }
                where
                    line.CompanyId == companyId &&
                    journal.PostingDate >= fromDate &&
                    journal.PostingDate <= toDate &&
                    (journal.Status == (byte)JournalStatus.Posted ||
                     journal.Status == (byte)JournalStatus.Reversed)
                select new
                {
                    DimensionId =
                        dimensionType == OrganizationalDimensionType.CostCenter ? line.CostCenterId :
                        dimensionType == OrganizationalDimensionType.Department ? line.DepartmentId :
                        dimensionType == OrganizationalDimensionType.Branch ? line.BranchId :
                        dimensionType == OrganizationalDimensionType.Project ? line.ProjectId :
                        line.ProfitCenterId,
                    line.Debit,
                    line.Credit
                })
            .GroupBy(row => row.DimensionId)
            .Select(group => new
            {
                DimensionId = group.Key,
                Debit = group.Sum(row => row.Debit),
                Credit = group.Sum(row => row.Credit),
                LineCount = group.Count()
            })
            .ToArrayAsync(cancellationToken);

        var ids = movements
            .Where(row => row.DimensionId.HasValue)
            .Select(row => row.DimensionId!.Value)
            .Distinct()
            .ToArray();

        var metadata = dimensionType switch
        {
            OrganizationalDimensionType.CostCenter =>
                await LoadDimensionMetadataAsync<CostCenter>(context, companyId, ids, cancellationToken),
            OrganizationalDimensionType.Department =>
                await LoadDimensionMetadataAsync<Department>(context, companyId, ids, cancellationToken),
            OrganizationalDimensionType.Branch =>
                await LoadDimensionMetadataAsync<Branch>(context, companyId, ids, cancellationToken),
            OrganizationalDimensionType.Project =>
                await LoadDimensionMetadataAsync<ProjectDimension>(context, companyId, ids, cancellationToken),
            OrganizationalDimensionType.ProfitCenter =>
                await LoadDimensionMetadataAsync<ProfitCenter>(context, companyId, ids, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(dimensionType))
        };

        return movements
            .OrderBy(row => row.DimensionId.HasValue ? 0 : 1)
            .ThenBy(row =>
                row.DimensionId.HasValue &&
                metadata.TryGetValue(row.DimensionId.Value, out var item)
                    ? item.Code
                    : string.Empty,
                StringComparer.Ordinal)
            .ThenBy(row => row.DimensionId)
            .Select(row =>
            {
                if (row.DimensionId is not { } dimensionId)
                {
                    return new OrganizationalDimensionMovementSnapshot(
                        null,
                        null,
                        null,
                        null,
                        row.Debit,
                        row.Credit,
                        row.LineCount);
                }

                metadata.TryGetValue(dimensionId, out var item);
                return new OrganizationalDimensionMovementSnapshot(
                    dimensionId,
                    item?.Code,
                    item?.NameEn,
                    item?.NameAr,
                    row.Debit,
                    row.Credit,
                    row.LineCount);
            })
            .ToArray();
    }

    private static async Task<Dictionary<long, DimensionMetadata>> LoadDimensionMetadataAsync<TEntity>(
        LedgerFlowDbContext context,
        long companyId,
        long[] ids,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity
    {
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await context.Set<TEntity>()
            .AsNoTracking()
            .Where(item =>
                item.CompanyId == companyId &&
                ids.Contains(item.Id))
            .Select(item => new
            {
                item.Id,
                item.Code,
                item.NameEn,
                item.NameAr
            })
            .ToArrayAsync(cancellationToken);

        return rows.ToDictionary(
            item => item.Id,
            item => new DimensionMetadata(
                item.Code,
                item.NameEn,
                item.NameAr));
    }

    private sealed record PostedJournalLineProjection(
        long JournalEntryId,
        string? JournalNo,
        byte JournalType,
        byte JournalStatus,
        DateOnly PostingDate,
        string? JournalReferenceNo,
        string JournalDescription,
        long? ReversalOfJournalEntryId,
        int LineNo,
        long AccountId,
        string AccountCode,
        string AccountNameEn,
        string? AccountNameAr,
        string AccountNormalBalanceCode,
        long? PartyId,
        string? PartyCode,
        string? PartyNameEn,
        string? PartyNameAr,
        decimal Debit,
        decimal Credit,
        string? LineDescription,
        string? LineReferenceNo);

    private sealed record DimensionMetadata(
        string Code,
        string NameEn,
        string? NameAr);

    private static void ValidateWindow(int? skip, int? take)
    {
        if (skip is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(skip),
                skip,
                "Reporting pagination skip must be zero or greater.");
        }

        if (take is <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(take),
                take,
                "Reporting pagination take must be greater than zero.");
        }
    }

    private static IQueryable<T> ApplyWindow<T>(
        IQueryable<T> query,
        int? skip,
        int? take)
    {
        if (skip is > 0)
        {
            query = query.Skip(skip.Value);
        }

        if (take is > 0)
        {
            query = query.Take(take.Value);
        }

        return query;
    }

    private static void ValidateControlAccountType(ControlAccountType controlAccountType)
    {
        if (controlAccountType is not
            (ControlAccountType.AccountsReceivable or ControlAccountType.AccountsPayable))
        {
            throw new ArgumentOutOfRangeException(
                nameof(controlAccountType),
                controlAccountType,
                "Reporting reconciliation supports only AR or AP control accounts.");
        }
    }

    private LedgerFlowDbContext CreateContext()
    {
        var connectionString = string.IsNullOrWhiteSpace(_connectionString)
            ? throw new InvalidOperationException(
                "ConnectionStrings:LedgerFlow is required for reporting queries.")
            : _connectionString;

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(
                connectionString,
                sqlServer => sqlServer.EnableRetryOnFailure(
                    maxRetryCount: 2,
                    maxRetryDelay: TimeSpan.FromMilliseconds(100),
                    errorNumbersToAdd: [1205]))
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
