using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Audit;

public sealed record AuditViewerActor(
    long CompanyId,
    IReadOnlySet<string> Permissions);

public sealed record AuditEventSnapshot(
    long Id,
    long CompanyId,
    long? UserId,
    string EventType,
    string EntityType,
    long? EntityId,
    string? DocumentNo,
    DateTime OccurredAtUtc,
    string? ClientMachine,
    Guid CorrelationId,
    string? Reason,
    string? BeforeJson,
    string? AfterJson);

public sealed record AuditQueryCriteria(
    long? BeforeId,
    DateTime? FromUtc,
    DateTime? ToUtc,
    long? UserId,
    string? EventType,
    string? EntityType,
    long? EntityId,
    int PageSize);

public sealed record AuditQueryPage(
    IReadOnlyList<AuditEventSnapshot> Items,
    long? NextBeforeId);

public interface IAuditQueryStore
{
    Task<AuditQueryPage> QueryAsync(
        long companyId,
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken);
}

public enum AuditViewerStatus
{
    Success = 0,
    Forbidden = 1,
    ValidationFailed = 2
}

public sealed record AuditViewerResult(
    AuditViewerStatus Status,
    AuditQueryPage? Page,
    IReadOnlyList<string> Errors);

public sealed class AuditViewerService(IAuditQueryStore store)
{
    public async Task<AuditViewerResult> QueryAsync(
        AuditViewerActor actor,
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!actor.Permissions.Contains(PermissionKeys.AuditView))
        {
            return new(AuditViewerStatus.Forbidden, null, []);
        }

        var errors = Validate(criteria);
        if (errors.Count > 0)
        {
            return new(AuditViewerStatus.ValidationFailed, null, errors);
        }

        var normalized = criteria with
        {
            EventType = Normalize(criteria.EventType),
            EntityType = Normalize(criteria.EntityType)
        };

        var page = await store.QueryAsync(
            actor.CompanyId,
            normalized,
            cancellationToken);

        return new(
            AuditViewerStatus.Success,
            PrivacyAuditRedaction.Redact(page),
            []);
    }

    private static List<string> Validate(AuditQueryCriteria criteria)
    {
        var errors = new List<string>();

        if (criteria.PageSize is < 1 or > 200)
        {
            errors.Add("PageSize must be between 1 and 200.");
        }

        if (criteria.BeforeId is <= 0)
        {
            errors.Add("BeforeId must be positive when supplied.");
        }

        if (criteria.UserId is <= 0)
        {
            errors.Add("UserId must be positive when supplied.");
        }

        if (criteria.EntityId is <= 0)
        {
            errors.Add("EntityId must be positive when supplied.");
        }

        if (criteria.FromUtc is { Kind: not DateTimeKind.Utc })
        {
            errors.Add("FromUtc must be expressed in UTC.");
        }

        if (criteria.ToUtc is { Kind: not DateTimeKind.Utc })
        {
            errors.Add("ToUtc must be expressed in UTC.");
        }

        if (criteria.FromUtc is { } fromUtc &&
            criteria.ToUtc is { } toUtc &&
            fromUtc > toUtc)
        {
            errors.Add("FromUtc cannot be later than ToUtc.");
        }

        ValidateFilter(criteria.EventType, "EventType", errors);
        ValidateFilter(criteria.EntityType, "EntityType", errors);

        return errors;
    }

    private static void ValidateFilter(
        string? value,
        string fieldName,
        List<string> errors)
    {
        var normalized = Normalize(value);
        if (normalized is { Length: > 80 })
        {
            errors.Add($"{fieldName} cannot exceed 80 characters.");
        }
    }

    private static string? Normalize(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
