using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Workflow;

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
        var service = Service(partyStore, accountStore);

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
        var service = Service(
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
        var service = Service(partyStore, accountStore);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PartiesCreate),
            NewParty(10, 20, PartyType.Both),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Success, result.Status);
        Assert.Equal(1, partyStore.CreateCalls);
    }

    [Fact]
    public async Task SupplierCreationWithEffectivePolicyIsPersistedInactiveAndPendingApproval()
    {
        var partyStore = new RecordingPartyStore();
        var accountStore = new LookupAccountStore(
            Account(
                20,
                isControl: true,
                ControlAccountType.AccountsPayable,
                PartyRoleRequirement.SupplierOrBoth));
        var service = Service(
            partyStore,
            accountStore,
            new SupplierPolicyWorkflowStore());

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PartiesCreate),
            NewParty(null, 20, PartyType.Supplier),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Success, result.Status);
        Assert.NotNull(result.Party);
        Assert.False(result.Party!.IsActive);
        Assert.True(result.Party.IsPendingApproval);
        Assert.False(partyStore.LastMutation?.IsActive ?? true);
        Assert.True(partyStore.LastMutation?.IsPendingApproval);
    }

    [Theory]
    [InlineData(PartyType.Supplier)]
    [InlineData(PartyType.Both)]
    public async Task ConvertingCustomerToSupplierOrBothWithEffectivePolicyRequiresApproval(PartyType targetType)
    {
        var partyStore = new RecordingPartyStore
        {
            ExistingParty = new PartySnapshot(
                60,
                1,
                "C060",
                PartyType.Customer,
                "Customer Co",
                "شركة عميل",
                null,
                null,
                null,
                null,
                null,
                10,
                null,
                true,
                null,
                BitConverter.GetBytes(60L),
                false)
        };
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
        var service = Service(
            partyStore,
            accountStore,
            new SupplierPolicyWorkflowStore());

        var result = await service.UpdateAsync(
            Actor(PermissionKeys.PartiesEdit),
            60,
            new UpdatePartyCommand(
                "C060",
                targetType,
                "Customer Co",
                "شركة عميل",
                null,
                null,
                null,
                null,
                null,
                targetType == PartyType.Both ? 10 : null,
                20,
                "Converted to supplier",
                BitConverter.GetBytes(60L)),
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Success, result.Status);
        Assert.NotNull(result.Party);
        Assert.False(result.Party!.IsActive);
        Assert.True(result.Party.IsPendingApproval);
        Assert.False(partyStore.LastMutation?.IsActive ?? true);
        Assert.True(partyStore.LastMutation?.IsPendingApproval);
    }

    [Fact]
    public async Task PendingSupplierCanBeSubmittedThroughReusableWorkflow()
    {
        var partyStore = new RecordingPartyStore
        {
            ExistingParty = new PartySnapshot(
                50,
                1,
                "S050",
                PartyType.Supplier,
                "Supplier",
                "مورد",
                null,
                null,
                null,
                null,
                null,
                null,
                20,
                false,
                "Pending approval",
                BitConverter.GetBytes(50L),
                true)
        };
        var workflowStore = new SupplierPolicyWorkflowStore();
        var service = Service(
            partyStore,
            new LookupAccountStore(),
            workflowStore);

        var result = await service.SubmitForApprovalAsync(
            Actor(
                PermissionKeys.PartiesCreate,
                PermissionKeys.WorkflowSubmit),
            50,
            TestContext.Current.CancellationToken);

        Assert.Equal(PartyOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.Equal(WorkflowState.Submitted, result.Value!.State);
        Assert.Equal(PartyMasterService.SupplierCreationPolicyKey, result.Value.PolicyKey);
        Assert.Equal(PartyMasterService.SupplierSubjectType, result.Value.SubjectType);
        Assert.Equal(50, result.Value.SubjectId);
        Assert.Equal(10, result.Value.MakerUserId);
        Assert.Equal(1, workflowStore.SubmitCalls);
        Assert.NotNull(workflowStore.LastSubmission);
    }

    [Fact]
    public async Task ApplicationBoundaryEnforcesPartyPermissions()
    {
        var partyStore = new RecordingPartyStore();
        var service = Service(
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
        var service = Service(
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

    private static PartyMasterService Service(
        RecordingPartyStore partyStore,
        IAccountStore accountStore,
        IWorkflowStore? workflowStore = null)
    {
        workflowStore ??= new NoWorkflowPolicyStore();
        return new PartyMasterService(
            partyStore,
            accountStore,
            partyStore,
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore));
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

    private sealed class SupplierPolicyWorkflowStore : IWorkflowStore
    {
        public int SubmitCalls { get; private set; }
        public WorkflowSubmissionMutation? LastSubmission { get; private set; }

        private static readonly WorkflowPolicyDefinition Policy = new(
            PartyMasterService.SupplierCreationPolicyKey,
            PartyMasterService.SupplierSubjectType,
            true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(
                        1,
                        PermissionKeys.WorkflowApproveSupervisor)])
            ]);

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(
                string.Equals(
                    policyKey,
                    PartyMasterService.SupplierCreationPolicyKey,
                    StringComparison.Ordinal)
                    ? Policy
                    : null);

        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string policyKey, string subjectType, long subjectId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SubmitCalls++;
            LastSubmission = mutation;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                new WorkflowSnapshot(
                    800,
                    companyId,
                    mutation.PolicyKey,
                    mutation.SubjectType,
                    mutation.SubjectId,
                    WorkflowState.Submitted,
                    mutation.Amount,
                    mutation.MakerUserId,
                    mutation.PayloadVersion,
                    mutation.PayloadHash,
                    mutation.Steps[0].Sequence,
                    mutation.RequireMakerCheckerSeparation,
                    mutation.Steps,
                    BitConverter.GetBytes(800L))));
        }

        public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingPartyStore : IPartyStore, IPartyApprovalStore
    {
        public int CreateCalls { get; private set; }

        public int SetActiveCalls { get; private set; }

        public PartyMutation? LastMutation { get; private set; }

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
            LastMutation = mutation;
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
                mutation.IsActive,
                mutation.Notes,
                BitConverter.GetBytes(100L),
                mutation.IsPendingApproval);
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
            CancellationToken cancellationToken)
        {
            LastMutation = mutation;
            var party = new PartySnapshot(
                partyId,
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
                mutation.IsActive,
                mutation.Notes,
                BitConverter.GetBytes(partyId + 1),
                mutation.IsPendingApproval);
            return Task.FromResult(new PartyStoreWriteResult(
                PartyStoreWriteStatus.Success,
                party));
        }

        public Task<PartyStoreWriteResult> ActivateApprovedAsync(
            long companyId,
            long partyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            SetActiveCalls++;
            throw new NotSupportedException();
        }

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
