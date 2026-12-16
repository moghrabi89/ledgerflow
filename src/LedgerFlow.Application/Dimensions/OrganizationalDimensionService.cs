using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Localization;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Application.Dimensions;

public sealed record DimensionActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record OrganizationalDimensionSnapshot(
    long Id,
    long CompanyId,
    OrganizationalDimensionType DimensionType,
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive,
    byte[] RowVersion);

public sealed record OrganizationalDimensionSearchCriteria(
    OrganizationalDimensionType DimensionType,
    string? Search,
    bool ActiveOnly,
    DateOnly? EffectiveOn,
    int Page,
    int PageSize);

public sealed record OrganizationalDimensionPage(
    IReadOnlyList<OrganizationalDimensionSnapshot> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record OrganizationalDimensionMutation(
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record DimensionPolicySnapshot(
    long Id,
    long CompanyId,
    DimensionPolicyTargetType TargetType,
    long? AccountId,
    FinancialDocumentType? DocumentType,
    OrganizationalDimensionType DimensionType,
    DimensionRequirement Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive,
    byte[] RowVersion);

public sealed record DimensionPolicySearchCriteria(
    OrganizationalDimensionType? DimensionType,
    bool ActiveOnly,
    DateOnly? EffectiveOn,
    int Page,
    int PageSize);

public sealed record DimensionPolicyPage(
    IReadOnlyList<DimensionPolicySnapshot> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record DimensionPolicyMutation(
    DimensionPolicyTargetType TargetType,
    long? AccountId,
    FinancialDocumentType? DocumentType,
    OrganizationalDimensionType DimensionType,
    DimensionRequirement Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public enum DimensionStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    Duplicate = 2,
    ConcurrencyConflict = 3,
    IntegrityConflict = 4
}

public sealed record DimensionStoreWriteResult(
    DimensionStoreWriteStatus Status,
    OrganizationalDimensionSnapshot? Dimension);

public sealed record DimensionPolicyStoreWriteResult(
    DimensionStoreWriteStatus Status,
    DimensionPolicySnapshot? Policy);

public interface IOrganizationalDimensionStore
{
    Task<OrganizationalDimensionPage> SearchAsync(
        long companyId,
        OrganizationalDimensionSearchCriteria criteria,
        CancellationToken cancellationToken);

    Task<OrganizationalDimensionSnapshot?> GetAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        CancellationToken cancellationToken);

    Task<DimensionStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        CancellationToken cancellationToken);

    Task<DimensionStoreWriteResult> UpdateAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<DimensionStoreWriteResult> SetActiveAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<DimensionPolicyPage> SearchPoliciesAsync(
        long companyId,
        DimensionPolicySearchCriteria criteria,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DimensionPolicySnapshot>> ListEffectivePoliciesAsync(
        long companyId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken);

    Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        CancellationToken cancellationToken);

    Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum DimensionOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record DimensionReadResult<T>(
    DimensionOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed record DimensionWriteResult<T>(
    DimensionOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed class OrganizationalDimensionService(
    IOrganizationalDimensionStore store,
    IAccountStore accountStore)
{
    public async Task<DimensionReadResult<OrganizationalDimensionPage>> SearchAsync(
        DimensionActor actor,
        OrganizationalDimensionSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!HasPermission(actor, PermissionKeys.DimensionsView))
        {
            return Forbidden<OrganizationalDimensionPage>();
        }

        var errors = ValidateSearch(criteria.Page, criteria.PageSize, criteria.Search);
        if (errors.Count > 0 || !Enum.IsDefined(criteria.DimensionType))
        {
            if (!Enum.IsDefined(criteria.DimensionType))
            {
                errors.Add("DimensionType is invalid.");
            }

            return Invalid<OrganizationalDimensionPage>(errors);
        }

        var normalized = criteria with { Search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search) };
        return Success(await store.SearchAsync(actor.CompanyId, normalized, cancellationToken));
    }

    public async Task<DimensionReadResult<OrganizationalDimensionSnapshot>> GetAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.DimensionsView))
        {
            return Forbidden<OrganizationalDimensionSnapshot>();
        }

        var item = await store.GetAsync(actor.CompanyId, dimensionType, dimensionId, cancellationToken);
        return item is null
            ? new DimensionReadResult<OrganizationalDimensionSnapshot>(DimensionOperationStatus.NotFound, null, [])
            : Success(item);
    }

    public async Task<DimensionWriteResult<OrganizationalDimensionSnapshot>> CreateAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(mutation);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<OrganizationalDimensionSnapshot>();
        }

        var definition = Definition(dimensionType, mutation, true);
        var errors = OrganizationalDimensionRules.Validate(definition);
        if (errors.Count > 0)
        {
            return InvalidWrite<OrganizationalDimensionSnapshot>(errors);
        }

        var result = await store.CreateAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            dimensionType,
            Normalize(mutation),
            cancellationToken);
        return Map(result);
    }

    public async Task<DimensionWriteResult<OrganizationalDimensionSnapshot>> UpdateAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        OrganizationalDimensionMutation mutation,
        byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(rowVersion);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<OrganizationalDimensionSnapshot>();
        }

        if (rowVersion.Length != 8)
        {
            return InvalidWrite<OrganizationalDimensionSnapshot>(
                ["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var definition = Definition(dimensionType, mutation, true);
        var errors = OrganizationalDimensionRules.Validate(definition);
        if (errors.Count > 0)
        {
            return InvalidWrite<OrganizationalDimensionSnapshot>(errors);
        }

        var result = await store.UpdateAsync(
            actor.CompanyId,
            dimensionId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            dimensionType,
            Normalize(mutation),
            rowVersion,
            cancellationToken);
        return Map(result);
    }

    public Task<DimensionWriteResult<OrganizationalDimensionSnapshot>> DeactivateAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        byte[] rowVersion,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, dimensionType, dimensionId, false, rowVersion, cancellationToken);

    public Task<DimensionWriteResult<OrganizationalDimensionSnapshot>> ReactivateAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        byte[] rowVersion,
        CancellationToken cancellationToken) =>
        SetActiveAsync(actor, dimensionType, dimensionId, true, rowVersion, cancellationToken);

    public async Task<DimensionReadResult<DimensionPolicyPage>> SearchPoliciesAsync(
        DimensionActor actor,
        DimensionPolicySearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!HasPermission(actor, PermissionKeys.DimensionsView))
        {
            return Forbidden<DimensionPolicyPage>();
        }

        var errors = ValidateSearch(criteria.Page, criteria.PageSize, null);
        if (criteria.DimensionType is { } dimensionType && !Enum.IsDefined(dimensionType))
        {
            errors.Add("DimensionType is invalid.");
        }

        return errors.Count > 0
            ? Invalid<DimensionPolicyPage>(errors)
            : Success(await store.SearchPoliciesAsync(actor.CompanyId, criteria, cancellationToken));
    }

    public async Task<DimensionWriteResult<DimensionPolicySnapshot>> CreatePolicyAsync(
        DimensionActor actor,
        DimensionPolicyMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(mutation);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<DimensionPolicySnapshot>();
        }

        var errors = await ValidatePolicyAsync(actor.CompanyId, mutation, cancellationToken);
        if (errors.Count > 0)
        {
            return InvalidWrite<DimensionPolicySnapshot>(errors);
        }

        return Map(await store.CreatePolicyAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            mutation,
            cancellationToken));
    }

    public async Task<DimensionWriteResult<DimensionPolicySnapshot>> UpdatePolicyAsync(
        DimensionActor actor,
        long policyId,
        DimensionPolicyMutation mutation,
        byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(rowVersion);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<DimensionPolicySnapshot>();
        }

        if (rowVersion.Length != 8)
        {
            return InvalidWrite<DimensionPolicySnapshot>(
                ["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var errors = await ValidatePolicyAsync(actor.CompanyId, mutation, cancellationToken);
        if (errors.Count > 0)
        {
            return InvalidWrite<DimensionPolicySnapshot>(errors);
        }

        return Map(await store.UpdatePolicyAsync(
            actor.CompanyId,
            policyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            mutation,
            rowVersion,
            cancellationToken));
    }

    public Task<DimensionWriteResult<DimensionPolicySnapshot>> DeactivatePolicyAsync(
        DimensionActor actor,
        long policyId,
        byte[] rowVersion,
        CancellationToken cancellationToken) =>
        SetPolicyActiveAsync(actor, policyId, false, rowVersion, cancellationToken);

    public Task<DimensionWriteResult<DimensionPolicySnapshot>> ReactivatePolicyAsync(
        DimensionActor actor,
        long policyId,
        byte[] rowVersion,
        CancellationToken cancellationToken) =>
        SetPolicyActiveAsync(actor, policyId, true, rowVersion, cancellationToken);

    public async Task<IReadOnlyList<string>> ValidateAssignmentAsync(
        long companyId,
        long accountId,
        FinancialDocumentType documentType,
        DateOnly effectiveDate,
        DimensionAssignment assignment,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        var policies = await store.ListEffectivePoliciesAsync(companyId, effectiveDate, cancellationToken);
        var definitions = policies.Select(ToDefinition).ToArray();
        var errors = OrganizationalDimensionRules
            .ValidateAssignment(accountId, documentType, effectiveDate, assignment, definitions)
            .ToList();

        foreach (var type in Enum.GetValues<OrganizationalDimensionType>())
        {
            var id = assignment.GetId(type);
            if (id is null or <= 0)
            {
                continue;
            }

            var item = await store.GetAsync(companyId, type, id.Value, cancellationToken);
            if (item is null)
            {
                errors.Add($"{type} does not exist in the authenticated company.");
                continue;
            }

            if (!OrganizationalDimensionRules.IsAssignableOn(
                    Definition(item.DimensionType, Mutation(item), item.IsActive),
                    effectiveDate))
            {
                errors.Add($"{type} is inactive or outside its effective date window.");
            }
        }

        return errors;
    }

    private async Task<List<string>> ValidatePolicyAsync(
        long companyId,
        DimensionPolicyMutation mutation,
        CancellationToken cancellationToken)
    {
        var definition = new DimensionPolicyDefinition(
            mutation.TargetType,
            mutation.AccountId,
            mutation.DocumentType,
            mutation.DimensionType,
            mutation.Requirement,
            mutation.EffectiveFrom,
            mutation.EffectiveTo,
            true);
        var errors = OrganizationalDimensionRules.Validate(definition).ToList();

        if (mutation.TargetType == DimensionPolicyTargetType.Account &&
            mutation.AccountId is { } accountId &&
            accountId > 0)
        {
            var account = await accountStore.GetAsync(companyId, accountId, cancellationToken);
            if (account is null)
            {
                errors.Add("AccountId does not reference an account in the authenticated company.");
            }
        }

        return errors;
    }

    private async Task<DimensionWriteResult<OrganizationalDimensionSnapshot>> SetActiveAsync(
        DimensionActor actor,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        bool isActive,
        byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(rowVersion);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<OrganizationalDimensionSnapshot>();
        }

        if (rowVersion.Length != 8)
        {
            return InvalidWrite<OrganizationalDimensionSnapshot>(
                ["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        return Map(await store.SetActiveAsync(
            actor.CompanyId,
            dimensionId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            dimensionType,
            isActive,
            rowVersion,
            cancellationToken));
    }

    private async Task<DimensionWriteResult<DimensionPolicySnapshot>> SetPolicyActiveAsync(
        DimensionActor actor,
        long policyId,
        bool isActive,
        byte[] rowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(rowVersion);

        if (!HasPermission(actor, PermissionKeys.DimensionsManage))
        {
            return ForbiddenWrite<DimensionPolicySnapshot>();
        }

        if (rowVersion.Length != 8)
        {
            return InvalidWrite<DimensionPolicySnapshot>(
                ["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        return Map(await store.SetPolicyActiveAsync(
            actor.CompanyId,
            policyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            isActive,
            rowVersion,
            cancellationToken));
    }

    private static List<string> ValidateSearch(int page, int pageSize, string? search)
    {
        var errors = new List<string>();
        if (page < 1)
        {
            errors.Add("Page must be at least 1.");
        }

        if (pageSize is < 1 or > 500)
        {
            errors.Add("PageSize must be between 1 and 500.");
        }

        if (search?.Trim().Length > 200)
        {
            errors.Add("Search must not exceed 200 characters.");
        }

        return errors;
    }

    private static OrganizationalDimensionDefinition Definition(
        OrganizationalDimensionType type,
        OrganizationalDimensionMutation mutation,
        bool active) =>
        new(type, mutation.Code, mutation.NameEn, mutation.NameAr, mutation.EffectiveFrom, mutation.EffectiveTo, active);

    private static OrganizationalDimensionMutation Mutation(OrganizationalDimensionSnapshot item) =>
        new(item.Code, item.NameEn, item.NameAr, item.EffectiveFrom, item.EffectiveTo);

    private static OrganizationalDimensionMutation Normalize(OrganizationalDimensionMutation mutation) =>
        mutation with
        {
            Code = mutation.Code.Trim(),
            NameEn = mutation.NameEn.Trim(),
            NameAr = NormalizeOptional(mutation.NameAr)
        };

    private static DimensionPolicyDefinition ToDefinition(DimensionPolicySnapshot policy) =>
        new(
            policy.TargetType,
            policy.AccountId,
            policy.DocumentType,
            policy.DimensionType,
            policy.Requirement,
            policy.EffectiveFrom,
            policy.EffectiveTo,
            policy.IsActive);

    private static bool HasPermission(DimensionActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static DimensionReadResult<T> Success<T>(T value) =>
        new(DimensionOperationStatus.Success, value, []);

    private static DimensionReadResult<T> Forbidden<T>() =>
        new(DimensionOperationStatus.Forbidden, default, []);

    private static DimensionReadResult<T> Invalid<T>(IReadOnlyList<string> errors) =>
        new(DimensionOperationStatus.ValidationFailed, default, errors);

    private static DimensionWriteResult<T> ForbiddenWrite<T>() =>
        new(DimensionOperationStatus.Forbidden, default, []);

    private static DimensionWriteResult<T> InvalidWrite<T>(IReadOnlyList<string> errors) =>
        new(DimensionOperationStatus.ValidationFailed, default, errors);

    private static DimensionWriteResult<OrganizationalDimensionSnapshot> Map(DimensionStoreWriteResult result) =>
        result.Status switch
        {
            DimensionStoreWriteStatus.Success when result.Dimension is not null =>
                new(DimensionOperationStatus.Success, result.Dimension, []),
            DimensionStoreWriteStatus.NotFound =>
                new(DimensionOperationStatus.NotFound, null, []),
            DimensionStoreWriteStatus.Duplicate =>
                new(DimensionOperationStatus.Conflict, null, ["Dimension code already exists in the authenticated company."]),
            DimensionStoreWriteStatus.ConcurrencyConflict =>
                new(DimensionOperationStatus.ConcurrencyConflict, null, []),
            DimensionStoreWriteStatus.IntegrityConflict =>
                new(DimensionOperationStatus.Conflict, null, ["Dimension operation violates company or historical integrity."]),
            _ => throw new InvalidOperationException("Unknown dimension store result.")
        };

    private static DimensionWriteResult<DimensionPolicySnapshot> Map(DimensionPolicyStoreWriteResult result) =>
        result.Status switch
        {
            DimensionStoreWriteStatus.Success when result.Policy is not null =>
                new(DimensionOperationStatus.Success, result.Policy, []),
            DimensionStoreWriteStatus.NotFound =>
                new(DimensionOperationStatus.NotFound, null, []),
            DimensionStoreWriteStatus.Duplicate =>
                new(DimensionOperationStatus.Conflict, null, ["An equivalent effective-dated dimension policy already exists."]),
            DimensionStoreWriteStatus.ConcurrencyConflict =>
                new(DimensionOperationStatus.ConcurrencyConflict, null, []),
            DimensionStoreWriteStatus.IntegrityConflict =>
                new(DimensionOperationStatus.Conflict, null, ["Dimension policy violates company or target integrity."]),
            _ => throw new InvalidOperationException("Unknown dimension policy store result.")
        };
}
