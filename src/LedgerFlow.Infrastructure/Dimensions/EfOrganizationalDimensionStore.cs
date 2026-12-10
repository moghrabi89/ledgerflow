using System.Text.Json;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.Localization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Dimensions;

public sealed class EfOrganizationalDimensionStore(string? connectionString)
    : IOrganizationalDimensionStore
{
    private readonly string? _connectionString = connectionString;

    public Task<OrganizationalDimensionPage> SearchAsync(
        long companyId,
        OrganizationalDimensionSearchCriteria criteria,
        CancellationToken cancellationToken) =>
        criteria.DimensionType switch
        {
            OrganizationalDimensionType.CostCenter => SearchAsync<CostCenter>(companyId, criteria, cancellationToken),
            OrganizationalDimensionType.Department => SearchAsync<Department>(companyId, criteria, cancellationToken),
            OrganizationalDimensionType.Branch => SearchAsync<Branch>(companyId, criteria, cancellationToken),
            OrganizationalDimensionType.Project => SearchAsync<ProjectDimension>(companyId, criteria, cancellationToken),
            OrganizationalDimensionType.ProfitCenter => SearchAsync<ProfitCenter>(companyId, criteria, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(criteria))
        };

    public Task<OrganizationalDimensionSnapshot?> GetAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        long dimensionId,
        CancellationToken cancellationToken) =>
        dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => GetAsync<CostCenter>(companyId, dimensionType, dimensionId, cancellationToken),
            OrganizationalDimensionType.Department => GetAsync<Department>(companyId, dimensionType, dimensionId, cancellationToken),
            OrganizationalDimensionType.Branch => GetAsync<Branch>(companyId, dimensionType, dimensionId, cancellationToken),
            OrganizationalDimensionType.Project => GetAsync<ProjectDimension>(companyId, dimensionType, dimensionId, cancellationToken),
            OrganizationalDimensionType.ProfitCenter => GetAsync<ProfitCenter>(companyId, dimensionType, dimensionId, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(dimensionType))
        };

    public Task<DimensionStoreWriteResult> CreateAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        CancellationToken cancellationToken) =>
        dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => CreateAsync<CostCenter>(companyId, userId, correlationId, occurredAtUtc, dimensionType, mutation, cancellationToken),
            OrganizationalDimensionType.Department => CreateAsync<Department>(companyId, userId, correlationId, occurredAtUtc, dimensionType, mutation, cancellationToken),
            OrganizationalDimensionType.Branch => CreateAsync<Branch>(companyId, userId, correlationId, occurredAtUtc, dimensionType, mutation, cancellationToken),
            OrganizationalDimensionType.Project => CreateAsync<ProjectDimension>(companyId, userId, correlationId, occurredAtUtc, dimensionType, mutation, cancellationToken),
            OrganizationalDimensionType.ProfitCenter => CreateAsync<ProfitCenter>(companyId, userId, correlationId, occurredAtUtc, dimensionType, mutation, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(dimensionType))
        };

    public Task<DimensionStoreWriteResult> UpdateAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        OrganizationalDimensionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => UpdateAsync<CostCenter>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, mutation, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Department => UpdateAsync<Department>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, mutation, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Branch => UpdateAsync<Branch>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, mutation, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Project => UpdateAsync<ProjectDimension>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, mutation, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.ProfitCenter => UpdateAsync<ProfitCenter>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, mutation, expectedRowVersion, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(dimensionType))
        };

    public Task<DimensionStoreWriteResult> SetActiveAsync(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType dimensionType,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => SetActiveAsync<CostCenter>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, isActive, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Department => SetActiveAsync<Department>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, isActive, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Branch => SetActiveAsync<Branch>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, isActive, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.Project => SetActiveAsync<ProjectDimension>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, isActive, expectedRowVersion, cancellationToken),
            OrganizationalDimensionType.ProfitCenter => SetActiveAsync<ProfitCenter>(companyId, dimensionId, userId, correlationId, occurredAtUtc, dimensionType, isActive, expectedRowVersion, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(dimensionType))
        };

    public async Task<DimensionPolicyPage> SearchPoliciesAsync(
        long companyId,
        DimensionPolicySearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var query = context.DimensionPolicies.AsNoTracking().Where(x => x.CompanyId == companyId);
        if (criteria.DimensionType is { } type)
        {
            query = query.Where(x => x.DimensionType == (byte)type);
        }

        if (criteria.ActiveOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        if (criteria.EffectiveOn is { } effectiveOn)
        {
            query = query.Where(x =>
                x.EffectiveFrom <= effectiveOn &&
                (x.EffectiveTo == null || x.EffectiveTo >= effectiveOn));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(x => x.DimensionType)
            .ThenBy(x => x.TargetType)
            .ThenBy(x => x.AccountId)
            .ThenBy(x => x.DocumentType)
            .ThenBy(x => x.EffectiveFrom)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToArrayAsync(cancellationToken);
        return new DimensionPolicyPage(items.Select(ToSnapshot).ToArray(), criteria.Page, criteria.PageSize, total);
    }

    public async Task<IReadOnlyList<DimensionPolicySnapshot>> ListEffectivePoliciesAsync(
        long companyId,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var items = await context.DimensionPolicies
            .AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId &&
                x.IsActive &&
                x.EffectiveFrom <= effectiveDate &&
                (x.EffectiveTo == null || x.EffectiveTo >= effectiveDate))
            .ToArrayAsync(cancellationToken);
        return items.Select(ToSnapshot).ToArray();
    }

    public async Task<DimensionPolicyStoreWriteResult> CreatePolicyAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var entity = NewPolicy(companyId, userId, occurredAtUtc, mutation);
        context.DimensionPolicies.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new(DimensionStoreWriteStatus.Duplicate, null);
        }
        catch (DbUpdateException)
        {
            return new(DimensionStoreWriteStatus.IntegrityConflict, null);
        }

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "DIMENSION_POLICY_CREATED",
            "DimensionPolicy",
            entity.Id,
            null,
            PolicyState(entity)));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(DimensionStoreWriteStatus.Success, ToSnapshot(entity));
    }

    public async Task<DimensionPolicyStoreWriteResult> UpdatePolicyAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DimensionPolicyMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.DimensionPolicies.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == policyId, cancellationToken);
        if (entity is null)
        {
            return new(DimensionStoreWriteStatus.NotFound, null);
        }

        var before = PolicyState(entity);
        context.Entry(entity).Property(x => x.RowVersion).OriginalValue = expectedRowVersion;
        Apply(entity, mutation);
        entity.UpdatedByUserId = userId;
        entity.UpdatedAtUtc = occurredAtUtc;
        context.AuditEvents.Add(NewAudit(companyId, userId, correlationId, occurredAtUtc, "DIMENSION_POLICY_CHANGED", "DimensionPolicy", entity.Id, before, PolicyState(entity)));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(DimensionStoreWriteStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new(DimensionStoreWriteStatus.Duplicate, null);
        }
        catch (DbUpdateException)
        {
            return new(DimensionStoreWriteStatus.IntegrityConflict, null);
        }

        return new(DimensionStoreWriteStatus.Success, ToSnapshot(entity));
    }

    public async Task<DimensionPolicyStoreWriteResult> SetPolicyActiveAsync(
        long companyId,
        long policyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.DimensionPolicies.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == policyId, cancellationToken);
        if (entity is null)
        {
            return new(DimensionStoreWriteStatus.NotFound, null);
        }

        if (entity.IsActive == isActive)
        {
            return new(DimensionStoreWriteStatus.Success, ToSnapshot(entity));
        }

        var before = PolicyState(entity);
        context.Entry(entity).Property(x => x.RowVersion).OriginalValue = expectedRowVersion;
        entity.IsActive = isActive;
        entity.UpdatedByUserId = userId;
        entity.UpdatedAtUtc = occurredAtUtc;
        context.AuditEvents.Add(NewAudit(
            companyId, userId, correlationId, occurredAtUtc,
            isActive ? "DIMENSION_POLICY_REACTIVATED" : "DIMENSION_POLICY_DEACTIVATED",
            "DimensionPolicy", entity.Id, before, PolicyState(entity)));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(DimensionStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new(DimensionStoreWriteStatus.Success, ToSnapshot(entity));
    }

    private async Task<OrganizationalDimensionPage> SearchAsync<TEntity>(
        long companyId,
        OrganizationalDimensionSearchCriteria criteria,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity
    {
        await using var context = CreateContext();
        var query = context.Set<TEntity>().AsNoTracking().Where(x => x.CompanyId == companyId);
        if (!string.IsNullOrWhiteSpace(criteria.Search))
        {
            var search = ArabicSearchNormalizer.NormalizeOptional(criteria.Search)!;
            if (ArabicSearchNormalizer.ContainsArabic(search))
            {
                query = query.Where(x =>
                    x.Code.Contains(search) ||
                    EF.Functions.Collate(
                        x.NameEn,
                        DatabaseTextSemantics.SearchTextCollation).Contains(search) ||
                    (x.NameAr != null &&
                     EF.Functions.Collate(
                        x.NameAr!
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
                query = query.Where(x =>
                    x.Code.Contains(search) ||
                    x.NameEn.Contains(search) ||
                    (x.NameAr != null && x.NameAr.Contains(search)));
            }
        }

        if (criteria.ActiveOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        if (criteria.EffectiveOn is { } effectiveOn)
        {
            query = query.Where(x =>
                x.EffectiveFrom <= effectiveOn &&
                (x.EffectiveTo == null || x.EffectiveTo >= effectiveOn));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(x => x.Code)
            .ThenBy(x => x.Id)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ToArrayAsync(cancellationToken);
        return new(items.Select(x => ToSnapshot(criteria.DimensionType, x)).ToArray(), criteria.Page, criteria.PageSize, total);
    }

    private async Task<OrganizationalDimensionSnapshot?> GetAsync<TEntity>(
        long companyId,
        OrganizationalDimensionType type,
        long dimensionId,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity
    {
        await using var context = CreateContext();
        var entity = await context.Set<TEntity>().AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == dimensionId, cancellationToken);
        return entity is null ? null : ToSnapshot(type, entity);
    }

    private async Task<DimensionStoreWriteResult> CreateAsync<TEntity>(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType type,
        OrganizationalDimensionMutation mutation,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity, new()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var entity = new TEntity
        {
            CompanyId = companyId,
            Code = mutation.Code,
            NameEn = mutation.NameEn,
            NameAr = mutation.NameAr,
            EffectiveFrom = mutation.EffectiveFrom,
            EffectiveTo = mutation.EffectiveTo,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.Set<TEntity>().Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new(DimensionStoreWriteStatus.Duplicate, null);
        }

        context.AuditEvents.Add(NewAudit(
            companyId,
            userId,
            correlationId,
            occurredAtUtc,
            "DIMENSION_CREATED",
            type.ToString(),
            entity.Id,
            null,
            MasterState(entity)));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(DimensionStoreWriteStatus.Success, ToSnapshot(type, entity));
    }

    private async Task<DimensionStoreWriteResult> UpdateAsync<TEntity>(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType type,
        OrganizationalDimensionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity
    {
        await using var context = CreateContext();
        var entity = await context.Set<TEntity>().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == dimensionId, cancellationToken);
        if (entity is null)
        {
            return new(DimensionStoreWriteStatus.NotFound, null);
        }

        var before = MasterState(entity);
        context.Entry(entity).Property(x => x.RowVersion).OriginalValue = expectedRowVersion;
        entity.Code = mutation.Code;
        entity.NameEn = mutation.NameEn;
        entity.NameAr = mutation.NameAr;
        entity.EffectiveFrom = mutation.EffectiveFrom;
        entity.EffectiveTo = mutation.EffectiveTo;
        entity.UpdatedByUserId = userId;
        entity.UpdatedAtUtc = occurredAtUtc;
        context.AuditEvents.Add(NewAudit(companyId, userId, correlationId, occurredAtUtc, "DIMENSION_CHANGED", type.ToString(), entity.Id, before, MasterState(entity)));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(DimensionStoreWriteStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new(DimensionStoreWriteStatus.Duplicate, null);
        }

        return new(DimensionStoreWriteStatus.Success, ToSnapshot(type, entity));
    }

    private async Task<DimensionStoreWriteResult> SetActiveAsync<TEntity>(
        long companyId,
        long dimensionId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        OrganizationalDimensionType type,
        bool isActive,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
        where TEntity : class, IOrganizationalDimensionEntity
    {
        await using var context = CreateContext();
        var entity = await context.Set<TEntity>().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == dimensionId, cancellationToken);
        if (entity is null)
        {
            return new(DimensionStoreWriteStatus.NotFound, null);
        }

        if (entity.IsActive == isActive)
        {
            return new(DimensionStoreWriteStatus.Success, ToSnapshot(type, entity));
        }

        var before = MasterState(entity);
        context.Entry(entity).Property(x => x.RowVersion).OriginalValue = expectedRowVersion;
        entity.IsActive = isActive;
        entity.UpdatedByUserId = userId;
        entity.UpdatedAtUtc = occurredAtUtc;
        context.AuditEvents.Add(NewAudit(
            companyId, userId, correlationId, occurredAtUtc,
            isActive ? "DIMENSION_REACTIVATED" : "DIMENSION_DEACTIVATED",
            type.ToString(), entity.Id, before, MasterState(entity)));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(DimensionStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new(DimensionStoreWriteStatus.Success, ToSnapshot(type, entity));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("The LedgerFlow database connection string is not configured for organizational dimension access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>().UseSqlServer(_connectionString).Options;
        return new LedgerFlowDbContext(options);
    }

    private static OrganizationalDimensionSnapshot ToSnapshot(
        OrganizationalDimensionType type,
        IOrganizationalDimensionEntity entity) =>
        new(
            entity.Id, entity.CompanyId, type, entity.Code, entity.NameEn, entity.NameAr,
            entity.EffectiveFrom, entity.EffectiveTo, entity.IsActive, entity.RowVersion.ToArray());

    private static DimensionPolicySnapshot ToSnapshot(DimensionPolicy entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            (DimensionPolicyTargetType)entity.TargetType,
            entity.AccountId,
            entity.DocumentType is { } documentType ? (FinancialDocumentType)documentType : null,
            (OrganizationalDimensionType)entity.DimensionType,
            (DimensionRequirement)entity.Requirement,
            entity.EffectiveFrom,
            entity.EffectiveTo,
            entity.IsActive,
            entity.RowVersion.ToArray());

    private static DimensionPolicy NewPolicy(long companyId, long userId, DateTime now, DimensionPolicyMutation mutation) =>
        new()
        {
            CompanyId = companyId,
            TargetType = (byte)mutation.TargetType,
            AccountId = mutation.AccountId,
            DocumentType = mutation.DocumentType is { } documentType ? (byte)documentType : null,
            DimensionType = (byte)mutation.DimensionType,
            Requirement = (byte)mutation.Requirement,
            EffectiveFrom = mutation.EffectiveFrom,
            EffectiveTo = mutation.EffectiveTo,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = now
        };

    private static void Apply(DimensionPolicy entity, DimensionPolicyMutation mutation)
    {
        entity.TargetType = (byte)mutation.TargetType;
        entity.AccountId = mutation.AccountId;
        entity.DocumentType = mutation.DocumentType is { } documentType ? (byte)documentType : null;
        entity.DimensionType = (byte)mutation.DimensionType;
        entity.Requirement = (byte)mutation.Requirement;
        entity.EffectiveFrom = mutation.EffectiveFrom;
        entity.EffectiveTo = mutation.EffectiveTo;
    }

    private static string MasterState(IOrganizationalDimensionEntity entity) =>
        JsonSerializer.Serialize(new { entity.Code, entity.NameEn, entity.NameAr, entity.EffectiveFrom, entity.EffectiveTo, entity.IsActive });

    private static string PolicyState(DimensionPolicy entity) =>
        JsonSerializer.Serialize(new { entity.TargetType, entity.AccountId, entity.DocumentType, entity.DimensionType, entity.Requirement, entity.EffectiveFrom, entity.EffectiveTo, entity.IsActive });

    private static AuditEvent NewAudit(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        string eventType,
        string entityType,
        long entityId,
        string? before,
        string after) =>
        new()
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = before,
            AfterJson = after
        };

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
