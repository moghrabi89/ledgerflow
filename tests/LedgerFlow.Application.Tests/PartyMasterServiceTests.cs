using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Application.Tests;

public sealed class PartyMasterServiceTests
{
    [Fact]
    public async Task InvalidReceivableControlAccountIsRejectedBeforePersistence()
    {
        var partyStore = new RecordingPartyStore();
        var accountStore = new LookupAccountStore(
            Account(
                10,
                isControl: false,
                ControlAccountType.None,
                PartyRoleRequirement.None));
        var service = new PartyMasterService(partyStore, accountStore);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PartiesCreate),
            NewParty(10, null),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("active posting control account", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, partyStore.CreateCalls);
    }

    [Fact]
    public async Task MissingOrCrossCompanyDefaultAccountIsRejected()
    {
        var partyStore = new RecordingPartyStore();
        var service = new PartyMasterService(
            partyStore,
            new LookupAccountStore());

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PartiesCreate),
            NewParty(999, null),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("authenticated company", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, partyStore.CreateCalls);
    }

    [Fact]
    public async Task ValidBothPartyUsesCompatibleArAndApControls()
    {
        var partyStore = new RecordingPartyStore();
        var accountStore = new LookupAccountStore(
            Account(
                10,
                isControl: true,
                ControlAccountType.AccountsReceivable,
                PartyRoleRequirement.CustomerOrBoth),
            Account(
                20,
                isControl: true,
                ControlAccountType.AccountsPayable,
                PartyRoleRequirement.SupplierOrBoth));
        var service = new PartyMasterService(partyStore, accountStore);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PartiesCreate),
            NewParty(10, 20, PartyType.Both),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Success, result.Status);
        Assert.Equal(1, partyStore.CreateCalls);
    }

    [Fact]
    public async Task ApplicationBoundaryEnforcesPartyPermissions()
    {
        var partyStore = new RecordingPartyStore();
        var service = new PartyMasterService(
            partyStore,
            new LookupAccountStore());

        var read = await service.SearchAsync(
            Actor(),
            new PartySearchCriteria(null, null, 1, 100),
            TestContext.Current.CancellationToken);
        var write = await service.CreateAsync(
            Actor(PermissionKeys.PartiesView),
            NewParty(null, null),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Forbidden, read.Status);
        Assert.Equal(PartyOperationStatus.Forbidden, write.Status);
        Assert.Equal(0, partyStore.CreateCalls);
    }

    [Fact]
    public async Task StaleStateChangeTokenIsRejectedBeforeStoreMutation()
    {
        var partyStore = new RecordingPartyStore
        {
            ExistingParty = new PartySnapshot(
                50,
                1,
                "C050",
                PartyType.Customer,
                "Customer",
                "عميل",
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                null,
                BitConverter.GetBytes(50L))
        };
        var service = new PartyMasterService(
            partyStore,
            new LookupAccountStore());

        var result = await service.DeactivateAsync(
            Actor(PermissionKeys.PartiesDeactivate),
            50,
            BitConverter.GetBytes(99L),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.ConcurrencyConflict, result.Status);
        Assert.Equal(0, partyStore.SetActiveCalls);
    }

    private static PartyActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("857de2d6-6de2-49ca-8772-28af8aa7a4a1"),
            new DateTime(2026, 12, 6, 14, 0, 0, DateTimeKind.Utc));

    private static CreatePartyCommand NewParty(
        long? receivableAccountId,
        long? payableAccountId,
        PartyType partyType = PartyType.Customer) =>
        new(
            "P001",
            partyType,
            "Party",
            "طرف",
            null,
            null,
            null,
            null,
            null,
            receivableAccountId,
            payableAccountId,
            null);

    private static AccountSnapshot Account(
        long id,
        bool isControl,
        ControlAccountType controlType,
        PartyRoleRequirement partyRole) =>
        new(
            id,
            1,
            id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"Account {id}",
            null,
            null,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            true,
            isControl,
            partyRole,
            false,
            false,
            isControl,
            controlType,
            BitConverter.GetBytes(id));

    private sealed class LookupAccountStore(params AccountSnapshot[] accounts) : IAccountStore
    {
        private readonly Dictionary<long, AccountSnapshot> _accounts =
            accounts.ToDictionary(account => account.Id);

        public Task<AccountSnapshot?> GetAsync(
            long companyId,
            long accountId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<AccountSnapshot?>(
                _accounts.TryGetValue(accountId, out var account) && account.CompanyId == companyId
                    ? account
                    : null);
        }

        public Task<PagedResult<AccountSnapshot>> SearchAsync(
            long companyId,
            AccountSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AccountSnapshot>> ListAllAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            AccountMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> UpdateAsync(
            long companyId,
            long accountId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            AccountMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountStoreWriteResult> SetActiveAsync(
            long companyId,
            long accountId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingPartyStore : IPartyStore
    {
        public int CreateCalls { get; private set; }

        public int SetActiveCalls { get; private set; }

        public PartySnapshot? ExistingParty { get; init; }

        public Task<PagedResult<PartySnapshot>> SearchAsync(
            long companyId,
            PartySearchCriteria criteria,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<PartySnapshot>([], criteria.Page, criteria.PageSize, 0));

        public Task<PartySnapshot?> GetAsync(
            long companyId,
            long partyId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                ExistingParty is { } party &&
                party.CompanyId == companyId &&
                party.Id == partyId
                    ? party
                    : null);

        public Task<PartyStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            PartyMutation mutation,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            var party = new PartySnapshot(
                100,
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
                true,
                mutation.Notes,
                BitConverter.GetBytes(100L));
            return Task.FromResult(new PartyStoreWriteResult(
                PartyStoreWriteStatus.Success,
                party));
        }

        public Task<PartyStoreWriteResult> UpdateAsync(
            long companyId,
            long partyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            PartyMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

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
            SetActiveCalls++;
            throw new NotSupportedException();
        }
    }
}
