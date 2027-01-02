using System.Text.Json;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Localization;
using LedgerFlow.Application.Parties;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Parties;

public sealed class EfPartyStore(string? connectionString) : IPartyStore, IPartyApprovalStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<PagedResult<PartySnapshot>> SearchAsync(
        long companyId,
        PartySearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var query = context.Parties
            .AsNoTracking()
            .TagWith("LedgerFlow.Parties.SearchParties")
            .Where(party => party.CompanyId == companyId);

        if (criteria.PartyType is { } partyType)
        {
            query = query.Where(party => party.PartyType == (byte)partyType);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Search))
        {
            var search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search)!;
            if (ArabicSearchNormalizer.ContainsArabic(search))
            {
                query = query.Where(party =>
                    party.PartyCode.Contains(search) ||
                    EF.Functions.Collate(
                        party.NameEn,
                        DatabaseTextSemantics.SearchTextCollation).Contains(search) ||
                    (party.NameAr != null &&
                     EF.Functions.Collate(
                        party.NameAr!
                        .Replace("أ", "ا")
                        .Replace("إ", "ا")
                        .Replace("آ", "ا")
                        .Replace("ٱ", "ا")
                        .Replace("ى", "ي")
                        .Replace("ؤ", "و")
                        .Replace("ئ", "ي")
                        .Replace("ک", "ك")
                        .Replace("ی", "ي")
                        .Replace("ـ", ""),
                        DatabaseTextSemantics.SearchTextCollation).Contains(search)));
            }
            else
            {
                query = query.Where(party =>
                    party.PartyCode.Contains(search) ||
                    party.NameEn.Contains(search) ||
                    (party.NameAr != null && party.NameAr.Contains(search)));
            }
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var entities = await query
            .OrderBy(party => party.PartyCode)
            .ThenBy(party => party.Id)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToArrayAsync(cancellationToken);

        return new PagedResult<PartySnapshot>(
            entities.Select(ToSnapshot).ToArray(),
            criteria.Page,
            criteria.PageSize,
            totalCount);
    }

    public async Task<PartySnapshot?> GetAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entity = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(
                party => party.CompanyId == companyId && party.Id == partyId,
                cancellationToken);

        return entity is null ? null : ToSnapshot(entity);
    }

    public async Task<PartyStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var party = new Party
        {
            CompanyId = companyId,
            PartyCode = mutation.PartyCode,
            PartyType = (byte)mutation.PartyType,
            NameEn = mutation.NameEn,
            NameAr = mutation.NameAr,
            TaxRegistrationNo = mutation.TaxRegistrationNo,
            NationalOrCompanyNo = mutation.NationalOrCompanyNo,
            Address = mutation.Address,
            Phone = mutation.Phone,
            Email = mutation.Email,
            DefaultReceivableAccountId = mutation.DefaultReceivableAccountId,
            DefaultPayableAccountId = mutation.DefaultPayableAccountId,
            IsActive = mutation.IsActive,
            IsPendingApproval = mutation.IsPendingApproval,
            Notes = mutation.Notes,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.Parties.Add(party);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.DuplicateCode, null);
        }

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "PARTY_CREATED",
            party.Id,
            null,
            AuditState(party)));

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new PartyStoreWriteResult(PartyStoreWriteStatus.Success, ToSnapshot(party));
    }

    public async Task<PartyStoreWriteResult> UpdateAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        var party = await context.Parties.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == partyId,
            cancellationToken);

        if (party is null)
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.NotFound, null);
        }

        var before = AuditState(party);
        context.Entry(party).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;

        party.PartyCode = mutation.PartyCode;
        party.PartyType = (byte)mutation.PartyType;
        party.NameEn = mutation.NameEn;
        party.NameAr = mutation.NameAr;
        party.TaxRegistrationNo = mutation.TaxRegistrationNo;
        party.NationalOrCompanyNo = mutation.NationalOrCompanyNo;
        party.Address = mutation.Address;
        party.Phone = mutation.Phone;
        party.Email = mutation.Email;
        party.DefaultReceivableAccountId = mutation.DefaultReceivableAccountId;
        party.DefaultPayableAccountId = mutation.DefaultPayableAccountId;
        party.Notes = mutation.Notes;
        if (mutation.IsPendingApproval)
        {
            party.IsActive = false;
            party.IsPendingApproval = true;
        }
        party.UpdatedByUserId = userId;
        party.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "PARTY_CHANGED",
            party.Id,
            before,
            AuditState(party)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.DuplicateCode, null);
        }

        return new PartyStoreWriteResult(PartyStoreWriteStatus.Success, ToSnapshot(party));
    }

    public async Task<PartyStoreWriteResult> SetActiveAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        var party = await context.Parties.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == partyId,
            cancellationToken);

        if (party is null)
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.NotFound, null);
        }

        var before = AuditState(party);
        context.Entry(party).Property(candidate => candidate.RowVersion).OriginalValue = expectedRowVersion;

        if (isActive && party.IsPendingApproval)
        {
            return new PartyStoreWriteResult(
                PartyStoreWriteStatus.LifecycleConflict,
                ToSnapshot(party));
        }

        party.IsActive = isActive;
        party.UpdatedByUserId = userId;
        party.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            isActive ? "PARTY_REACTIVATED" : "PARTY_DEACTIVATED",
            party.Id,
            before,
            AuditState(party)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new PartyStoreWriteResult(PartyStoreWriteStatus.Success, ToSnapshot(party));
    }

    public async Task<PartyStoreWriteResult> ActivateApprovedAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        var party = await context.Parties.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == partyId,
            cancellationToken);

        if (party is null)
        {
            return new PartyStoreWriteResult(PartyStoreWriteStatus.NotFound, null);
        }

        if (party.IsActive || !party.IsPendingApproval)
        {
            return new PartyStoreWriteResult(
                PartyStoreWriteStatus.LifecycleConflict,
                ToSnapshot(party));
        }

        var before = AuditState(party);
        context.Entry(party).Property(candidate => candidate.RowVersion).OriginalValue =
            expectedRowVersion;

        party.IsActive = true;
        party.IsPendingApproval = false;
        party.UpdatedByUserId = userId;
        party.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "PARTY_APPROVAL_ACTIVATED",
            party.Id,
            before,
            AuditState(party)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PartyStoreWriteResult(
                PartyStoreWriteStatus.ConcurrencyConflict,
                null);
        }

        return new PartyStoreWriteResult(
            PartyStoreWriteStatus.Success,
            ToSnapshot(party));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for Party access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static PartySnapshot ToSnapshot(Party party) =>
        new(
            party.Id,
            party.CompanyId,
            party.PartyCode,
            (PartyType)party.PartyType,
            party.NameEn,
            party.NameAr,
            party.TaxRegistrationNo,
            party.NationalOrCompanyNo,
            party.Address,
            party.Phone,
            party.Email,
            party.DefaultReceivableAccountId,
            party.DefaultPayableAccountId,
            party.IsActive,
            party.Notes,
            party.RowVersion.ToArray(),
            party.IsPendingApproval);

    private static AuditEvent NewAudit(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        string eventType,
        long partyId,
        PartyAuditState? before,
        PartyAuditState after) =>
        new()
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = "Party",
            EntityId = partyId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static PartyAuditState AuditState(Party party) =>
        new(
            party.PartyCode,
            party.PartyType,
            party.NameEn,
            party.NameAr,
            RedactPii(party.TaxRegistrationNo),
            RedactPii(party.NationalOrCompanyNo),
            RedactPii(party.Address),
            RedactPii(party.Phone),
            RedactPii(party.Email),
            party.DefaultReceivableAccountId,
            party.DefaultPayableAccountId,
            party.IsActive,
            party.Notes,
            party.IsPendingApproval);

    private static string? RedactPii(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : ComplianceRules.RedactedPlaceholder;

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record PartyAuditState(
        string PartyCode,
        byte PartyType,
        string NameEn,
        string? NameAr,
        string? TaxRegistrationNo,
        string? NationalOrCompanyNo,
        string? Address,
        string? Phone,
        string? Email,
        long? DefaultReceivableAccountId,
        long? DefaultPayableAccountId,
        bool IsActive,
        string? Notes,
        bool IsPendingApproval);
}
