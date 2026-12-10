using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Reporting;

namespace LedgerFlow.Api.Reporting;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/reports/general-journal", GeneralJournalAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GeneralJournalReport")
            .Produces<GeneralJournalReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/general-ledger", GeneralLedgerAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GeneralLedgerReport")
            .Produces<GeneralLedgerReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/trial-balance", TrialBalanceAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("TrialBalanceReport")
            .Produces<TrialBalanceReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/organizational-dimensions", OrganizationalDimensionSummaryAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("OrganizationalDimensionSummaryReport")
            .Produces<OrganizationalDimensionSummaryReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/account-statement", AccountStatementAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("AccountStatementReport")
            .Produces<AccountStatementReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/customer-statement", CustomerStatementAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("CustomerStatementReport")
            .Produces<PartyStatementReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/supplier-statement", SupplierStatementAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("SupplierStatementReport")
            .Produces<PartyStatementReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ar", AccountsReceivableReconciliationAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("AccountsReceivableReconciliationReport")
            .Produces<ControlAccountReconciliationReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ap", AccountsPayableReconciliationAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("AccountsPayableReconciliationReport")
            .Produces<ControlAccountReconciliationReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/general-journal/print-model", GeneralJournalPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("GeneralJournalPrintModel")
            .Produces<GeneralJournalPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/general-ledger/print-model", GeneralLedgerPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("GeneralLedgerPrintModel")
            .Produces<GeneralLedgerPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/trial-balance/print-model", TrialBalancePrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("TrialBalancePrintModel")
            .Produces<TrialBalancePrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/account-statement/print-model", AccountStatementPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("AccountStatementPrintModel")
            .Produces<AccountStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/customer-statement/print-model", CustomerStatementPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("CustomerStatementPrintModel")
            .Produces<PartyStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/supplier-statement/print-model", SupplierStatementPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("SupplierStatementPrintModel")
            .Produces<PartyStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ar/print-model", AccountsReceivableReconciliationPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("AccountsReceivableReconciliationPrintModel")
            .Produces<ControlAccountReconciliationPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ap/print-model", AccountsPayableReconciliationPrintModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsPrint)
            .WithName("AccountsPayableReconciliationPrintModel")
            .Produces<ControlAccountReconciliationPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);


        endpoints.MapGet("/api/v1/reports/general-journal/export-model", GeneralJournalExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("GeneralJournalExportModel")
            .Produces<GeneralJournalPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/general-ledger/export-model", GeneralLedgerExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("GeneralLedgerExportModel")
            .Produces<GeneralLedgerPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/trial-balance/export-model", TrialBalanceExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("TrialBalanceExportModel")
            .Produces<TrialBalancePrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/account-statement/export-model", AccountStatementExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("AccountStatementExportModel")
            .Produces<AccountStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/customer-statement/export-model", CustomerStatementExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("CustomerStatementExportModel")
            .Produces<PartyStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/supplier-statement/export-model", SupplierStatementExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("SupplierStatementExportModel")
            .Produces<PartyStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ar/export-model", AccountsReceivableReconciliationExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("AccountsReceivableReconciliationExportModel")
            .Produces<ControlAccountReconciliationPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/reports/reconciliation/ap/export-model", AccountsPayableReconciliationExportModelAsync)
            .WithTags("Reports")
            .RequireAuthorization(PermissionKeys.ReportsExport)
            .WithName("AccountsPayableReconciliationExportModel")
            .Produces<ControlAccountReconciliationPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GeneralJournalAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralJournalAsync(
            actor,
            new GeneralJournalQuery(fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> GeneralLedgerAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralLedgerAsync(
            actor,
            new GeneralLedgerQuery(accountId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }


    private static async Task<IResult> TrialBalanceAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.TrialBalanceAsync(
            actor,
            new TrialBalanceQuery(fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> OrganizationalDimensionSummaryAsync(
        string dimensionType,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!Enum.TryParse<OrganizationalDimensionType>(
                dimensionType,
                true,
                out var parsedDimensionType) ||
            !Enum.IsDefined(parsedDimensionType))
        {
            return WriteFailure(
                context,
                new ReportResult<OrganizationalDimensionSummaryReport>(
                    ReportOperationStatus.ValidationFailed,
                    null,
                    [
                        new ReportIssue(
                            ReportIssueCodes.InvalidDimensionType,
                            "DimensionType must be CostCenter, Department, Branch, Project or ProfitCenter.")
                    ]));
        }

        var result = await service.OrganizationalDimensionSummaryAsync(
            actor,
            new OrganizationalDimensionSummaryQuery(
                parsedDimensionType,
                fromDate,
                toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success &&
               result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }


    private static async Task<IResult> AccountStatementAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountStatementAsync(
            actor,
            new AccountStatementQuery(accountId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }


    private static async Task<IResult> CustomerStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CustomerStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> SupplierStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.SupplierStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsReceivableReconciliationAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsReceivableReconciliationAsync(
            actor,
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsPayableReconciliationAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        LedgerReportingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsPayableReconciliationAsync(
            actor,
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result);
    }


    private static async Task<IResult> GeneralJournalPrintModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralJournalAsync(
            actor,
            new GeneralJournalQuery(fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new GeneralJournalPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> GeneralLedgerPrintModelAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralLedgerAsync(
            actor,
            new GeneralLedgerQuery(accountId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new GeneralLedgerPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> TrialBalancePrintModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.TrialBalanceAsync(
            actor,
            new TrialBalanceQuery(fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new TrialBalancePrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountStatementPrintModelAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountStatementAsync(
            actor,
            new AccountStatementQuery(accountId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new AccountStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> CustomerStatementPrintModelAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CustomerStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PartyStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> SupplierStatementPrintModelAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.SupplierStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PartyStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsReceivableReconciliationPrintModelAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsReceivableReconciliationAsync(
            actor,
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new ControlAccountReconciliationPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsPayableReconciliationPrintModelAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsPayableReconciliationAsync(
            actor,
            cancellationToken);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new ControlAccountReconciliationPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> GeneralJournalExportModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralJournalAsync(
            actor,
            new GeneralJournalQuery(fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new GeneralJournalPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> GeneralLedgerExportModelAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GeneralLedgerAsync(
            actor,
            new GeneralLedgerQuery(accountId, fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new GeneralLedgerPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> TrialBalanceExportModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.TrialBalanceAsync(
            actor,
            new TrialBalanceQuery(fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new TrialBalancePrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountStatementExportModelAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountStatementAsync(
            actor,
            new AccountStatementQuery(accountId, fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new AccountStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> CustomerStatementExportModelAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CustomerStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PartyStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> SupplierStatementExportModelAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.SupplierStatementAsync(
            actor,
            new PartyStatementQuery(partyId, fromDate, toDate),
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PartyStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsReceivableReconciliationExportModelAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsReceivableReconciliationAsync(
            actor,
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new ControlAccountReconciliationPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static async Task<IResult> AccountsPayableReconciliationExportModelAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        ReportPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.AccountsPayableReconciliationAsync(
            actor,
            cancellationToken,
            ReportOutputPurpose.Export);

        return result.Status == ReportOperationStatus.Success && result.Value is not null
            ? Results.Ok(new ControlAccountReconciliationPrintModelResponse(
                ToResponse(result.Value.Context),
                ToResponse(result.Value.Report)))
            : WriteFailure(context, result);
    }

    private static ReportPrintContextResponse ToResponse(ReportPrintContext context) =>
        new(
            context.CompanyId,
            context.CompanyCode,
            context.CompanyNameEn,
            context.CompanyNameAr,
            context.BaseCurrencyCode,
            context.CurrencyScale,
            context.ReportType,
            context.GeneratedAtUtc,
            context.GeneratedByUserId,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);

    private static GeneralJournalReportResponse ToResponse(
        GeneralJournalReport report) =>
        new(
            report.FromDate,
            report.ToDate,
            report.TotalDebit,
            report.TotalCredit,
            report.Lines
                .Select(line => new GeneralJournalLineResponse(
                    line.PostingDate,
                    line.JournalEntryId,
                    line.JournalNo,
                    line.SourceType,
                    line.Status,
                    line.ReferenceNo,
                    line.LineNo,
                    line.AccountId,
                    line.AccountCode,
                    line.AccountNameEn,
                    line.AccountNameAr,
                    line.PartyId,
                    line.PartyCode,
                    line.PartyNameEn,
                    line.PartyNameAr,
                    line.Description,
                    line.Debit,
                    line.Credit,
                    line.IsReversedOriginal,
                    line.IsReversal))
                .ToArray());

    private static GeneralLedgerReportResponse ToResponse(
        GeneralLedgerReport report) =>
        new(
            report.AccountId,
            report.AccountCode,
            report.AccountNameEn,
            report.AccountNameAr,
            report.NormalBalance.ToString(),
            report.FromDate,
            report.ToDate,
            ToResponse(report.OpeningBalance),
            report.PeriodDebit,
            report.PeriodCredit,
            ToResponse(report.ClosingBalance),
            report.Lines
                .Select(line => ToResponse(line))
                .ToArray());

    private static TrialBalanceReportResponse ToResponse(
        TrialBalanceReport report) =>
        new(
            report.FromDate,
            report.ToDate,
            report.TotalOpeningDebit,
            report.TotalOpeningCredit,
            report.TotalPeriodDebit,
            report.TotalPeriodCredit,
            report.TotalClosingDebit,
            report.TotalClosingCredit,
            report.Difference,
            report.Rows
                .Select(row => new TrialBalanceRowResponse(
                    row.AccountId,
                    row.AccountCode,
                    row.AccountNameEn,
                    row.AccountNameAr,
                    row.NormalBalance.ToString(),
                    row.OpeningDebit,
                    row.OpeningCredit,
                    row.PeriodDebit,
                    row.PeriodCredit,
                    row.ClosingDebit,
                    row.ClosingCredit))
                .ToArray());

    private static OrganizationalDimensionSummaryReportResponse ToResponse(
        OrganizationalDimensionSummaryReport report) =>
        new(
            report.DimensionType.ToString(),
            report.FromDate,
            report.ToDate,
            report.TotalDebit,
            report.TotalCredit,
            report.Difference,
            report.Rows
                .Select(row => new OrganizationalDimensionSummaryRowResponse(
                    row.DimensionId,
                    row.Code,
                    row.NameEn,
                    row.NameAr,
                    row.IsUnassigned,
                    row.Debit,
                    row.Credit,
                    row.NetDebit,
                    row.LineCount))
                .ToArray());

    private static AccountStatementReportResponse ToResponse(
        AccountStatementReport report) =>
        new(
            report.AccountId,
            report.AccountCode,
            report.AccountNameEn,
            report.AccountNameAr,
            report.NormalBalance.ToString(),
            report.FromDate,
            report.ToDate,
            ToResponse(report.OpeningBalance),
            report.PeriodDebit,
            report.PeriodCredit,
            ToResponse(report.ClosingBalance),
            report.Lines
                .Select(line => ToResponse(line))
                .ToArray());

    private static PartyStatementReportResponse ToResponse(
        PartyStatementReport report) =>
        new(
            report.StatementType.ToString(),
            report.PartyId,
            report.PartyCode,
            report.PartyType.ToString(),
            report.PartyNameEn,
            report.PartyNameAr,
            report.FromDate,
            report.ToDate,
            ToResponse(report.OpeningBalance),
            report.PeriodDebit,
            report.PeriodCredit,
            ToResponse(report.ClosingBalance),
            report.Lines
                .Select(line => new PartyStatementLineResponse(
                    line.PostingDate,
                    line.JournalEntryId,
                    line.JournalNo,
                    line.SourceType,
                    line.Status,
                    line.ReferenceNo,
                    line.LineNo,
                    line.AccountId,
                    line.AccountCode,
                    line.AccountNameEn,
                    line.AccountNameAr,
                    line.Description,
                    line.Debit,
                    line.Credit,
                    ToResponse(line.RunningBalance),
                    line.IsReversedOriginal,
                    line.IsReversal))
                .ToArray());

    private static ControlAccountReconciliationReportResponse ToResponse(
        ControlAccountReconciliationReport report) =>
        new(
            report.ControlAccountType.ToString(),
            ToResponse(report.GeneralLedgerBalance),
            ToResponse(report.SubledgerBalance),
            report.Difference,
            report.Rows
                .Select(row => new ControlAccountReconciliationRowResponse(
                    row.AccountId,
                    row.AccountCode,
                    row.AccountNameEn,
                    row.AccountNameAr,
                    row.NormalBalance.ToString(),
                    ToResponse(row.GeneralLedgerBalance),
                    ToResponse(row.SubledgerBalance),
                    row.Difference))
                .ToArray());

    private static GeneralLedgerLineResponse ToResponse(
        GeneralLedgerLine line) =>
        new(
            line.PostingDate,
            line.JournalEntryId,
            line.JournalNo,
            line.SourceType,
            line.Status,
            line.ReferenceNo,
            line.LineNo,
            line.PartyId,
            line.PartyCode,
            line.PartyNameEn,
            line.PartyNameAr,
            line.Description,
            line.Debit,
            line.Credit,
            ToResponse(line.RunningBalance),
            line.IsReversedOriginal,
            line.IsReversal);

    private static ReportBalanceResponse ToResponse(ReportBalance balance) =>
        new(balance.Amount, balance.Side.ToString());

    private static IResult WriteFailure<T>(
        HttpContext context,
        ReportResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            ReportOperationStatus.Forbidden => PermissionDenied(context),
            ReportOperationStatus.NotFound => Problem(
                context,
                StatusCodes.Status404NotFound,
                issue?.Code ?? ReportIssueCodes.AccountNotFound,
                "Report resource not found",
                issue?.Message ?? "The requested report resource was not found."),
            ReportOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                issue?.Code ?? ReportIssueCodes.InvalidDateRange,
                "Report validation failed",
                issue?.Message ?? "The report request is invalid."),
            ReportOperationStatus.IntegrityFault => Problem(
                context,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? ReportIssueCodes.ProjectionIntegrityFault,
                "Reporting integrity fault",
                issue?.Message ?? "The reporting projection failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown report operation result.")
        };
    }

    private static bool TryPrintActor(
        ClaimsPrincipal principal,
        out ReportPrintActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) ||
            !long.TryParse(
                userValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        actor = new ReportPrintActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal));
        return true;
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        out ReportActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        if (!long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId))
        {
            return false;
        }

        actor = new ReportActor(
            companyId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal));
        return true;
    }

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to view financial reports.");

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        };

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
