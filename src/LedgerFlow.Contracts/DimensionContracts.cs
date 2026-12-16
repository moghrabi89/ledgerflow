namespace LedgerFlow.Contracts;

public sealed record OrganizationalDimensionResponse(
    long Id,
    string DimensionType,
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive,
    string RowVersion);

public sealed record PagedOrganizationalDimensionResponse(
    IReadOnlyList<OrganizationalDimensionResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreateOrganizationalDimensionRequest(
    string DimensionType,
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record UpdateOrganizationalDimensionRequest(
    string DimensionType,
    string Code,
    string NameEn,
    string? NameAr,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string RowVersion);

public sealed record OrganizationalDimensionStateChangeRequest(
    string RowVersion);

public sealed record DimensionPolicyResponse(
    long Id,
    string TargetType,
    long? AccountId,
    string? DocumentType,
    string DimensionType,
    string Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive,
    string RowVersion);

public sealed record PagedDimensionPolicyResponse(
    IReadOnlyList<DimensionPolicyResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreateDimensionPolicyRequest(
    string TargetType,
    long? AccountId,
    string? DocumentType,
    string DimensionType,
    string Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record UpdateDimensionPolicyRequest(
    string TargetType,
    long? AccountId,
    string? DocumentType,
    string DimensionType,
    string Requirement,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string RowVersion);

public sealed record DimensionPolicyStateChangeRequest(
    string RowVersion);

public sealed record DimensionAssignmentRequest(
    long? CostCenterId,
    long? DepartmentId,
    long? BranchId,
    long? ProjectId,
    long? ProfitCenterId);

public sealed record DimensionAssignmentResponse(
    long? CostCenterId,
    long? DepartmentId,
    long? BranchId,
    long? ProjectId,
    long? ProfitCenterId);

public sealed record DimensionAssignmentValidationRequest(
    long AccountId,
    string DocumentType,
    DateOnly EffectiveDate,
    DimensionAssignmentRequest Assignment);

public sealed record DimensionAssignmentValidationResponse(
    bool IsValid,
    IReadOnlyList<string> Errors);
