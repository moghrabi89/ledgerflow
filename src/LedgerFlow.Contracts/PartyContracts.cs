namespace LedgerFlow.Contracts;

public sealed record PartyResponse(
    long Id,
    string PartyCode,
    string PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    bool IsActive,
    string? Notes,
    string RowVersion,
    bool IsPendingApproval = false);

public sealed record PagedPartyResponse(
    IReadOnlyList<PartyResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CreatePartyRequest(
    string PartyCode,
    string PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes);

public sealed record UpdatePartyRequest(
    string PartyCode,
    string PartyType,
    string NameEn,
    string? NameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string? Address,
    string? Phone,
    string? Email,
    long? DefaultReceivableAccountId,
    long? DefaultPayableAccountId,
    string? Notes,
    string RowVersion);

public sealed record PartyStateChangeRequest(string RowVersion);
