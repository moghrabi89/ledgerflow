using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Reporting;

public sealed record FinancialStatementSectionPrintModel<TStatement>(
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
    long ReportMappingVersionId,
    string MappingCode,
    int MappingVersionNumber,
    bool ComparativeMappingDrifted,
    IfrsEntityReportingProfile EntityProfile,
    FinancialStatementDimensionKind DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    bool IsDimensionalSubset,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    bool HasComparative,
    IReadOnlyList<string> Warnings,
    string ContentSha256,
    string LegalClaimDisclaimer,
    TStatement Statement);

public sealed class FinancialStatementPrintModelService(
    CompanySettingsService companySettingsService,
    IFinancialStatementService financialStatementService,
    TimeProvider timeProvider)
{
    public async Task<ReportResult<ReportPrintSnapshot<FinancialStatementPackageDto>>> PackageAsync(
        ReportPrintActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<FinancialStatementPackageDto>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.FinancialStatementPackage,
            () => financialStatementService.GeneratePackageAsync(ToStatementActor(actor), query, cancellationToken),
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<FinancialStatementSectionPrintModel<StatementOfFinancialPositionResult>>>> StatementOfFinancialPositionAsync(
        ReportPrintActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<FinancialStatementSectionPrintModel<StatementOfFinancialPositionResult>>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.StatementOfFinancialPosition,
            async () =>
            {
                var package = await financialStatementService.GeneratePackageAsync(
                    ToStatementActor(actor),
                    query with { IncludeNotes = false },
                    cancellationToken);
                return ToSectionModel(package, package.Sofp);
            },
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<FinancialStatementSectionPrintModel<StatementOfProfitOrLossResult>>>> StatementOfProfitOrLossAsync(
        ReportPrintActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<FinancialStatementSectionPrintModel<StatementOfProfitOrLossResult>>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.StatementOfProfitOrLoss,
            async () =>
            {
                var package = await financialStatementService.GeneratePackageAsync(
                    ToStatementActor(actor),
                    query with { IncludeNotes = false },
                    cancellationToken);
                return ToSectionModel(package, package.Sopl);
            },
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<FinancialStatementSectionPrintModel<StatementOfChangesInEquityResult>>>> StatementOfChangesInEquityAsync(
        ReportPrintActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<FinancialStatementSectionPrintModel<StatementOfChangesInEquityResult>>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.StatementOfChangesInEquity,
            async () =>
            {
                var package = await financialStatementService.GeneratePackageAsync(
                    ToStatementActor(actor),
                    query with { IncludeNotes = false },
                    cancellationToken);
                return ToSectionModel(package, package.Soce);
            },
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<FinancialStatementSectionPrintModel<StatementOfCashFlowsResult>>>> StatementOfCashFlowsAsync(
        ReportPrintActor actor,
        GenerateFinancialStatementQuery query,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<FinancialStatementSectionPrintModel<StatementOfCashFlowsResult>>();
        }

        ArgumentNullException.ThrowIfNull(query);

        return await ExecuteAndWrapAsync(
            actor,
            ReportPrintModelTypes.StatementOfCashFlows,
            async () =>
            {
                var package = await financialStatementService.GeneratePackageAsync(
                    ToStatementActor(actor),
                    query with { IncludeNotes = false },
                    cancellationToken);
                return ToSectionModel(package, package.CashFlows);
            },
            cancellationToken);
    }

    public async Task<ReportResult<ReportPrintSnapshot<PublishedFinancialStatementPackageDetailDto>>> PublishedPackageAsync(
        ReportPrintActor actor,
        long packageId,
        CancellationToken cancellationToken,
        ReportOutputPurpose purpose = ReportOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasOutputPermission(actor, purpose))
        {
            return Forbidden<PublishedFinancialStatementPackageDetailDto>();
        }

        try
        {
            var detail = await financialStatementService.GetPublishedPackageAsync(
                ToStatementActor(actor),
                packageId,
                cancellationToken);

            if (detail is null)
            {
                return new ReportResult<ReportPrintSnapshot<PublishedFinancialStatementPackageDetailDto>>(
                    ReportOperationStatus.NotFound,
                    null,
                    [new ReportIssue(
                        FinancialStatementService.ResourceNotFoundErrorCode,
                        $"Published financial statement package {packageId} was not found.")]);
            }

            return await WrapValueAsync(
                actor,
                ReportPrintModelTypes.FinancialStatementPackage,
                detail,
                cancellationToken);
        }
        catch (FinancialStatementDomainException ex)
        {
            return MapDomainException<PublishedFinancialStatementPackageDetailDto>(ex);
        }
    }

    private async Task<ReportResult<ReportPrintSnapshot<TReport>>> ExecuteAndWrapAsync<TReport>(
        ReportPrintActor actor,
        string reportType,
        Func<Task<TReport>> loadReport,
        CancellationToken cancellationToken)
    {
        try
        {
            var value = await loadReport();
            return await WrapValueAsync(actor, reportType, value, cancellationToken);
        }
        catch (FinancialStatementDomainException ex)
        {
            return MapDomainException<TReport>(ex);
        }
    }

    private async Task<ReportResult<ReportPrintSnapshot<TReport>>> WrapValueAsync<TReport>(
        ReportPrintActor actor,
        string reportType,
        TReport value,
        CancellationToken cancellationToken)
    {
        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return IntegrityFault<TReport>(
                ReportPrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for report output.");
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return IntegrityFault<TReport>(
                ReportPrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy.");
        }

        var context = new ReportPrintContext(
            company.Id,
            company.Code,
            company.NameEn,
            company.NameAr,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            reportType,
            timeProvider.GetUtcNow().UtcDateTime,
            actor.UserId,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.ReportHeaderEn,
            company.ReportHeaderAr,
            company.ReportLogoAssetName);

        return new ReportResult<ReportPrintSnapshot<TReport>>(
            ReportOperationStatus.Success,
            new ReportPrintSnapshot<TReport>(context, value),
            []);
    }

    private static FinancialStatementSectionPrintModel<TStatement> ToSectionModel<TStatement>(
        FinancialStatementPackageDto package,
        TStatement statement) =>
        new(
            CompanyId: package.CompanyId,
            FiscalYearId: package.FiscalYearId,
            FiscalYearCode: package.FiscalYearCode,
            FromDate: package.FromDate,
            ToDate: package.ToDate,
            IsYearClosed: package.IsYearClosed,
            ComparativeFiscalYearId: package.ComparativeFiscalYearId,
            ComparativeFiscalYearCode: package.ComparativeFiscalYearCode,
            ComparativeFromDate: package.ComparativeFromDate,
            ComparativeToDate: package.ComparativeToDate,
            ReportMappingVersionId: package.ReportMappingVersionId,
            MappingCode: package.MappingCode,
            MappingVersionNumber: package.MappingVersionNumber,
            ComparativeMappingDrifted: package.ComparativeMappingDrifted,
            EntityProfile: package.EntityProfile,
            DimensionKind: package.DimensionKind,
            DimensionId: package.DimensionId,
            DimensionLabel: package.DimensionLabel,
            IsDimensionalSubset: package.IsDimensionalSubset,
            BaseCurrencyCode: package.BaseCurrencyCode,
            BaseCurrencyScale: package.BaseCurrencyScale,
            HasComparative: package.HasComparative,
            Warnings: package.Warnings,
            ContentSha256: package.ContentSha256,
            LegalClaimDisclaimer: package.LegalClaimDisclaimer,
            Statement: statement);

    private static bool HasOutputPermission(
        ReportPrintActor actor,
        ReportOutputPurpose purpose)
    {
        var permission = purpose switch
        {
            ReportOutputPurpose.Print => PermissionKeys.ReportsPrint,
            ReportOutputPurpose.Export => PermissionKeys.ReportsExport,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown report output purpose.")
        };

        return actor.Permissions.Contains(permission);
    }

    private static FinancialStatementActor ToStatementActor(ReportPrintActor actor) =>
        new(actor.UserId, actor.CompanyId, actor.Permissions);

    private static ReportResult<ReportPrintSnapshot<TReport>> MapDomainException<TReport>(
        FinancialStatementDomainException ex)
    {
        var status = ex.ErrorCode switch
        {
            FinancialStatementService.PermissionDeniedErrorCode => ReportOperationStatus.Forbidden,
            FinancialStatementService.ResourceNotFoundErrorCode => ReportOperationStatus.NotFound,
            FinancialStatementRules.InvalidInputErrorCode or
            FinancialStatementService.InvalidCommandErrorCode => ReportOperationStatus.ValidationFailed,
            _ => ReportOperationStatus.IntegrityFault
        };

        return new ReportResult<ReportPrintSnapshot<TReport>>(
            status,
            null,
            status == ReportOperationStatus.Forbidden ? [] : [new ReportIssue(ex.ErrorCode, ex.Message)]);
    }

    private static ReportResult<ReportPrintSnapshot<TReport>> IntegrityFault<TReport>(
        string code,
        string message) =>
        new(
            ReportOperationStatus.IntegrityFault,
            null,
            [new ReportIssue(code, message)]);

    private static ReportResult<ReportPrintSnapshot<TReport>> Forbidden<TReport>() =>
        new(ReportOperationStatus.Forbidden, null, []);
}
