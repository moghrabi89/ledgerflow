using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Api.Accounting;

public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/accounts", SearchAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsView)
            .WithName("SearchAccounts")
            .Produces<PagedAccountResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        endpoints.MapGet("/api/v1/accounts/tree", TreeAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsView)
            .WithName("AccountTree")
            .Produces<IReadOnlyList<AccountTreeNodeResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapGet("/api/v1/accounts/{id:long}", GetAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsView)
            .WithName("AccountById")
            .Produces<AccountResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPost("/api/v1/accounts", CreateAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsCreate)
            .WithName("CreateAccount")
            .Produces<AccountResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPut("/api/v1/accounts/{id:long}", UpdateAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsEdit)
            .WithName("UpdateAccount")
            .Produces<AccountResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/accounts/{id:long}/deactivate", DeactivateAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsEdit)
            .WithName("DeactivateAccount")
            .Produces<AccountResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/accounts/{id:long}/reactivate", ReactivateAsync)
            .WithTags("Accounts")
            .RequireAuthorization(PermissionKeys.AccountsEdit)
            .WithName("ReactivateAccount")
            .Produces<AccountResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> SearchAsync(
        string? search,
        bool? postingOnly,
        bool? activeOnly,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.SearchAsync(
            actor,
            new AccountSearchCriteria(
                search,
                postingOnly ?? false,
                activeOnly ?? false,
                page ?? 1,
                pageSize ?? 100),
            cancellationToken);

        return result.Status switch
        {
            AccountOperationStatus.Success when result.Value is not null =>
                Results.Ok(new PagedAccountResponse(
                    result.Value.Items.Select(ToResponse).ToArray(),
                    result.Value.Page,
                    result.Value.PageSize,
                    result.Value.TotalCount)),
            AccountOperationStatus.Forbidden => PermissionDenied(httpContext),
            AccountOperationStatus.ValidationFailed => ValidationFailed(httpContext, result.Errors),
            _ => throw new InvalidOperationException("Unknown account search result.")
        };
    }

    private static async Task<IResult> TreeAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetTreeAsync(actor, cancellationToken);

        return result.Status switch
        {
            AccountOperationStatus.Success when result.Value is not null =>
                Results.Ok(result.Value.Select(ToResponse).ToArray()),
            AccountOperationStatus.Forbidden => PermissionDenied(httpContext),
            AccountOperationStatus.IntegrityFault => Problem(
                httpContext,
                StatusCodes.Status409Conflict,
                "ACCOUNT_HIERARCHY_INVALID",
                "Account hierarchy invalid",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown account tree result.")
        };
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetAsync(actor, id, cancellationToken);

        return result.Status switch
        {
            AccountOperationStatus.Success when result.Value is not null =>
                Results.Ok(ToResponse(result.Value)),
            AccountOperationStatus.NotFound => NotFound(httpContext),
            AccountOperationStatus.Forbidden => PermissionDenied(httpContext),
            _ => throw new InvalidOperationException("Unknown account query result.")
        };
    }

    private static async Task<IResult> CreateAsync(
        CreateAccountRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryDefinition(request, out var command, out var parseErrors))
        {
            return ValidationFailed(httpContext, parseErrors);
        }

        var result = await service.CreateAsync(actor, command, cancellationToken);
        if (result.Status == AccountOperationStatus.Success && result.Account is not null)
        {
            var response = ToResponse(result.Account);
            return Results.Created($"/api/v1/accounts/{response.Id}", response);
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> UpdateAsync(
        long id,
        UpdateAccountRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(
                httpContext,
                ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        if (!TryDefinition(request, rowVersion, out var command, out var parseErrors))
        {
            return ValidationFailed(httpContext, parseErrors);
        }

        var result = await service.UpdateAsync(actor, id, command, cancellationToken);
        return result.Status == AccountOperationStatus.Success && result.Account is not null
            ? Results.Ok(ToResponse(result.Account))
            : WriteFailure(httpContext, result);
    }

    private static Task<IResult> DeactivateAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangeActiveStateAsync(id, false, principal, httpContext, service, timeProvider, cancellationToken);

    private static Task<IResult> ReactivateAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangeActiveStateAsync(id, true, principal, httpContext, service, timeProvider, cancellationToken);

    private static async Task<IResult> ChangeActiveStateAsync(
        long id,
        bool isActive,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = isActive
            ? await service.ReactivateAsync(actor, id, cancellationToken)
            : await service.DeactivateAsync(actor, id, cancellationToken);

        return result.Status == AccountOperationStatus.Success && result.Account is not null
            ? Results.Ok(ToResponse(result.Account))
            : WriteFailure(httpContext, result);
    }

    private static IResult WriteFailure(HttpContext context, AccountWriteResult result) =>
        result.Status switch
        {
            AccountOperationStatus.Forbidden => PermissionDenied(context),
            AccountOperationStatus.NotFound => NotFound(context),
            AccountOperationStatus.ValidationFailed => ValidationFailed(context, result.Errors),
            AccountOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The account changed after it was loaded. Reload it and retry."),
            AccountOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "ACCOUNT_CODE_CONFLICT",
                "Account code conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown account write result.")
        };

    private static bool TryDefinition(
        CreateAccountRequest request,
        out CreateAccountCommand command,
        out IReadOnlyList<string> errors)
    {
        var parseErrors = ParseEnums(
            request.AccountClass,
            request.NormalBalance,
            request.PartyRoleRequirement,
            request.ControlAccountType,
            out var accountClass,
            out var normalBalance,
            out var partyRole,
            out var controlType);

        command = new CreateAccountCommand(
            request.Code ?? string.Empty,
            request.NameEn ?? string.Empty,
            request.NameAr,
            request.ParentAccountId,
            accountClass,
            normalBalance,
            request.IsPostingAccount,
            request.RequiresParty,
            partyRole,
            request.IsCashAccount,
            request.IsBankAccount,
            request.IsControlAccount,
            controlType);
        errors = parseErrors;
        return errors.Count == 0;
    }

    private static bool TryDefinition(
        UpdateAccountRequest request,
        byte[] rowVersion,
        out UpdateAccountCommand command,
        out IReadOnlyList<string> errors)
    {
        var parseErrors = ParseEnums(
            request.AccountClass,
            request.NormalBalance,
            request.PartyRoleRequirement,
            request.ControlAccountType,
            out var accountClass,
            out var normalBalance,
            out var partyRole,
            out var controlType);

        command = new UpdateAccountCommand(
            request.Code ?? string.Empty,
            request.NameEn ?? string.Empty,
            request.NameAr,
            request.ParentAccountId,
            accountClass,
            normalBalance,
            request.IsPostingAccount,
            request.RequiresParty,
            partyRole,
            request.IsCashAccount,
            request.IsBankAccount,
            request.IsControlAccount,
            controlType,
            rowVersion);
        errors = parseErrors;
        return errors.Count == 0;
    }

    private static List<string> ParseEnums(
        string? accountClassValue,
        string? normalBalanceValue,
        string? partyRoleValue,
        string? controlTypeValue,
        out AccountClass accountClass,
        out NormalBalance normalBalance,
        out PartyRoleRequirement partyRole,
        out ControlAccountType controlType)
    {
        var errors = new List<string>();

        if (!Enum.TryParse(accountClassValue, true, out accountClass) || !Enum.IsDefined(accountClass))
        {
            errors.Add("AccountClass is invalid.");
        }

        if (!Enum.TryParse(normalBalanceValue, true, out normalBalance) || !Enum.IsDefined(normalBalance))
        {
            errors.Add("NormalBalance is invalid.");
        }

        if (!Enum.TryParse(partyRoleValue, true, out partyRole) || !Enum.IsDefined(partyRole))
        {
            errors.Add("PartyRoleRequirement is invalid.");
        }

        if (!Enum.TryParse(controlTypeValue, true, out controlType) || !Enum.IsDefined(controlType))
        {
            errors.Add("ControlAccountType is invalid.");
        }

        return errors;
    }

    private static AccountResponse ToResponse(AccountSnapshot account) =>
        new(
            account.Id,
            account.Code,
            account.NameEn,
            account.NameAr,
            account.ParentAccountId,
            account.AccountClass.ToString(),
            account.NormalBalance.ToString(),
            account.IsPostingAccount,
            account.IsActive,
            account.RequiresParty,
            account.PartyRoleRequirement.ToString(),
            account.IsCashAccount,
            account.IsBankAccount,
            account.IsControlAccount,
            account.ControlAccountType.ToString(),
            Convert.ToBase64String(account.RowVersion));

    private static AccountTreeNodeResponse ToResponse(AccountTreeNode node) =>
        new(
            ToResponse(node.Account),
            node.Children.Select(ToResponse).ToArray());

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out AccountActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new AccountActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();

    private static bool TryDecodeRowVersion(string? value, out byte[] rowVersion)
    {
        try
        {
            rowVersion = Convert.FromBase64String(value ?? string.Empty);
            return rowVersion.Length == 8;
        }
        catch (FormatException)
        {
            rowVersion = [];
            return false;
        }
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
            "The authenticated user is not permitted to perform this operation.");

    private static IResult NotFound(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            "RESOURCE_NOT_FOUND",
            "Account not found",
            "The account is not available in the authenticated company.");

    private static IResult ValidationFailed(HttpContext context, IReadOnlyList<string> errors) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            string.Join(" ", errors),
            errors);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
