using Microsoft.AspNetCore.Authorization;

namespace LedgerFlow.Api.Security;

public static class LedgerFlowClaimTypes
{
    public const string CompanyId = "ledgerflow:company-id";
    public const string DisplayName = "ledgerflow:display-name";
    public const string Permission = "ledgerflow:permission";
}

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } =
        string.IsNullOrWhiteSpace(permission)
            ? throw new ArgumentException("Permission is required.", nameof(permission))
            : permission;
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.HasClaim(LedgerFlowClaimTypes.Permission, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}


public static class PermissionPolicyNames
{
    public const string AuthenticatedSelfService = "Auth.SelfService";
    public const string UserRoleAdministration = "Users.Manage+Roles.Manage";
    public const string ReceiptRead = "Receipt.Read";
    public const string PaymentRead = "Payment.Read";
    public const string VoucherDraftMutation = "Voucher.DraftMutation";
    public const string VoucherPost = "Voucher.Post";
    public const string VoucherOutput = "Voucher.Output";
}

public sealed class AnyPermissionRequirement : IAuthorizationRequirement
{
    public AnyPermissionRequirement(params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        Permissions = permissions
            .Where(permission => !string.IsNullOrWhiteSpace(permission))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (Permissions.Count == 0)
        {
            throw new ArgumentException(
                "At least one permission is required.",
                nameof(permissions));
        }
    }

    public IReadOnlyList<string> Permissions { get; }
}

public sealed class AnyPermissionAuthorizationHandler
    : AuthorizationHandler<AnyPermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AnyPermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (requirement.Permissions.Any(
                permission => context.User.HasClaim(
                    LedgerFlowClaimTypes.Permission,
                    permission)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
