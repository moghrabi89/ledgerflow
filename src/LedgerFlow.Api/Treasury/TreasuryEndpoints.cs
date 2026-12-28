using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Api.Treasury;

public static class TreasuryEndpoints
{
    private const string BasePath = "/api/v1/treasury";

    public static void MapTreasuryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("Treasury");

        group.MapGet("/accounts", ListAccountsAsync)
            .RequireAuthorization(PermissionKeys.TreasuryView)
            .WithName("ListTreasuryAccounts")
            .Produces<IReadOnlyList<TreasuryAccountResponse>>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/accounts", CreateAccountAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryManage)
            .WithName("CreateTreasuryAccount")
            .Produces<TreasuryAccountResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/statements/import", ImportBankStatementAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryManage)
            .WithName("ImportBankStatement")
            .Produces<BankStatementImportResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/reconciliations", StartReconciliationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryReconcile)
            .WithName("StartBankReconciliation")
            .Produces<BankReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapGet("/reconciliations/{reconciliationId:long}", GetReconciliationAsync)
            .RequireAuthorization(PermissionKeys.TreasuryView)
            .WithName("GetBankReconciliation")
            .Produces<BankReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapGet("/reconciliations/{reconciliationId:long}/suggestions", GetMatchSuggestionsAsync)
            .RequireAuthorization(PermissionKeys.TreasuryReconcile)
            .WithName("GetBankReconciliationSuggestions")
            .Produces<IReadOnlyList<BankReconciliationMatchSuggestionResponse>>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/reconciliations/{reconciliationId:long}/matches", ApplyManualMatchAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryReconcile)
            .WithName("ApplyManualReconciliationMatch")
            .Produces<BankReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/reconciliations/{reconciliationId:long}/finalize", FinalizeReconciliationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryReconcile)
            .WithName("FinalizeBankReconciliation")
            .Produces<BankReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/reconciliations/{reconciliationId:long}/reverse", ReverseReconciliationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryReconcile)
            .WithName("ReverseBankReconciliation")
            .Produces<BankReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapGet("/cheques", ListChequesAsync)
            .RequireAuthorization(PermissionKeys.TreasuryView)
            .WithName("ListCheques")
            .Produces<IReadOnlyList<ChequeResponse>>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/cheques", RegisterChequeAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryManage)
            .WithName("RegisterCheque")
            .Produces<ChequeResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/cheques/{chequeId:long}/transition", TransitionChequeAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryPost)
            .WithName("TransitionCheque")
            .Produces<ChequeResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/transfers", PostTransferAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryPost)
            .WithName("PostTreasuryTransfer")
            .Produces<TreasuryTransferResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/transfers/{transferId:long}/reverse", ReverseTransferAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryPost)
            .WithName("ReverseTreasuryTransfer")
            .Produces<TreasuryTransferResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/adjustments", PostAdjustmentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryPost)
            .WithName("PostTreasuryAdjustment")
            .Produces<TreasuryAdjustmentResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapPost("/adjustments/{adjustmentId:long}/reverse", ReverseAdjustmentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TreasuryPost)
            .WithName("ReverseTreasuryAdjustment")
            .Produces<TreasuryAdjustmentResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();

