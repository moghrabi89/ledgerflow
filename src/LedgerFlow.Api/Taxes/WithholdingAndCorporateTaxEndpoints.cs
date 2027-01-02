using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Contracts.Taxes;

namespace LedgerFlow.Api.Taxes;

public static class WithholdingAndCorporateTaxEndpoints
{
    private const string BasePath = "/api/v1/taxes";

    public static void MapWithholdingAndCorporateTaxEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("Taxes");

        group.MapGet("/withholding/rules", ListWithholdingRulesAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("ListWithholdingTaxRules")
            .Produces<IReadOnlyList<WithholdingTaxRuleResponse>>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/withholding/rules", CreateWithholdingRuleAsync)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("CreateWithholdingTaxRule")
            .Produces<WithholdingTaxRuleResponse>(StatusCodes.Status201Created)
            .ProducesDirectTaxProblems();

        group.MapGet("/withholding/transactions", ListWithholdingTransactionsAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("ListWithholdingTaxTransactions")
            .Produces<IReadOnlyList<WithholdingTaxTransactionResponse>>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/withholding/transactions", PostWithholdingTransactionAsync)
            .RequireAuthorization(PermissionKeys.TaxDocumentsPost)
            .WithName("PostWithholdingTaxTransaction")
            .Produces<WithholdingTaxTransactionResponse>(StatusCodes.Status201Created)
            .ProducesDirectTaxProblems();

        group.MapPost("/withholding/transactions/{id:long}/reverse", ReverseWithholdingTransactionAsync)
            .RequireAuthorization(PermissionKeys.TaxDocumentsReverse)
            .WithName("ReverseWithholdingTaxTransaction")
            .Produces<WithholdingTaxTransactionResponse>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/withholding/transactions/{id:long}/remit", MarkWithholdingRemittedAsync)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("MarkWithholdingTaxRemitted")
            .Produces<WithholdingTaxTransactionResponse>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapGet("/corporate-income/rules", ListCorporateTaxRulesAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("ListCorporateTaxRules")
            .Produces<IReadOnlyList<CorporateTaxRuleResponse>>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/corporate-income/rules", CreateCorporateTaxRuleAsync)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("CreateCorporateTaxRule")
            .Produces<CorporateTaxRuleResponse>(StatusCodes.Status201Created)
            .ProducesDirectTaxProblems();

        group.MapGet("/corporate-income/provisions", ListCorporateTaxProvisionsAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("ListCorporateTaxProvisions")
            .Produces<IReadOnlyList<CorporateTaxProvisionResponse>>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/corporate-income/provisions", CreateAndPostCorporateTaxProvisionAsync)
            .RequireAuthorization(PermissionKeys.TaxDocumentsPost)
            .WithName("CreateAndPostCorporateTaxProvision")
            .Produces<CorporateTaxProvisionResponse>(StatusCodes.Status201Created)
            .ProducesDirectTaxProblems();

        group.MapPost("/corporate-income/provisions/{id:long}/file", MarkCorporateTaxFiledAsync)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("MarkCorporateTaxProvisionFiled")
            .Produces<CorporateTaxProvisionResponse>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();

        group.MapPost("/corporate-income/provisions/{provisionId:long}/reverse", ReverseCorporateTaxProvisionAsync)
            .RequireAuthorization(PermissionKeys.TaxDocumentsReverse)
            .WithName("ReverseCorporateTaxProvision")
            .Produces<CorporateTaxProvisionResponse>(StatusCodes.Status200OK)
            .ProducesDirectTaxProblems();
    }

    private static RouteHandlerBuilder ProducesDirectTaxProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status423Locked);

    private static async Task<IResult> ListWithholdingRulesAsync(
        bool? activeOnly,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var rules = await service.ListWithholdingRulesAsync(actor, activeOnly, cancellationToken);
                return Results.Ok(rules.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateWithholdingRuleAsync(
        CreateWithholdingTaxRuleRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateWithholdingRuleAsync(
                    actor,
                    new CreateWithholdingTaxRuleCommand(
                        request.Code,
                        request.NameEn,
                        request.NameAr,
                        request.RatePercent,
                        request.EffectiveFrom,
                        request.EffectiveTo,
                        request.AuthorityReference,
                        request.TaxLiabilityAccountId),
                    cancellationToken);
                return Results.Created(
                    $"{BasePath}/withholding/rules/{created.Id}",
                    ToResponse(created));
            });
    }

    private static async Task<IResult> ListWithholdingTransactionsAsync(
        long? supplierPartyId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var transactions = await service.ListWithholdingTransactionsAsync(
                    actor,
                    supplierPartyId,
                    cancellationToken);
                return Results.Ok(transactions.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> PostWithholdingTransactionAsync(
        PostWithholdingTaxTransactionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var posted = await service.PostWithholdingTransactionAsync(
                    actor,
                    new PostWithholdingTaxTransactionCommand(
                        request.CommandId,
                        request.WithholdingTaxRuleId,
                        request.SupplierPartyId,
                        request.SupplierDocumentId,
                        request.TransactionDate,
                        request.GrossAmount,
                        request.ExpenseOrPayableAccountId,
                        request.Notes),
                    cancellationToken);
                return Results.Created(
                    $"{BasePath}/withholding/transactions/{posted.Id}",
                    ToResponse(posted));
            });
    }

    private static async Task<IResult> ReverseWithholdingTransactionAsync(
        long id,
        ReverseWithholdingTaxTransactionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var reversed = await service.ReverseWithholdingTransactionAsync(
                    actor,
                    new ReverseWithholdingTaxTransactionCommand(
                        id,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> MarkWithholdingRemittedAsync(
        long id,
        MarkWithholdingTaxRemittedRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var remitted = await service.MarkWithholdingRemittedAsync(
                    actor,
                    new MarkWithholdingTaxRemittedCommand(
                        id,
                        request.RemittanceReference,
                        request.RemittedAtUtc),
                    cancellationToken);
                return Results.Ok(ToResponse(remitted));
            });
    }

    private static async Task<IResult> ListCorporateTaxRulesAsync(
        bool? activeOnly,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var rules = await service.ListCorporateTaxRulesAsync(actor, activeOnly, cancellationToken);
                return Results.Ok(rules.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateCorporateTaxRuleAsync(
        CreateCorporateTaxRuleRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateCorporateTaxRuleAsync(
                    actor,
                    new CreateCorporateTaxRuleCommand(
                        request.Code,
                        request.SectorName,
                        request.TaxRatePercent,
                        request.NationalContributionRatePercent,
                        request.LossCarryforwardLimitYears,
                        request.EffectiveFrom,
                        request.EffectiveTo,
                        request.AuthorityReference,
                        request.TaxExpenseAccountId,
                        request.TaxPayableAccountId),
                    cancellationToken);
                return Results.Created(
                    $"{BasePath}/corporate-income/rules/{created.Id}",
                    ToResponse(created));
            });
    }

    private static async Task<IResult> ListCorporateTaxProvisionsAsync(
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var provisions = await service.ListCorporateTaxProvisionsAsync(
                    actor,
                    fiscalYearId,
                    cancellationToken);
                return Results.Ok(provisions.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateAndPostCorporateTaxProvisionAsync(
        CreateAndPostCorporateTaxProvisionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var posted = await service.CreateAndPostCorporateTaxProvisionAsync(
                    actor,
                    new CreateAndPostCorporateTaxProvisionCommand(
                        request.CommandId,
                        request.FiscalYearId,
                        request.CorporateTaxRuleId,
                        request.AssessmentDate,
                        request.AccountingProfitBeforeTax,
                        request.NonDeductibleExpenses,
                        request.TaxExemptIncome,
                        request.PriorLossCarryforwardApplied,
                        request.AdvanceTaxPayments,
                        request.WithholdingTaxCredits,
                        request.Notes),
                    cancellationToken);
                return Results.Created(
                    $"{BasePath}/corporate-income/provisions/{posted.Id}",
                    ToResponse(posted));
            });
    }

    private static async Task<IResult> MarkCorporateTaxFiledAsync(
        long id,
        MarkCorporateTaxProvisionFiledRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var filed = await service.MarkCorporateTaxFiledAsync(
                    actor,
                    new MarkCorporateTaxProvisionFiledCommand(
                        id,
                        request.FilingReference,
                        request.FiledAtUtc),
                    cancellationToken);
                return Results.Ok(ToResponse(filed));
            });
    }

    private static async Task<IResult> ReverseCorporateTaxProvisionAsync(
        long provisionId,
        ReverseCorporateTaxProvisionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IWithholdingAndCorporateTaxService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var reversed = await service.ReverseCorporateTaxProvisionAsync(
                    actor,
                    new ReverseCorporateTaxProvisionCommand(
                        provisionId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext httpContext,
        Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (WithholdingAndCorporateTaxDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, WithholdingAndCorporateTaxService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            if (string.Equals(ex.ErrorCode, WithholdingAndCorporateTaxService.PeriodLockedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status423Locked,
                    ex.ErrorCode,
                    "Accounting period locked",
                    ex.Message);
            }

            if (IsNotFoundErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    ex.ErrorCode,
                    "Tax resource not found",
                    ex.Message);
            }

            if (IsConflictErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status409Conflict,
                    ex.ErrorCode,
                    "Tax state conflict",
                    ex.Message);
            }

            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                "Tax validation failed",
                ex.Message);
        }
    }

