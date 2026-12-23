namespace LedgerFlow.Domain.Entities;

public sealed class Company
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string? TaxRegistrationNo { get; set; }
    public string? NationalOrCompanyNo { get; set; }
    public string BaseCurrencyCode { get; set; } = "JOD";
    public byte CurrencyScale { get; set; } = 3;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public string? ActivityNumber { get; set; }
    public string? SellerCity { get; set; }
    public string? SellerPostalCode { get; set; }
    public string? SellerGovernorate { get; set; }
    public string? SellerCountryCode { get; set; }
    public int? JoFotaraTaxpayerRegime { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class CompanySettings
{
    public long CompanyId { get; set; }
    public byte DefaultFiscalStartMonth { get; set; }
    public byte DefaultFiscalStartDay { get; set; }
    public short RetentionYears { get; set; } = 5;
    public bool LegalHoldEnabled { get; set; }
    public bool AllowSoftClose { get; set; }
    public bool RequireReversalReason { get; set; }
    public string TimeZoneId { get; set; } = string.Empty;
    public string? ReportHeaderEn { get; set; }
    public string? ReportHeaderAr { get; set; }
    public string? ReportLogoAssetName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ApplicationRelease
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ApplicationVersion { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public byte[] BuildSha256 { get; set; } = [];
    public DateTime InstalledAtUtc { get; set; }
    public long? InstalledByUserId { get; set; }
    public string? Notes { get; set; }
}

public sealed class CommandExecution
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public Guid CommandId { get; set; }
    public string CommandType { get; set; } = string.Empty;
    public string TargetEntityType { get; set; } = string.Empty;
    public long? TargetEntityId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public byte Status { get; set; }
    public string? ResultPayloadJson { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class FiscalYear
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public byte Status { get; set; }
    public bool IsCurrent { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public long? ClosedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class AccountingPeriod
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public short PeriodNo { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public byte Status { get; set; }
    public DateTime? LockedAtUtc { get; set; }
    public long? LockedByUserId { get; set; }
    public string? LockReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Account
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public long? ParentAccountId { get; set; }
    public byte AccountClass { get; set; }
    public string NormalBalance { get; set; } = string.Empty;
    public bool IsPostingAccount { get; set; }
    public bool IsActive { get; set; } = true;
    public bool RequiresParty { get; set; }
    public byte PartyRoleRequirement { get; set; }
    public bool IsCashAccount { get; set; }
    public bool IsBankAccount { get; set; }
    public bool IsControlAccount { get; set; }
    public byte ControlAccountType { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Party
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PartyCode { get; set; } = string.Empty;
    public byte PartyType { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public string? TaxRegistrationNo { get; set; }
    public string? NationalOrCompanyNo { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public long? DefaultReceivableAccountId { get; set; }
    public long? DefaultPayableAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsPendingApproval { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public int? BuyerIdentifierScheme { get; set; }
    public string? BuyerIdentifierValue { get; set; }
    public string? BuyerCity { get; set; }
    public string? BuyerPostalCode { get; set; }
    public string? BuyerGovernorate { get; set; }
    public string? BuyerCountryCode { get; set; }
    public byte[] RowVersion { get; set; } = [];
}


public interface IOrganizationalDimensionEntity
{
    long Id { get; set; }
    long CompanyId { get; set; }
    string Code { get; set; }
    string NameEn { get; set; }
    string? NameAr { get; set; }
    DateOnly EffectiveFrom { get; set; }
    DateOnly? EffectiveTo { get; set; }
    bool IsActive { get; set; }
    long CreatedByUserId { get; set; }
    DateTime CreatedAtUtc { get; set; }
    long? UpdatedByUserId { get; set; }
    DateTime? UpdatedAtUtc { get; set; }
    byte[] RowVersion { get; set; }
}

public sealed class CostCenter : IOrganizationalDimensionEntity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Department : IOrganizationalDimensionEntity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Branch : IOrganizationalDimensionEntity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ProjectDimension : IOrganizationalDimensionEntity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ProfitCenter : IOrganizationalDimensionEntity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? NameAr { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class DimensionPolicy
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public byte TargetType { get; set; }
    public long? AccountId { get; set; }
    public byte? DocumentType { get; set; }
    public byte DimensionType { get; set; }
    public byte Requirement { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Voucher
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string VoucherType { get; set; } = string.Empty;
    public string? VoucherNo { get; set; }
    public DateOnly VoucherDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public long CashBankAccountId { get; set; }
    public long? PrimaryPartyId { get; set; }
    public string? CounterpartyName { get; set; }
    public string? ReferenceNo { get; set; }
    public byte PaymentMethod { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public byte Status { get; set; }
    public long? JournalEntryId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public long? PostedByUserId { get; set; }
    public DateTime? PostedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class VoucherLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long VoucherId { get; set; }
    public int LineNo { get; set; }
    public long AccountId { get; set; }
    public long? PartyId { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public string? ReferenceNo { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class JournalEntry
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string? JournalNo { get; set; }
    public byte JournalType { get; set; }
    public DateOnly DocumentDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public long FiscalYearId { get; set; }
    public long AccountingPeriodId { get; set; }
    public string? ReferenceNo { get; set; }
    public string? ExternalReference { get; set; }
    public string Description { get; set; } = string.Empty;
    public byte Status { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public long? PostedByUserId { get; set; }
    public DateTime? PostedAtUtc { get; set; }
    public long? ReversalOfJournalEntryId { get; set; }
    public string? ReversalReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class JournalEntryLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long JournalEntryId { get; set; }
    public int LineNo { get; set; }
    public long AccountId { get; set; }
    public long? PartyId { get; set; }
    public long? CostCenterId { get; set; }
    public long? DepartmentId { get; set; }
    public long? BranchId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProfitCenterId { get; set; }
    public long? SourceVoucherLineId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Description { get; set; }
    public string? ReferenceNo { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class DocumentSequence
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public byte DocumentType { get; set; }
    public string Prefix { get; set; } = string.Empty;
    public long NextValue { get; set; }
    public byte Padding { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SourceDocumentReference
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? VoucherId { get; set; }
    public long? JournalEntryId { get; set; }
    public string ExternalDocumentType { get; set; } = string.Empty;
    public string? ExternalDocumentNo { get; set; }
    public DateOnly? ExternalDocumentDate { get; set; }
    public string? SourceSystem { get; set; }
    public string? ExternalId { get; set; }
    public string? NationalEInvoiceId { get; set; }
    public byte[]? ExternalHash { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class ApplicationUser
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int FailedAccessCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public DateTime? LastLoginAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SecurityRole
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsSystemRole { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PermissionDefinition
{
    public long Id { get; set; }
    public string PermissionKey { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class UserRole
{
    public long UserId { get; set; }
    public long RoleId { get; set; }
}

public sealed class RolePermissionAssignment
{
    public long RoleId { get; set; }
    public long PermissionId { get; set; }
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? UserId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public long? EntityId { get; set; }
    public string? DocumentNo { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string? ClientMachine { get; set; }
    public Guid CorrelationId { get; set; }
    public string? Reason { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public byte[]? PayloadHash { get; set; }
}

public sealed class WorkflowPolicy
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PolicyKey { get; set; } = string.Empty;
    public string SubjectType { get; set; } = string.Empty;
    public bool RequireMakerCheckerSeparation { get; set; }
    public DateTime EffectiveFromUtc { get; set; }
    public DateTime? EffectiveToUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class WorkflowApprovalRoute
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WorkflowPolicyId { get; set; }
    public decimal MinimumAmountInclusive { get; set; }
    public decimal? MaximumAmountExclusive { get; set; }
}

public sealed class WorkflowApprovalRouteStep
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WorkflowApprovalRouteId { get; set; }
    public int Sequence { get; set; }
    public string RequiredPermission { get; set; } = string.Empty;
}

public sealed class WorkflowInstance
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WorkflowPolicyId { get; set; }
    public string PolicyKey { get; set; } = string.Empty;
    public string SubjectType { get; set; } = string.Empty;
    public long SubjectId { get; set; }
    public byte State { get; set; }
    public decimal Amount { get; set; }
    public long MakerUserId { get; set; }
    public long PayloadVersion { get; set; }
    public byte[] PayloadHash { get; set; } = [];
    public int CurrentStepSequence { get; set; }
    public bool RequireMakerCheckerSeparation { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class WorkflowInstanceStep
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long WorkflowInstanceId { get; set; }
    public int Sequence { get; set; }
    public string RequiredPermission { get; set; } = string.Empty;
    public byte? Decision { get; set; }
    public long? DecidedByUserId { get; set; }
    public long? DelegatedFromUserId { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public string? Reason { get; set; }
}

public sealed class WorkflowDelegation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DelegatorUserId { get; set; }
    public long DelegateUserId { get; set; }
    public string RequiredPermission { get; set; } = string.Empty;
    public DateTime ValidFromUtc { get; set; }
    public DateTime ValidToUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public string Reason { get; set; } = string.Empty;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? DeactivatedByUserId { get; set; }
    public DateTime? DeactivatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
