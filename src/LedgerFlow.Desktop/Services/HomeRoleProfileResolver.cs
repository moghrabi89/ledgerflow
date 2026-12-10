using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public enum HomePersona
{
    General = 0,
    Accountant = 1,
    ReviewerAuditor = 2,
    Administrator = 3,
    Support = 4
}

public sealed record HomeRoleProfile(
    HomePersona Persona,
    string RoleResourceKey,
    string TitleResourceKey,
    string DescriptionResourceKey,
    IReadOnlyList<string> HighlightResourceKeys)
{
    public static HomeRoleProfile General { get; } =
        new(
            HomePersona.General,
            "ShellHomePersonaGeneral",
            "ShellHomeGeneralTitle",
            "ShellHomeGeneralDescription",
            [
                "ShellHomeGeneralHighlightServer",
                "ShellHomeGeneralHighlightWorkspaces"
            ]);
}

public sealed class HomeRoleProfileResolver
{
    private readonly IEqualityComparer<string> _permissionComparer = StringComparer.Ordinal;

    public HomeRoleProfile Resolve(AuthenticatedUserResponse? user)
    {
        if (user is null)
        {
            return HomeRoleProfile.General;
        }

        var permissions = user.Permissions.ToHashSet(_permissionComparer);

        if (HasAny(
                permissions,
                PermissionKeys.UsersManage,
                PermissionKeys.RolesManage,
                PermissionKeys.SettingsManage,
                PermissionKeys.PeriodsLock,
                PermissionKeys.PeriodsReopen))
        {
            return Profile(
                HomePersona.Administrator,
                "Administrator",
                "ShellHomeAdministratorHighlightControl",
                "ShellHomeAdministratorHighlightOperations");
        }

        if (HasAny(
                permissions,
                PermissionKeys.JournalCreate,
                PermissionKeys.JournalEditDraft,
                PermissionKeys.JournalPost,
                PermissionKeys.ReceiptCreate,
                PermissionKeys.ReceiptPost,
                PermissionKeys.PaymentCreate,
                PermissionKeys.PaymentPost,
                PermissionKeys.AccountsCreate,
                PermissionKeys.AccountsEdit,
                PermissionKeys.PartiesCreate,
                PermissionKeys.PartiesEdit))
        {
            return Profile(
                HomePersona.Accountant,
                "Accountant",
                "ShellHomeAccountantHighlightEntry",
                "ShellHomeAccountantHighlightMasterData");
        }

        if (HasAny(
                permissions,
                PermissionKeys.WorkflowDecide,
                PermissionKeys.WorkflowApproveSupervisor,
                PermissionKeys.WorkflowApproveManager,
                PermissionKeys.WorkflowOverride,
                PermissionKeys.AuditView,
                PermissionKeys.ReportsView))
        {
            return Profile(
                HomePersona.ReviewerAuditor,
                "ReviewerAuditor",
                "ShellHomeReviewerAuditorHighlightReview",
                "ShellHomeReviewerAuditorHighlightTraceability");
        }

        return Profile(
            HomePersona.Support,
            "Support",
            "ShellHomeSupportHighlightDiagnostics",
            "ShellHomeSupportHighlightTraceability");
    }

    private static HomeRoleProfile Profile(
        HomePersona persona,
        string resourceSuffix,
        params string[] highlightResourceKeys) =>
        new(
            persona,
            $"ShellHomePersona{resourceSuffix}",
            $"ShellHome{resourceSuffix}Title",
            $"ShellHome{resourceSuffix}Description",
            highlightResourceKeys);

    private static bool HasAny(
        IReadOnlySet<string> permissions,
        params string[] candidates) =>
        candidates.Any(permissions.Contains);
}