    private static bool IsNotFoundErrorCode(string errorCode) =>
        string.Equals(errorCode, WithholdingAndCorporateTaxService.CompanyNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.AccountNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.WithholdingRuleNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.WithholdingTransactionNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.SupplierNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.SupplierDocumentNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.CorporateTaxRuleNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.CorporateTaxProvisionNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.FiscalYearNotFoundErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        string.Equals(errorCode, WithholdingAndCorporateTaxService.DuplicateRuleErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.IdempotencyConflictErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, WithholdingAndCorporateTaxService.CorporateTaxProvisionDuplicateFiscalYearErrorCode, StringComparison.Ordinal);

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out WithholdingAndCorporateTaxActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = new HashSet<string>(
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(claim => claim.Value),
            StringComparer.Ordinal);
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new WithholdingAndCorporateTaxActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static WithholdingTaxRuleResponse ToResponse(WithholdingTaxRuleSummary s) =>
        new(
            s.Id,
            s.CompanyId,
            s.Code,
            s.NameEn,
            s.NameAr,
            s.RatePercent,
            s.EffectiveFrom,
            s.EffectiveTo,
            s.AuthorityReference,
            s.TaxLiabilityAccountId,
            s.IsActive,
            s.CreatedByUserId,
            s.CreatedAtUtc,
            s.UpdatedByUserId,
            s.UpdatedAtUtc,
            s.RowVersion);

    private static WithholdingTaxTransactionResponse ToResponse(WithholdingTaxTransactionSummary s) =>
        new(
            s.Id,
            s.CompanyId,
            s.TransactionNo,
            s.WithholdingTaxRuleId,
            s.SupplierPartyId,
            s.SupplierDocumentId,
            s.TransactionDate,
            s.GrossAmount,
            s.RatePercent,
            s.WithheldAmount,
            s.NetPayableAmount,
            s.ExpenseOrPayableAccountId,
            s.TaxLiabilityAccountId,
            s.JournalEntryId,
            s.Status.ToString(),
            s.ReversalJournalEntryId,
            s.RemittanceReference,
            s.RemittedAtUtc,
            s.CommandId,
            s.Notes,
            s.CreatedByUserId,
            s.CreatedAtUtc,
            s.ReversedByUserId,
            s.ReversedAtUtc,
            s.RowVersion);

    private static CorporateTaxRuleResponse ToResponse(CorporateTaxRuleSummary s) =>
        new(
            s.Id,
            s.CompanyId,
            s.Code,
            s.SectorName,
            s.TaxRatePercent,
            s.NationalContributionRatePercent,
            s.LossCarryforwardLimitYears,
            s.EffectiveFrom,
            s.EffectiveTo,
            s.AuthorityReference,
            s.TaxExpenseAccountId,
            s.TaxPayableAccountId,
            s.IsActive,
            s.CreatedByUserId,
            s.CreatedAtUtc,
            s.UpdatedByUserId,
            s.UpdatedAtUtc,
            s.RowVersion);

    private static CorporateTaxProvisionResponse ToResponse(CorporateTaxProvisionSummary s) =>
        new(
            s.Id,
            s.CompanyId,
            s.ProvisionNo,
            s.FiscalYearId,
            s.CorporateTaxRuleId,
            s.AssessmentDate,
            s.AccountingProfitBeforeTax,
            s.NonDeductibleExpenses,
            s.TaxExemptIncome,
            s.PriorLossCarryforwardApplied,
            s.TaxableIncome,
            s.CorporateTaxAmount,
            s.NationalContributionAmount,
            s.TotalTaxProvision,
            s.AdvanceTaxPayments,
            s.WithholdingTaxCredits,
            s.NetTaxPayable,
            s.JournalEntryId,
            s.ReversalJournalEntryId,
            s.Status.ToString(),
            s.FilingReference,
            s.FiledAtUtc,
            s.CommandId,
            s.Notes,
            s.CreatedByUserId,
            s.CreatedAtUtc,
            s.PostedByUserId,
            s.PostedAtUtc,
            s.ReversedByUserId,
            s.ReversedAtUtc,
            s.RowVersion);
}
