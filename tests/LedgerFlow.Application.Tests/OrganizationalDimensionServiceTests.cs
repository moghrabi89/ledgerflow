using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Application.Tests;

public sealed class OrganizationalDimensionServiceTests
{
    [Fact]
    public async Task SearchRequiresViewPermissionAndValidPaging()
    {
        var service = Service(out _, out _);

        var forbidden = await service.SearchAsync(
            Actor(),
            new(
                OrganizationalDimensionType.CostCenter,
                null,
                false,
                null,
                1,
                100),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Forbidden, forbidden.Status);

        var invalid = await service.SearchAsync(
            Actor(PermissionKeys.DimensionsView),
            new(
                OrganizationalDimensionType.CostCenter,
                null,
                false,
                null,
                0,
                1000),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.ValidationFailed, invalid.Status);
        Assert.NotEmpty(invalid.Errors);
    }

    [Fact]
    public async Task CreateNormalizesMasterDataAndRequiresManagePermission()
    {
        var service = Service(out var store, out _);
        var mutation = new OrganizationalDimensionMutation(
            " CC-01 ",
            " Operations ",
            " العمليات ",
            new DateOnly(2026, 1, 1),
            null);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.DimensionsManage),
            OrganizationalDimensionType.CostCenter,
            mutation,
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.Equal("CC-01", store.LastMutation?.Code);
        Assert.Equal("Operations", store.LastMutation?.NameEn);
        Assert.Equal("العمليات", store.LastMutation?.NameAr);
    }

    [Fact]
    public async Task AccountPolicyRejectsAccountFromAnotherCompany()
    {
        var service = Service(out _, out var accounts);

        accounts.Account = new AccountSnapshot(
            99,
            2,
            "5100",
            "Foreign",
            null,
            null,
            AccountClass.Expense,
            NormalBalance.Debit,
            true,
            true,
            false,
            PartyRoleRequirement.None,
            false,
            false,
            false,
            ControlAccountType.None,
            BitConverter.GetBytes(1L));

        var result = await service.CreatePolicyAsync(
            Actor(PermissionKeys.DimensionsManage),
            new(
                DimensionPolicyTargetType.Account,
                99,
                null,
                OrganizationalDimensionType.Department,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("authenticated company", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AssignmentEnforcesRequiredAndAssignableDimensions()
    {
        var service = Service(out var store, out _);

        store.Policies =
        [
            new DimensionPolicySnapshot(
                1,
                1,
                DimensionPolicyTargetType.Account,
                5100,
                null,
                OrganizationalDimensionType.CostCenter,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true,
                BitConverter.GetBytes(1L))
        ];

        var missing = await service.ValidateAssignmentAsync(
            1,
            5100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            new DimensionAssignment(null, null, null, null, null),
            TestContext.Current.CancellationToken);

        Assert.Contains(
            missing,
            error => error.Contains("CostCenter is required", StringComparison.Ordinal));

        store.Dimensions[(OrganizationalDimensionType.CostCenter, 10)] =
            new OrganizationalDimensionSnapshot(
                10,
                1,
                OrganizationalDimensionType.CostCenter,
                "CC-10",
                "Expired",
                null,
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 6, 30),
                true,
                BitConverter.GetBytes(2L));

        var expired = await service.ValidateAssignmentAsync(
            1,
            5100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            new DimensionAssignment(10, null, null, null, null),
            TestContext.Current.CancellationToken);

        Assert.Contains(
            expired,
            error => error.Contains("outside its effective date", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MasterLifecycleSupportsGetUpdateDeactivateAndReactivate()
    {
        var service = Service(out var store, out _);
        store.Dimensions[(OrganizationalDimensionType.Department, 5)] =
            new OrganizationalDimensionSnapshot(
                5,
                1,
                OrganizationalDimensionType.Department,
                "FIN",
                "Finance",
                "المالية",
                new DateOnly(2026, 1, 1),
                null,
                true,
                BitConverter.GetBytes(5L));

        var read = await service.GetAsync(
            Actor(PermissionKeys.DimensionsView),
            OrganizationalDimensionType.Department,
            5,
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, read.Status);
        Assert.Equal("FIN", read.Value?.Code);

        var updated = await service.UpdateAsync(
            Actor(PermissionKeys.DimensionsManage),
            OrganizationalDimensionType.Department,
            5,
            new OrganizationalDimensionMutation(
                "FIN",
                "Finance and Accounting",
                "المالية والمحاسبة",
                new DateOnly(2026, 1, 1),
                null),
            BitConverter.GetBytes(5L),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, updated.Status);
        Assert.Equal("Finance and Accounting", updated.Value?.NameEn);

        var deactivated = await service.DeactivateAsync(
            Actor(PermissionKeys.DimensionsManage),
            OrganizationalDimensionType.Department,
            5,
            updated.Value!.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, deactivated.Status);
        Assert.False(deactivated.Value!.IsActive);

        var reactivated = await service.ReactivateAsync(
            Actor(PermissionKeys.DimensionsManage),
            OrganizationalDimensionType.Department,
            5,
            deactivated.Value.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, reactivated.Status);
        Assert.True(reactivated.Value!.IsActive);
    }

    [Fact]
    public async Task PolicyLifecycleSupportsSearchUpdateAndStateChanges()
    {
        var service = Service(out var store, out _);
        store.Policies =
        [
            new DimensionPolicySnapshot(
                9,
                1,
                DimensionPolicyTargetType.DocumentType,
                null,
                FinancialDocumentType.ManualJournal,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Optional,
                new DateOnly(2026, 1, 1),
                null,
                true,
                BitConverter.GetBytes(9L))
        ];

        var search = await service.SearchPoliciesAsync(
            Actor(PermissionKeys.DimensionsView),
            new DimensionPolicySearchCriteria(
                OrganizationalDimensionType.Project,
                false,
                null,
                1,
                25),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, search.Status);
        Assert.Single(search.Value!.Items);

        var updated = await service.UpdatePolicyAsync(
            Actor(PermissionKeys.DimensionsManage),
            9,
            new DimensionPolicyMutation(
                DimensionPolicyTargetType.DocumentType,
                null,
                FinancialDocumentType.ManualJournal,
                OrganizationalDimensionType.Project,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null),
            BitConverter.GetBytes(9L),
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.Success, updated.Status);
        Assert.Equal(DimensionRequirement.Required, updated.Value?.Requirement);

        var deactivated = await service.DeactivatePolicyAsync(
            Actor(PermissionKeys.DimensionsManage),
            9,
            updated.Value!.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.False(deactivated.Value!.IsActive);

        var reactivated = await service.ReactivatePolicyAsync(
            Actor(PermissionKeys.DimensionsManage),
            9,
            deactivated.Value.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.True(reactivated.Value!.IsActive);
    }

    [Fact]
    public async Task ValidRequiredAssignmentPassesAndInvalidRowVersionIsRejected()
    {
        var service = Service(out var store, out _);
        store.Policies =
        [
            new DimensionPolicySnapshot(
                1,
                1,
                DimensionPolicyTargetType.Account,
                5100,
                null,
                OrganizationalDimensionType.CostCenter,
                DimensionRequirement.Required,
                new DateOnly(2026, 1, 1),
                null,
                true,
                BitConverter.GetBytes(1L))
        ];
        store.Dimensions[(OrganizationalDimensionType.CostCenter, 12)] =
            new OrganizationalDimensionSnapshot(
                12,
                1,
                OrganizationalDimensionType.CostCenter,
                "OPS",
                "Operations",
                null,
                new DateOnly(2026, 1, 1),
                null,
                true,
                BitConverter.GetBytes(12L));

        var assignmentErrors = await service.ValidateAssignmentAsync(
            1,
            5100,
            FinancialDocumentType.ManualJournal,
            new DateOnly(2026, 12, 8),
            new DimensionAssignment(12, null, null, null, null),
            TestContext.Current.CancellationToken);

        Assert.Empty(assignmentErrors);

        var invalidUpdate = await service.UpdateAsync(
            Actor(PermissionKeys.DimensionsManage),
            OrganizationalDimensionType.CostCenter,
            12,
            new OrganizationalDimensionMutation(
                "OPS",
                "Operations",
                null,
                new DateOnly(2026, 1, 1),
                null),
            [1, 2, 3],
            TestContext.Current.CancellationToken);

        Assert.Equal(DimensionOperationStatus.ValidationFailed, invalidUpdate.Status);
        Assert.Contains(
            invalidUpdate.Errors,
            error => error.Contains("RowVersion", StringComparison.Ordinal));
    }

    private static OrganizationalDimensionService Service(
        out RecordingDimensionStore store,
        out RecordingAccountStore accounts)
    {
        store = new RecordingDimensionStore();
        accounts = new RecordingAccountStore();
        return new OrganizationalDimensionService(store, accounts);
    }

    private static DimensionActor Actor(params string[] permissions) =>
        new(
            1,
            7,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("84A99359-9AC4-4B40-BD8C-A711CC88F541"),
            new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));

    private sealed class RecordingDimensionStore : IOrganizationalDimensionStore
    {
        public OrganizationalDimensionMutation? LastMutation { get; private set; }

        public Dictionary<(OrganizationalDimensionType Type, long Id), OrganizationalDimensionSnapshot> Dimensions { get; } = [];

        public IReadOnlyList<DimensionPolicySnapshot> Policies { get; set; } = [];

        public Task<OrganizationalDimensionPage> SearchAsync(
            long companyId,
            OrganizationalDimensionSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            Task.FromResult(new OrganizationalDimensionPage([], criteria.Page, criteria.PageSize, 0));

        public Task<OrganizationalDimensionSnapshot?> GetAsync(
            long companyId,
            OrganizationalDimensionType dimensionType,
            long dimensionId,
            CancellationToken cancellationToken)
        {
            Dimensions.TryGetValue((dimensionType, dimensionId), out var value);
            return Task.FromResult(
                value?.CompanyId == companyId ? value : null);
        }

        public Task<DimensionStoreWriteResult> CreateAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            CancellationToken cancellationToken)
        {
            LastMutation = mutation;
            return Task.FromResult(new DimensionStoreWriteResult(
                DimensionStoreWriteStatus.Success,
                new OrganizationalDimensionSnapshot(
                    1,
                    companyId,
                    dimensionType,
                    mutation.Code,
                    mutation.NameEn,
                    mutation.NameAr,
                    mutation.EffectiveFrom,
                    mutation.EffectiveTo,
                    true,
                    BitConverter.GetBytes(1L))));
        }

        public Task<DimensionStoreWriteResult> UpdateAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            OrganizationalDimensionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            LastMutation = mutation;
            if (!Dimensions.TryGetValue((dimensionType, dimensionId), out var current) ||
                current.CompanyId != companyId)
            {
                return Task.FromResult(
                    new DimensionStoreWriteResult(
                        DimensionStoreWriteStatus.NotFound,
                        null));
            }

            var updated = current with
            {
                Code = mutation.Code,
                NameEn = mutation.NameEn,
                NameAr = mutation.NameAr,
                EffectiveFrom = mutation.EffectiveFrom,
                EffectiveTo = mutation.EffectiveTo,
                RowVersion = BitConverter.GetBytes(
                    BitConverter.ToInt64(current.RowVersion) + 1)
            };
            Dimensions[(dimensionType, dimensionId)] = updated;
            return Task.FromResult(
                new DimensionStoreWriteResult(
                    DimensionStoreWriteStatus.Success,
                    updated));
        }

        public Task<DimensionStoreWriteResult> SetActiveAsync(
            long companyId,
            long dimensionId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            OrganizationalDimensionType dimensionType,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            if (!Dimensions.TryGetValue((dimensionType, dimensionId), out var current) ||
                current.CompanyId != companyId)
            {
                return Task.FromResult(
                    new DimensionStoreWriteResult(
                        DimensionStoreWriteStatus.NotFound,
                        null));
            }

            var updated = current with
            {
                IsActive = isActive,
                RowVersion = BitConverter.GetBytes(
                    BitConverter.ToInt64(current.RowVersion) + 1)
            };
            Dimensions[(dimensionType, dimensionId)] = updated;
            return Task.FromResult(
                new DimensionStoreWriteResult(
                    DimensionStoreWriteStatus.Success,
                    updated));
        }

        public Task<DimensionPolicyPage> SearchPoliciesAsync(
            long companyId,
            DimensionPolicySearchCriteria criteria,
            CancellationToken cancellationToken)
        {
            var items = Policies
                .Where(policy => policy.CompanyId == companyId)
                .Where(policy =>
                    criteria.DimensionType is null ||
                    policy.DimensionType == criteria.DimensionType)
                .Where(policy => !criteria.ActiveOnly || policy.IsActive)
                .ToArray();

            return Task.FromResult(
                new DimensionPolicyPage(
                    items,
                    criteria.Page,
                    criteria.PageSize,
                    items.Length));
        }

        public Task<IReadOnlyList<DimensionPolicySnapshot>> ListEffectivePoliciesAsync(
            long companyId,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(Policies);

        public Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            CancellationToken cancellationToken) =>
            Task.FromResult(new DimensionPolicyStoreWriteResult(
                DimensionStoreWriteStatus.Success,
                new DimensionPolicySnapshot(
                    1,
                    companyId,
                    mutation.TargetType,
                    mutation.AccountId,
                    mutation.DocumentType,
                    mutation.DimensionType,
                    mutation.Requirement,
                    mutation.EffectiveFrom,
                    mutation.EffectiveTo,
                    true,
                    BitConverter.GetBytes(1L))));

        public Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            DimensionPolicyMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            var current = Policies.SingleOrDefault(
                policy =>
                    policy.CompanyId == companyId &&
                    policy.Id == policyId);
            if (current is null)
            {
                return Task.FromResult(
                    new DimensionPolicyStoreWriteResult(
                        DimensionStoreWriteStatus.NotFound,
                        null));
            }

            var updated = current with
            {
                TargetType = mutation.TargetType,
                AccountId = mutation.AccountId,
                DocumentType = mutation.DocumentType,
                DimensionType = mutation.DimensionType,
                Requirement = mutation.Requirement,
                EffectiveFrom = mutation.EffectiveFrom,
                EffectiveTo = mutation.EffectiveTo,
                RowVersion = BitConverter.GetBytes(
                    BitConverter.ToInt64(current.RowVersion) + 1)
            };
            Policies = Policies
                .Select(policy => policy.Id == policyId ? updated : policy)
                .ToArray();

            return Task.FromResult(
                new DimensionPolicyStoreWriteResult(
                    DimensionStoreWriteStatus.Success,
                    updated));
        }

        public Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
            long companyId,
            long policyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool isActive,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            var current = Policies.SingleOrDefault(
                policy =>
                    policy.CompanyId == companyId &&
                    policy.Id == policyId);
            if (current is null)
            {
                return Task.FromResult(
                    new DimensionPolicyStoreWriteResult(
                        DimensionStoreWriteStatus.NotFound,
                        null));
            }

            var updated = current with
            {
                IsActive = isActive,
                RowVersion = BitConverter.GetBytes(
                    BitConverter.ToInt64(current.RowVersion) + 1)
            };
            Policies = Policies
                .Select(policy => policy.Id == policyId ? updated : policy)
                .ToArray();

            return Task.FromResult(
                new DimensionPolicyStoreWriteResult(
                    DimensionStoreWriteStatus.Success,
                    updated));
        }
    }

    private sealed class RecordingAccountStore : IAccountStore
    {
        public AccountSnapshot? Account { get; set; }

        public Task<AccountSnapshot?> GetAsync(
            long companyId,
            long accountId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                Account is not null &&
                Account.CompanyId == companyId &&
                Account.Id == accountId
                    ? Account
                    : null);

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
}
