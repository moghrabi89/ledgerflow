using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Application.FinancialStatements;

public sealed record FinancialStatementActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine = null)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record GenerateFinancialStatementQuery(
    long? FiscalYearId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    long? ComparativeFiscalYearId = null,
    DateOnly? ComparativeFromDate = null,
    DateOnly? ComparativeToDate = null,
    long? ReportMappingVersionId = null,
    FinancialStatementDimensionKind DimensionKind = FinancialStatementDimensionKind.None,
    long? DimensionId = null,
    bool IncludeNotes = true);

public sealed record FinancialStatementDrilldownQuery(
    long ReportMappingVersionId,
    string LineCode,
    DateOnly FromDate,
    DateOnly ToDate,
    FinancialStatementDimensionKind DimensionKind = FinancialStatementDimensionKind.None,
    long? DimensionId = null);

public sealed record PublishFinancialStatementPackageCommand(
    Guid CommandId,
    string PackageCode,
    long? FiscalYearId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    long? ComparativeFiscalYearId = null,
    DateOnly? ComparativeFromDate = null,
    DateOnly? ComparativeToDate = null,
    long? ReportMappingVersionId = null,
    FinancialStatementDimensionKind DimensionKind = FinancialStatementDimensionKind.None,
    long? DimensionId = null,
    long? WorkflowApprovalRequestId = null);

public sealed record FinancialStatementPolicyNoteDto(
    long PolicyVersionId,
    string PolicyCode,
    string Title,
    AccountingPolicyScope Scope,
    IfrsEntityReportingProfile EntityProfile,
    string StandardReference,
    string StandardVersion,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact);

public sealed record FinancialStatementPpeDisclosureDto(
    int ActiveAssetCount,
    decimal GrossCostBase,
    decimal AccumulatedDepreciationBase,
    decimal NetBookValueBase);

public sealed record FinancialStatementInventoryDisclosureDto(
    int StockedItemCount,
    decimal TotalCarryingValueBase,
    InventoryValuationMethod? ActiveValuationMethod,
    DateOnly? PolicyEffectiveFromDate,
    bool? AllowNegativeStock);

public sealed record FinancialStatementCashBankAccountDisclosureDto(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    bool IsCashAccount,
    bool IsBankAccount,
    decimal ClosingBalance);

public sealed record FinancialStatementPeriodCloseStatusDto(
    long? FiscalYearId,
    string? FiscalYearCode,
    bool IsYearClosed,
    YearEndCloseStatus? LatestYearEndCloseStatus,
    DateTimeOffset? ClosedAtUtc,
    int OpenPeriodCount,
    int SoftClosedPeriodCount,
    int HardClosedPeriodCount);

public sealed record FinancialStatementNotesDto(
    DateOnly AsOfDate,
    IReadOnlyList<FinancialStatementPolicyNoteDto> ActivePolicies,
    ProductionActivationEvaluation ProductionActivationGate,
    FinancialStatementPpeDisclosureDto PropertyPlantAndEquipment,
    FinancialStatementInventoryDisclosureDto Inventory,
    IReadOnlyList<FinancialStatementCashBankAccountDisclosureDto> CashAndBankAccounts,
    FinancialStatementPeriodCloseStatusDto PeriodCloseStatus);

public sealed record FinancialStatementPackageDto(
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsYearClosed,
    long? ComparativeFiscalYearId,
    string? ComparativeFiscalYearCode,
    DateOnly? ComparativeFromDate,
    DateOnly? ComparativeToDate,
    bool? ComparativeIsYearClosed,
    long ReportMappingVersionId,
    string MappingCode,
    int MappingVersionNumber,
    string MappingCompletenessSha256,
    long? ComparativeReportMappingVersionId,
    string? ComparativeMappingCode,
    int? ComparativeMappingVersionNumber,
    bool ComparativeMappingDrifted,
    IfrsEntityReportingProfile EntityProfile,
    FinancialStatementDimensionKind DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    bool IsDimensionalSubset,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    StatementOfFinancialPositionResult Sofp,
    StatementOfProfitOrLossResult Sopl,
    StatementOfChangesInEquityResult Soce,
    StatementOfCashFlowsResult CashFlows,
    bool HasComparative,
    IReadOnlyList<string> Warnings,
    string ContentSha256,
    string LegalClaimDisclaimer,
    FinancialStatementNotesDto? Notes);

public sealed record FinancialStatementDrilldownEntryDto(
    long JournalEntryId,
    string JournalEntryNumber,
    DateOnly PostingDate,
    JournalType JournalType,
    JournalStatus JournalStatus,
    long JournalEntryLineId,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo);

public sealed record FinancialStatementDrilldownDto(
    long ReportMappingVersionId,
    string MappingCode,
    ReportStatementKind StatementKind,
    string SectionCode,
    string LineCode,
    string NameEn,
    string? NameAr,
    DateOnly FromDate,
    DateOnly ToDate,
    FinancialStatementDimensionKind DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal SignedLineAmount,
    IReadOnlyList<FinancialStatementDrilldownEntryDto> Entries);

public sealed record PublishedFinancialStatementPackageSummaryDto(
    long Id,
    long CompanyId,
    string PackageCode,
    int VersionNumber,
    long FiscalYearId,
    string FiscalYearCode,
    long? ComparativeFiscalYearId,
    string? ComparativeFiscalYearCode,
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly? ComparativeFromDate,
    DateOnly? ComparativeToDate,
    long ReportMappingVersionId,
    string MappingCompletenessSha256,
    IfrsEntityReportingProfile EntityProfile,
    FinancialStatementDimensionKind DimensionKind,
    long? DimensionId,
    FinancialStatementPackageStatus Status,
    bool IsYearClosed,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal TotalEquity,
    decimal NetIncome,
    decimal ClosingCash,
    string ContentSha256,
    string LegalClaimDisclaimer,
    long? WorkflowApprovalRequestId,
    Guid CommandId,
    long PublishedByUserId,
    DateTimeOffset PublishedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string RowVersion);

public sealed record PublishedFinancialStatementPackageLineDto(
    long Id,
    ReportStatementKind StatementKind,
    string SectionCode,
    string LineCode,
    int DisplayOrder,
    string NameEn,
    string NameAr,
    string? LinkedPolicyCode,
    decimal CurrentAmount,
    decimal? ComparativeAmount,
    decimal? VarianceAmount,
    decimal? VariancePercent,
    bool IsComputedTotal);

public sealed record PublishedFinancialStatementPackageDetailDto(
    PublishedFinancialStatementPackageSummaryDto Summary,
    IReadOnlyList<PublishedFinancialStatementPackageLineDto> Lines,
    FinancialStatementPackageDto? Package,
    string PayloadJson);