        group.MapGet("/cash-position", GetCashPositionAsync)
            .RequireAuthorization(PermissionKeys.TreasuryView)
            .WithName("GetTreasuryCashPosition")
            .Produces<TreasuryCashPositionResponse>(StatusCodes.Status200OK)
            .ProducesTreasuryProblems();
    }

    private static RouteHandlerBuilder ProducesTreasuryProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListAccountsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var accounts = await service.ListAccountsAsync(actor, cancellationToken);
                return Results.Ok(accounts.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateAccountAsync(
        CreateTreasuryAccountRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<TreasuryAccountKind>(request.Kind, out var kind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "TREASURY_INVALID_ACCOUNT_KIND",
                "Invalid treasury account kind",
                "The kind field must be a supported treasury account kind (BankAccount, Cashbox, or PettyCashFund).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateAccountAsync(
                    actor,
                    new CreateTreasuryAccountCommand(
                        request.Code ?? string.Empty,
                        request.Name ?? string.Empty,
                        kind,
                        request.GlAccountId,
                        request.CurrencyCode ?? string.Empty,
                        request.BankName,
                        request.AccountNumberOrIban,
                        request.SwiftBic,
                        request.OverdraftLimit,
                        request.ImprestLimit,
                        request.CustodianUserId),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ImportBankStatementAsync(
        ImportBankStatementRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var imported = await service.ImportBankStatementAsync(
                    actor,
                    new ImportBankStatementCommand(
                        request.TreasuryAccountId,
                        request.StatementReference ?? string.Empty,
                        request.StatementStartDate,
                        request.StatementEndDate,
                        request.OpeningBalance,
                        request.ClosingBalance,
                        request.CsvContent ?? string.Empty,
                        request.DateColumn,
                        request.DescriptionColumn,
                        request.ReferenceColumn,
                        request.DebitColumn,
                        request.CreditColumn,
                        request.BalanceColumn),
                    cancellationToken);
                return Results.Ok(ToResponse(imported));
            });
    }

    private static async Task<IResult> StartReconciliationAsync(
        StartBankReconciliationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var reconciliation = await service.StartReconciliationAsync(
                    actor,
                    new StartBankReconciliationCommand(
                        request.TreasuryAccountId,
                        request.BankStatementImportId,
                        request.StatementDate),
                    cancellationToken);
                return Results.Ok(ToResponse(reconciliation));
            });
    }

    private static async Task<IResult> GetReconciliationAsync(
        long reconciliationId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var reconciliation = await service.GetReconciliationAsync(
                    actor,
                    reconciliationId,
                    cancellationToken);
                return reconciliation is null
                    ? ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        TreasuryService.ReconciliationNotFoundErrorCode,
                        "Bank reconciliation not found",
                        $"Bank reconciliation {reconciliationId} was not found.")
                    : Results.Ok(ToResponse(reconciliation));
            });
    }

    private static async Task<IResult> GetMatchSuggestionsAsync(
        long reconciliationId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var suggestions = await service.GetMatchSuggestionsAsync(
                    actor,
                    reconciliationId,
                    cancellationToken);
                return Results.Ok(suggestions.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> ApplyManualMatchAsync(
        long reconciliationId,
        ManualReconciliationMatchRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var reconciliation = await service.ApplyManualMatchAsync(
                    actor,
                    new ApplyManualReconciliationMatchCommand(
                        reconciliationId,
                        request.BankStatementLineId,
                        request.JournalEntryLineIds ?? [],
                        request.Evidence),
                    cancellationToken);
                return Results.Ok(ToResponse(reconciliation));
            });
    }

    private static async Task<IResult> FinalizeReconciliationAsync(
        long reconciliationId,
        FinalizeBankReconciliationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var reconciliation = await service.FinalizeReconciliationAsync(
                    actor,
                    new FinalizeBankReconciliationCommand(
                        reconciliationId,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reconciliation));
            });
    }

    private static async Task<IResult> ReverseReconciliationAsync(
        long reconciliationId,
        ReverseBankReconciliationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var reconciliation = await service.ReverseReconciliationAsync(
                    actor,
                    new ReverseBankReconciliationCommand(
                        reconciliationId,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(reconciliation));
            });
    }

    private static async Task<IResult> ListChequesAsync(
        long? treasuryAccountId,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        ChequeStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum<ChequeStatus>(status, out var validStatus))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    "TREASURY_INVALID_CHEQUE_STATUS",
                    "Invalid cheque status filter",
                    "The status query parameter must be a supported cheque status name.");
            }

            parsedStatus = validStatus;
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var cheques = await service.ListChequesAsync(
                    actor,
                    treasuryAccountId,
                    parsedStatus,
                    cancellationToken);
                return Results.Ok(cheques.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> RegisterChequeAsync(
        RegisterChequeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<ChequeDirection>(request.Direction, out var direction))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "TREASURY_INVALID_CHEQUE_DIRECTION",
                "Invalid cheque direction",
                "The direction field must be a supported cheque direction (Issued or Received).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var cheque = await service.RegisterChequeAsync(
                    actor,
                    new RegisterChequeCommand(
                        request.TreasuryAccountId,
                        direction,
                        request.ChequeNumber ?? string.Empty,
                        request.PartyId,
                        request.VoucherId,
                        request.IssueDate,
                        request.MaturityDate,
                        request.Amount,
                        request.CurrencyCode ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(cheque));
            });
    }

    private static async Task<IResult> TransitionChequeAsync(
        long chequeId,
        TransitionChequeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<ChequeStatus>(request.TargetStatus, out var targetStatus))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "TREASURY_INVALID_CHEQUE_STATUS",
                "Invalid cheque target status",
                "The targetStatus field must be a supported cheque status name.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var cheque = await service.TransitionChequeAsync(
                    actor,
                    new TransitionChequeCommand(
                        chequeId,
                        request.CommandId,
                        targetStatus,
                        request.ActionDate,
                        request.OffsetAccountId,
                        request.Reason,
                        request.ReplacementChequeNumber,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(cheque));
            });
    }

    private static async Task<IResult> PostTransferAsync(
        PostTreasuryTransferRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var transfer = await service.PostTransferAsync(
                    actor,
                    new PostTreasuryTransferCommand(
                        request.CommandId,
                        request.SourceTreasuryAccountId,
                        request.DestinationTreasuryAccountId,
                        request.TransferDate,
                        request.SourceAmount,
                        request.ExchangeRate,
                        request.Description ?? string.Empty,
                        request.DestinationExchangeRate,
                        request.FxGainLossAccountId),
                    cancellationToken);
                return Results.Ok(ToResponse(transfer));
            });
    }

    private static async Task<IResult> ReverseTransferAsync(
        long transferId,
        ReverseTreasuryDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var transfer = await service.ReverseTransferAsync(
                    actor,
                    new ReverseTreasuryTransferCommand(
                        transferId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(transfer));
            });
    }

    private static async Task<IResult> PostAdjustmentAsync(
        PostTreasuryAdjustmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<TreasuryAdjustmentKind>(request.Kind, out var kind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "TREASURY_INVALID_ADJUSTMENT_KIND",
                "Invalid treasury adjustment kind",
                "The kind field must be a supported treasury adjustment kind (BankCharge, BankInterest, or PettyCashReplenishment).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var adjustment = await service.PostAdjustmentAsync(
                    actor,
                    new PostTreasuryAdjustmentCommand(
                        request.CommandId,
                        request.TreasuryAccountId,
                        request.OffsetAccountId,
                        kind,
                        request.AdjustmentDate,
                        request.Amount,
                        request.ExchangeRate,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(adjustment));
            });
    }

    private static async Task<IResult> ReverseAdjustmentAsync(
        long adjustmentId,
        ReverseTreasuryDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var adjustment = await service.ReverseAdjustmentAsync(
                    actor,
                    new ReverseTreasuryAdjustmentCommand(
                        adjustmentId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(adjustment));
            });
    }

    private static async Task<IResult> GetCashPositionAsync(
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ITreasuryService service,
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
                var position = await service.GetCashPositionAsync(
                    actor,
                    asOfDate ?? default,
                    cancellationToken);
                return Results.Ok(ToResponse(position));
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
        catch (TreasuryDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, TreasuryService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "Treasury state conflict" : "Treasury validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                "TREASURY_RESOURCE_NOT_FOUND",
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                TreasuryService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsConflictErrorCode(string errorCode) =>
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("ALREADY_", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IMMUTABLE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("STATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.All(char.IsAsciiLetter) &&
               Enum.TryParse(trimmed, ignoreCase: true, out parsed) &&
               Enum.IsDefined(parsed);
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out TreasuryActor actor)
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

        actor = new TreasuryActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static TreasuryAccountResponse ToResponse(TreasuryAccountView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.Code,
            view.Name,
            view.Kind,
            view.GlAccountId,
            view.CurrencyCode,
            view.BankName,
            view.AccountNumberOrIban,
            view.SwiftBic,
            view.OverdraftLimit,
            view.ImprestLimit,
            view.CustodianUserId,
            view.IsActive,
            view.RowVersion);

    private static BankStatementImportResponse ToResponse(BankStatementImportView view) =>
        new(
            view.Id,
            view.TreasuryAccountId,
            view.StatementReference,
            view.FingerprintSha256,
            view.StatementStartDate,
            view.StatementEndDate,
            view.OpeningBalance,
            view.ClosingBalance,
            view.LineCount,
            view.Lines.Select(line => new BankStatementLineResponse(
                line.Id,
                line.LineNumber,
                line.BookingDate,
                line.ValueDate,
                line.Description,
                line.Reference,
                line.DebitAmount,
                line.CreditAmount,
                line.SignedAmount,
                line.Status)).ToArray());

    private static BankReconciliationMatchSuggestionResponse ToResponse(BankReconciliationMatchSuggestionView view) =>
        new(
            view.BankStatementLineId,
            view.JournalEntryLineIds,
            view.Amount,
            view.MatchKind,
            view.ConfidenceScore,
            view.Evidence);

    private static BankReconciliationResponse ToResponse(BankReconciliationView view) =>
        new(
            view.Id,
            view.TreasuryAccountId,
            view.BankStatementImportId,
            view.StatementDate,
            view.BookBalance,
            view.StatementClosingBalance,
            view.OutstandingDepositsTotal,
            view.UnpresentedChequesTotal,
            view.Difference,
            view.Status,
            view.MatchedCount,
            view.UnmatchedStatementLineCount,
            view.FinalizedAtUtc,
            view.RowVersion);

    private static ChequeResponse ToResponse(ChequeView view) =>
        new(
            view.Id,
            view.TreasuryAccountId,
            view.Direction,
            view.ChequeNumber,
            view.PartyId,
            view.VoucherId,
            view.ClearingJournalEntryId,
            view.IssueDate,
            view.MaturityDate,
            view.IsPostDated,
            view.Amount,
            view.CurrencyCode,
            view.Status,
            view.BounceReason,
            view.RowVersion);

    private static TreasuryTransferResponse ToResponse(TreasuryTransferView view) =>
        new(
            view.Id,
            view.TransferNumber,
            view.SourceTreasuryAccountId,
            view.DestinationTreasuryAccountId,
            view.TransferDate,
            view.SourceAmount,
            view.SourceCurrencyCode,
            view.ExchangeRate,
            view.BaseAmount,
            view.JournalEntryId,
            view.Status,
            view.Description,
            view.RowVersion);

    private static TreasuryAdjustmentResponse ToResponse(TreasuryAdjustmentView view) =>
        new(
            view.Id,
            view.AdjustmentNumber,
            view.TreasuryAccountId,
            view.OffsetAccountId,
            view.Kind,
            view.AdjustmentDate,
            view.Amount,
            view.CurrencyCode,
            view.ExchangeRate,
            view.BaseAmount,
            view.JournalEntryId,
            view.Status,
            view.Description,
            view.RowVersion);

    private static TreasuryCashPositionResponse ToResponse(TreasuryCashPositionView view) =>
        new(
            view.AsOfDate,
            view.BaseCurrencyCode,
            view.TotalBaseCurrencyBalance,
            view.Accounts.Select(account => new CashPositionAccountResponse(
                account.TreasuryAccountId,
                account.Code,
                account.Name,
                account.Kind,
                account.CurrencyCode,
                account.NativeBalance,
                account.BaseCurrencyBalance)).ToArray(),
            view.ForecastBuckets.Select(bucket => new CashForecastBucketResponse(
                bucket.BucketLabel,
                bucket.HorizonDays,
                bucket.ExpectedInflows,
                bucket.ExpectedOutflows,
                bucket.NetChange,
                bucket.ProjectedClosingBalance)).ToArray());
}
