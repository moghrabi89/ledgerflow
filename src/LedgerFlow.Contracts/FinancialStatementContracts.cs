namespace LedgerFlow.Contracts;

public sealed record FinancialStatementLineResponse(
    string StatementKind,
    string SectionCode,
    string LineCode,
    int DisplayOrder,
    string NameEn,
    string? NameAr,
    string? LinkedPolicyCode,
    decimal CurrentAmount,
    decimal? ComparativeAmount,
    decimal? VarianceAmount,
    decimal? VariancePercent,
    bool IsComputedTotal,
    IReadOnlyList<long> MappedAccountIds);

public sealed record StatementOfFinancialPositionResponse(
    IReadOnlyList<FinancialStatementLineResponse> Lines,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal MappedEquity,
    decimal PriorUnclosedEarnings,
    decimal CurrentPeriodUnclosedEarnings,
    decimal TotalEquity,
    decimal AccountingEquationDifference,
    decimal? ComparativeTotalAssets,
    decimal? ComparativeTotalLiabilities,
    decimal? ComparativeTotalEquity,
    bool IsBalanced);

public sealed record StatementOfProfitOrLossResponse(
    IReadOnlyList<FinancialStatementLineResponse> Lines,
    decimal TotalRevenue,
    decimal TotalExpenses,
    decimal NetIncome,
    decimal OtherComprehensiveIncome,
    decimal TotalComprehensiveIncome,
    decimal? ComparativeTotalRevenue,
    decimal? ComparativeTotalExpenses,
    decimal? ComparativeNetIncome);

public sealed record StatementOfChangesInEquityResponse(
    decimal OpeningEquity,
    decimal NetIncome,
    decimal OtherComprehensiveIncome,
    decimal OtherEquityMovements,
    decimal ClosingEquity,
    decimal ReconciliationDifferenceToSofp,
    decimal? ComparativeOpeningEquity,
    decimal? ComparativeNetIncome,
    decimal? ComparativeOtherEquityMovements,
    decimal? ComparativeClosingEquity,
    bool IsReconciled);

public sealed record CashFlowLineResponse(
    string Section,
    string LineCode,
    string NameEn,
    string? NameAr,
    decimal CurrentAmount,
    decimal? ComparativeAmount,
    decimal? VarianceAmount,
    decimal? VariancePercent);

public sealed record StatementOfCashFlowsResponse(
    IReadOnlyList<CashFlowLineResponse> Lines,
    decimal OperatingCashFlow,
    decimal InvestingCashFlow,
    decimal FinancingCashFlow,
    decimal NetChangeInCash,
    decimal OpeningCash,
    decimal ClosingCash,
    decimal ReconciliationDifference,
    decimal SofpCashAndBankTotal,
    decimal CashToSofpDifference,
    decimal? ComparativeOperatingCashFlow,
    decimal? ComparativeInvestingCashFlow,
    decimal? ComparativeFinancingCashFlow,
    decimal? ComparativeOpeningCash,
    decimal? ComparativeClosingCash,
    bool IsReconciled);

public sealed record FinancialStatementPolicyNoteResponse(
    long PolicyVersionId,
    string PolicyCode,
    string Title,
    string Scope,
    string EntityProfile,
    string StandardReference,
    string StandardVersion,
    int VersionNumber,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string ApprovedTreatment,
    string ReportMappingImpact);

public sealed record FinancialStatementPpeDisclosureResponse(
    int ActiveAssetCount,
    decimal GrossCostBase,
    decimal AccumulatedDepreciationBase,
    decimal NetBookValueBase);

public sealed record FinancialStatementInventoryDisclosureResponse(
    int StockedItemCount,
    decimal TotalCarryingValueBase,
    string? ActiveValuationMethod,
    DateOnly? PolicyEffectiveFromDate,
    bool? AllowNegativeStock);

public sealed record FinancialStatementCashBankAccountDisclosureResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    bool IsCashAccount,
    bool IsBankAccount,
    decimal ClosingBalance);

public sealed record FinancialStatementPeriodCloseStatusResponse(
    long? FiscalYearId,
    string? FiscalYearCode,
    bool IsYearClosed,
    string? LatestYearEndCloseStatus,
    DateTimeOffset? ClosedAtUtc,
    int OpenPeriodCount,
    int SoftClosedPeriodCount,
    int HardClosedPeriodCount);

public sealed record FinancialStatementActivationGateResponse(
    string Status,
    bool HasPrIfrsSignOff,
    IReadOnlyList<string> StaleOrMissingAuthorities,
    IReadOnlyList<string> BlockingReasons);

public sealed record FinancialStatementNotesResponse(
    DateOnly AsOfDate,
    IReadOnlyList<FinancialStatementPolicyNoteResponse> ActivePolicies,
    FinancialStatementActivationGateResponse ProductionActivationGate,
    FinancialStatementPpeDisclosureResponse PropertyPlantAndEquipment,
    FinancialStatementInventoryDisclosureResponse Inventory,
    IReadOnlyList<FinancialStatementCashBankAccountDisclosureResponse> CashAndBankAccounts,
    FinancialStatementPeriodCloseStatusResponse PeriodCloseStatus);

public sealed record FinancialStatementPackageResponse(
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
    string EntityProfile,
    string DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    bool IsDimensionalSubset,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    StatementOfFinancialPositionResponse Sofp,
    StatementOfProfitOrLossResponse Sopl,
    StatementOfChangesInEquityResponse Soce,
    StatementOfCashFlowsResponse CashFlows,
    bool HasComparative,
    IReadOnlyList<string> Warnings,
    string ContentSha256,
    string LegalClaimDisclaimer,
    FinancialStatementNotesResponse? Notes);

public sealed record FinancialStatementDrilldownEntryResponse(
    long JournalEntryId,
    string JournalEntryNumber,
    DateOnly PostingDate,
    string JournalType,
    string JournalStatus,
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

public sealed record FinancialStatementDrilldownResponse(
    long ReportMappingVersionId,
    string MappingCode,
    string StatementKind,
    string SectionCode,
    string LineCode,
    string NameEn,
    string? NameAr,
    DateOnly FromDate,
    DateOnly ToDate,
    string DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal SignedLineAmount,
    IReadOnlyList<FinancialStatementDrilldownEntryResponse> Entries);

public sealed record PublishFinancialStatementPackageRequest(
    Guid CommandId,
    string PackageCode,
    long? FiscalYearId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    long? ComparativeFiscalYearId = null,
    DateOnly? ComparativeFromDate = null,
    DateOnly? ComparativeToDate = null,
    long? ReportMappingVersionId = null,
    long? WorkflowApprovalRequestId = null);

public sealed record PublishedFinancialStatementPackageSummaryResponse(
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
    string EntityProfile,
    string DimensionKind,
    long? DimensionId,
    string Status,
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

public sealed record PublishedFinancialStatementPackageLineResponse(
    long Id,
    string StatementKind,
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

public sealed record PublishedFinancialStatementPackageDetailResponse(
    PublishedFinancialStatementPackageSummaryResponse Summary,
    IReadOnlyList<PublishedFinancialStatementPackageLineResponse> Lines,
    FinancialStatementPackageResponse? Package,
    string PayloadJson);

public sealed record FinancialStatementPrintModelResponse(
    ReportPrintContextResponse Context,
    string Purpose,
    string LegalClaimDisclaimer,
    FinancialStatementPackageResponse Package);
