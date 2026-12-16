using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Domain.Dimensions;

public enum OrganizationalDimensionType : byte
{
    CostCenter = 1,
    Department = 2,
    Branch = 3,
    Project = 4,
    ProfitCenter = 5
}

public enum DimensionRequirement : byte
{
    Optional = 1,
    Required = 2
}

public enum DimensionPolicyTargetType : byte
{
    Account = 1,
    DocumentType = 2
}

public sealed record OrganizationalDimensionDefinition(
    OrganizationalDimensionType DimensionType,
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

public sealed record DimensionPolicyDefinition(
    DimensionPolicyTargetType TargetType,
    long? AccountId,
    FinancialDocumentType? DocumentType,
    OrganizationalDimensionType DimensionType,
    DimensionRequirement Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

public sealed record DimensionAssignment(
    long? CostCenterId,
    long? DepartmentId,
    long? BranchId,
    long? ProjectId,
    long? ProfitCenterId)
{
    public long? GetId(OrganizationalDimensionType dimensionType) =>
        dimensionType switch
        {
            OrganizationalDimensionType.CostCenter => CostCenterId,
            OrganizationalDimensionType.Department => DepartmentId,
            OrganizationalDimensionType.Branch => BranchId,
            OrganizationalDimensionType.Project => ProjectId,
            OrganizationalDimensionType.ProfitCenter => ProfitCenterId,
            _ => null
        };
}

public static class OrganizationalDimensionRules
{
    public static IReadOnlyList<string> Validate(OrganizationalDimensionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = new List<string>();

        if (!Enum.IsDefined(definition.DimensionType))
        {
            errors.Add("DimensionType is invalid.");
        }

        ValidateRequired(definition.Code, 50, "Code", errors);
        ValidateRequired(definition.NameEn, 200, "NameEn", errors);
        ValidateOptional(definition.NameAr, 200, "NameAr", errors);
        ValidateEffectiveWindow(definition.EffectiveFrom, definition.EffectiveTo, errors);

        return errors;
    }

    public static IReadOnlyList<string> Validate(DimensionPolicyDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = new List<string>();

        if (!Enum.IsDefined(definition.TargetType))
        {
            errors.Add("TargetType is invalid.");
        }

        if (!Enum.IsDefined(definition.DimensionType))
        {
            errors.Add("DimensionType is invalid.");
        }

        if (!Enum.IsDefined(definition.Requirement))
        {
            errors.Add("Requirement is invalid.");
        }

        switch (definition.TargetType)
        {
            case DimensionPolicyTargetType.Account:
                if (definition.AccountId is null or <= 0)
                {
                    errors.Add("An account policy must identify a positive AccountId.");
                }

                if (definition.DocumentType is not null)
                {
                    errors.Add("An account policy cannot also identify a DocumentType.");
                }

                break;

            case DimensionPolicyTargetType.DocumentType:
                if (definition.DocumentType is null)
                {
                    errors.Add("A document-type policy must identify a DocumentType.");
                }
                else if (!Enum.IsDefined(definition.DocumentType.Value))
                {
                    errors.Add("DocumentType is invalid.");
                }

                if (definition.AccountId is not null)
                {
                    errors.Add("A document-type policy cannot also identify an AccountId.");
                }

                break;
        }

        ValidateEffectiveWindow(definition.EffectiveFrom, definition.EffectiveTo, errors);
        return errors;
    }

    public static bool IsAssignableOn(
        OrganizationalDimensionDefinition definition,
        DateOnly effectiveDate)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return definition.IsActive &&
               effectiveDate >= definition.EffectiveFrom &&
               (definition.EffectiveTo is null || effectiveDate <= definition.EffectiveTo.Value);
    }

    public static DimensionRequirement ResolveRequirement(
        OrganizationalDimensionType dimensionType,
        long accountId,
        FinancialDocumentType documentType,
        DateOnly effectiveDate,
        IReadOnlyCollection<DimensionPolicyDefinition> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);

        if (!Enum.IsDefined(dimensionType))
        {
            throw new ArgumentOutOfRangeException(nameof(dimensionType));
        }

        ValidateAssignmentContext(accountId, documentType);

        foreach (var policy in policies)
        {
            if (!policy.IsActive ||
                policy.DimensionType != dimensionType ||
                effectiveDate < policy.EffectiveFrom ||
                policy.EffectiveTo is { } effectiveTo && effectiveDate > effectiveTo)
            {
                continue;
            }

            var targetMatches = policy.TargetType switch
            {
                DimensionPolicyTargetType.Account => policy.AccountId == accountId,
                DimensionPolicyTargetType.DocumentType => policy.DocumentType == documentType,
                _ => false
            };

            if (targetMatches && policy.Requirement == DimensionRequirement.Required)
            {
                return DimensionRequirement.Required;
            }
        }

        return DimensionRequirement.Optional;
    }

    public static IReadOnlyList<string> ValidateAssignment(
        long accountId,
        FinancialDocumentType documentType,
        DateOnly effectiveDate,
        DimensionAssignment assignment,
        IReadOnlyCollection<DimensionPolicyDefinition> policies)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(policies);
        ValidateAssignmentContext(accountId, documentType);

        var errors = new List<string>();

        foreach (var dimensionType in Enum.GetValues<OrganizationalDimensionType>())
        {
            var assignedId = assignment.GetId(dimensionType);
            if (assignedId is <= 0)
            {
                errors.Add($"{dimensionType} assignment must reference a positive identifier.");
                continue;
            }

            if (assignedId is null &&
                ResolveRequirement(
                    dimensionType,
                    accountId,
                    documentType,
                    effectiveDate,
                    policies) == DimensionRequirement.Required)
            {
                errors.Add($"{dimensionType} is required for the selected account/document context.");
            }
        }

        return errors;
    }

    private static void ValidateAssignmentContext(
        long accountId,
        FinancialDocumentType documentType)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(accountId);

        if (!Enum.IsDefined(documentType))
        {
            throw new ArgumentOutOfRangeException(nameof(documentType));
        }
    }

    private static void ValidateEffectiveWindow(
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        List<string> errors)
    {
        if (effectiveTo is not null && effectiveTo.Value < effectiveFrom)
        {
            errors.Add("EffectiveTo must be on or after EffectiveFrom.");
        }
    }

    private static void ValidateRequired(
        string? value,
        int maxLength,
        string fieldName,
        List<string> errors)
    {
        var length = value?.Trim().Length ?? 0;
        if (length is < 1 || length > maxLength)
        {
            errors.Add($"{fieldName} is required and must not exceed {maxLength} characters.");
        }
    }

    private static void ValidateOptional(
        string? value,
        int maxLength,
        string fieldName,
        List<string> errors)
    {
        if (value?.Trim().Length > maxLength)
        {
            errors.Add($"{fieldName} must not exceed {maxLength} characters.");
        }
    }
}
