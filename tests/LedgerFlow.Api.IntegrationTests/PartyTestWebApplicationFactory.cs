using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Parties;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PartyTestWebApplicationFactory : AccountTestWebApplicationFactory
{
    public TestPartyStore PartyStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPartyStore>();
            services.RemoveAll<IPartyApprovalStore>();
            services.AddSingleton<IPartyStore>(PartyStore);
            services.AddSingleton<IPartyApprovalStore>(PartyStore);

            services.RemoveAll<IWorkflowStore>();
            services.RemoveAll<WorkflowService>();
            services.RemoveAll<WorkflowApprovalGate>();
            var workflowStore = new NoWorkflowPolicyStore();
            services.AddSingleton<IWorkflowStore>(workflowStore);
            services.AddSingleton<WorkflowService>();
            services.AddSingleton<WorkflowApprovalGate>();
        });
    }
}

public sealed class TestPartyStore : IPartyStore, IPartyApprovalStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, PartySnapshot> _parties;
    private long _nextId = 600;
    private long _rowVersion = 50;
    private int _auditCount;

    public TestPartyStore()
    {
        _parties = new Dictionary<long, PartySnapshot>
        {
            [500] = Party(
                500,
                "C0001",
                PartyType.Customer,
                "Al Noor Trading",
                "شركة النور للتجارة",
                120,
                null,
                true),
            [501] = Party(
                501,
                "S0001",
                PartyType.Supplier,
                "Historical Supplier",
                "مورد تاريخي",
                null,
                310,
                false)
        };
    }

    public int AuditCount
    {
        get
        {
            lock (_gate)
            {
                return _auditCount;
            }
        }
    }

    public Task<PagedResult<PartySnapshot>> SearchAsync(
        long companyId,
        PartySearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var query = _parties.Values.Where(party => party.CompanyId == companyId);

            if (criteria.PartyType is { } partyType)
            {
                query = query.Where(party => party.PartyType == partyType);
            }

            if (!string.IsNullOrWhiteSpace(criteria.Search))
            {
                var search = criteria.Search!;
                query = query.Where(party =>
                    party.PartyCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    party.NameEn.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (party.NameAr?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            var ordered = query.OrderBy(party => party.PartyCode, StringComparer.Ordinal).ToArray();
            return Task.FromResult(new PagedResult<PartySnapshot>(
                ordered
                    .Skip((criteria.Page - 1) * criteria.PageSize)
                    .Take(criteria.PageSize)
                    .Select(Clone)
                    .ToArray(),
                criteria.Page,
                criteria.PageSize,
                ordered.Length));
        }
    }

    public Task<PartySnapshot?> GetAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<PartySnapshot?>(
                _parties.TryGetValue(partyId, out var party) && party.CompanyId == companyId
                    ? Clone(party)
                    : null);
        }
    }

    public Task<PartyStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_parties.Values.Any(party =>
                    party.CompanyId == companyId &&
                    string.Equals(party.PartyCode, mutation.PartyCode, StringComparison.Ordinal)))
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.DuplicateCode,
                    null));
            }

            var id = ++_nextId;
            var party = Snapshot(id, companyId, mutation, true, NextRowVersion());
            _parties[id] = party;
            _auditCount++;

            return Task.FromResult(new PartyStoreWriteResult(
                PartyStoreWriteStatus.Success,
                Clone(party)));
        }
    }

    public Task<PartyStoreWriteResult> UpdateAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        PartyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_parties.TryGetValue(partyId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.NotFound,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            if (_parties.Values.Any(party =>
                    party.CompanyId == companyId &&
                    party.Id != partyId &&
                    string.Equals(party.PartyCode, mutation.PartyCode, StringComparison.Ordinal)))
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.DuplicateCode,
                    null));
            }

            var updated = Snapshot(
                partyId,
                companyId,
                mutation,
                existing.IsActive,
                NextRowVersion());
            _parties[partyId] = updated;
            _auditCount++;

            return Task.FromResult(new PartyStoreWriteResult(
                PartyStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    public Task<PartyStoreWriteResult> ActivateApprovedAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        SetActiveAsync(
            companyId,
            partyId,
            userId,
            correlationId,
            occurredAtUtc,
            true,
            expectedRowVersion,
            cancellationToken);

    public Task<PartyStoreWriteResult> SetActiveAsync(
        long companyId,
        long partyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_parties.TryGetValue(partyId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.NotFound,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PartyStoreWriteResult(
                    PartyStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = existing with
            {
                IsActive = isActive,
                RowVersion = NextRowVersion()
            };
            _parties[partyId] = updated;
            _auditCount++;

            return Task.FromResult(new PartyStoreWriteResult(
                PartyStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    private byte[] NextRowVersion()
    {
        _rowVersion++;
        return BitConverter.GetBytes(_rowVersion);
    }

    private static PartySnapshot Party(
        long id,
        string code,
        PartyType partyType,
        string nameEn,
        string? nameAr,
        long? defaultReceivableAccountId,
        long? defaultPayableAccountId,
        bool isActive) =>
        new(
            id,
            1,
            code,
            partyType,
            nameEn,
            nameAr,
            null,
            null,
            null,
            null,
            null,
            defaultReceivableAccountId,
            defaultPayableAccountId,
            isActive,
            null,
            BitConverter.GetBytes(id));

    private static PartySnapshot Snapshot(
        long id,
        long companyId,
        PartyMutation mutation,
        bool isActive,
        byte[] rowVersion) =>
        new(
            id,
            companyId,
            mutation.PartyCode,
            mutation.PartyType,
            mutation.NameEn,
            mutation.NameAr,
            mutation.TaxRegistrationNo,
            mutation.NationalOrCompanyNo,
            mutation.Address,
            mutation.Phone,
            mutation.Email,
            mutation.DefaultReceivableAccountId,
            mutation.DefaultPayableAccountId,
            isActive,
            mutation.Notes,
            rowVersion);

    private static PartySnapshot Clone(PartySnapshot party) =>
        party with { RowVersion = party.RowVersion.ToArray() };
}
