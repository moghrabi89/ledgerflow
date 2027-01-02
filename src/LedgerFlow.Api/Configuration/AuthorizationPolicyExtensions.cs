using LedgerFlow.Api.Integrations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace LedgerFlow.Api.Configuration;

public static class AuthorizationPolicyExtensions
{
    private static readonly string[] SinglePermissionPolicies =
    [
        PermissionKeys.SettingsManage,
        PermissionKeys.CurrenciesView,
        PermissionKeys.CurrenciesManage,
        PermissionKeys.FxRevaluationView,
        PermissionKeys.FxRevaluationPost,
        PermissionKeys.FxRevaluationReverse,
        PermissionKeys.TaxDocumentsPost,
        PermissionKeys.TaxDocumentsReverse,
        PermissionKeys.TaxPeriodsManage,
        PermissionKeys.TaxActivationManage,
        PermissionKeys.TaxReportsView,
        PermissionKeys.PurchasingView,
        PermissionKeys.PurchasingProfilesManage,
        PermissionKeys.PurchasingRequisitionsManage,
        PermissionKeys.PurchasingRequisitionsApprove,
        PermissionKeys.PurchasingOrdersManage,
        PermissionKeys.PurchasingOrdersApprove,
        PermissionKeys.PurchasingReceiptsRecord,
        PermissionKeys.SupplierDocumentsManage,
        PermissionKeys.SupplierDocumentsPost,
        PermissionKeys.SupplierDocumentsReverse,
        PermissionKeys.SupplierSettlementsManage,
        PermissionKeys.PayablesReportsView,
        PermissionKeys.SalesProfileView,
        PermissionKeys.SalesProfileManage,
        PermissionKeys.SalesQuotationsView,
        PermissionKeys.SalesQuotationsCreate,
        PermissionKeys.SalesQuotationsApprove,
        PermissionKeys.SalesOrdersView,
        PermissionKeys.SalesOrdersCreate,
        PermissionKeys.SalesOrdersApprove,
        PermissionKeys.SalesDocumentsView,
        PermissionKeys.SalesDocumentsCreate,
        PermissionKeys.SalesDocumentsPost,
        PermissionKeys.SalesDocumentsReverse,
        PermissionKeys.SalesSettlementsManage,
        PermissionKeys.SalesAgingView,
        PermissionKeys.UsersManage,
        PermissionKeys.RolesManage,
        PermissionKeys.AuditView,
        PermissionKeys.AuditSeal,
        PermissionKeys.AuditExport,
        PermissionKeys.ComplianceView,
        PermissionKeys.ComplianceManage,
        PermissionKeys.ComplianceAttest,
        PermissionKeys.PrivacyRequestsView,
        PermissionKeys.PrivacyRequestsManage,
        PermissionKeys.PrivacyGovernanceView,
        PermissionKeys.PrivacyGovernanceManage,
        PermissionKeys.DocumentsView,
        PermissionKeys.DocumentsDownload,
        PermissionKeys.DocumentsManage,
        PermissionKeys.DocumentsDelete,
        PermissionKeys.DocumentsRestricted,
        PermissionKeys.AccountsView,
        PermissionKeys.AccountsCreate,
        PermissionKeys.AccountsEdit,
        PermissionKeys.PartiesView,
        PermissionKeys.PartiesCreate,
        PermissionKeys.PartiesEdit,
        PermissionKeys.PartiesDeactivate,
        PermissionKeys.DimensionsView,
        PermissionKeys.DimensionsManage,
        PermissionKeys.PeriodsLock,
        PermissionKeys.PeriodsReopen,
        PermissionKeys.JournalView,
        PermissionKeys.JournalCreate,
        PermissionKeys.JournalEditDraft,
        PermissionKeys.JournalPost,
        PermissionKeys.ReportsView,
        PermissionKeys.ReportsPrint,
        PermissionKeys.ReportsExport,
        PermissionKeys.ReceiptCreate,
        PermissionKeys.ReceiptPost,
        PermissionKeys.ReceiptPrint,
        PermissionKeys.PaymentCreate,
        PermissionKeys.PaymentPost,
        PermissionKeys.PaymentPrint,
        PermissionKeys.WorkflowView,
        PermissionKeys.WorkflowSubmit,
        PermissionKeys.WorkflowDecide,
        PermissionKeys.WorkflowOverride,
        PermissionKeys.WorkflowDelegate,
        PermissionKeys.WorkflowManagePolicies,
        PermissionKeys.EInvoicingView,
        PermissionKeys.EInvoicingSubmit,
        PermissionKeys.EInvoicingConfigure,
        PermissionKeys.EInvoicingActivate,
        PermissionKeys.EInvoicingResubmit,
        PermissionKeys.TreasuryView,
        PermissionKeys.TreasuryManage,
        PermissionKeys.TreasuryReconcile,
        PermissionKeys.TreasuryPost,
        PermissionKeys.InventoryView,
        PermissionKeys.InventoryManage,
        PermissionKeys.InventoryTransact,
        PermissionKeys.InventoryAdjust,
        PermissionKeys.FixedAssetsView,
        PermissionKeys.FixedAssetsManage,
        PermissionKeys.FixedAssetsDepreciate,
        PermissionKeys.FixedAssetsDispose,
        PermissionKeys.ClosingView,
        PermissionKeys.ClosingManage,
        PermissionKeys.ClosingReopen,
        PermissionKeys.ClosingYearEnd,
        PermissionKeys.IfrsView,
        PermissionKeys.IfrsManagePolicies,
        PermissionKeys.IfrsManageMappings,
        PermissionKeys.IfrsActivate,
        PermissionKeys.FinancialStatementsPublish,
        PermissionKeys.BudgetingView,
        PermissionKeys.BudgetingManage,
        PermissionKeys.BudgetingApprove,
        PermissionKeys.BudgetingLock,
        PermissionKeys.PayrollView,
        PermissionKeys.PayrollEmployeesManage,
        PermissionKeys.PayrollRulesManage,
        PermissionKeys.PayrollActivationManage,
        PermissionKeys.PayrollRunsManage,
        PermissionKeys.PayrollRunsApprove,
        PermissionKeys.PayrollRunsPost,
        PermissionKeys.PayrollRunsReverse,
        PermissionKeys.AnalyticsView,
        PermissionKeys.AnalyticsManage,
        PermissionKeys.AnalyticsExport,
        PermissionKeys.OperationsView,
        PermissionKeys.OperationsManage,
        PermissionKeys.OperationsDiagnosticsExport
    ];

    public static IServiceCollection AddLedgerFlowAuthenticationAndAuthorization(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddAuthentication(OpaqueBearerAuthenticationDefaults.Scheme)
            .AddScheme<AuthenticationSchemeOptions, OpaqueBearerAuthenticationHandler>(
                OpaqueBearerAuthenticationDefaults.Scheme,
                _ => { })
            .AddScheme<AuthenticationSchemeOptions, IntegrationWebhookAuthenticationHandler>(
                IntegrationWebhookAuthenticationDefaults.Scheme,
                _ => { });

        var fallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        var authorization = services.AddAuthorizationBuilder()
            .SetFallbackPolicy(fallbackPolicy)
            .AddPolicy(
                PermissionPolicyNames.AuthenticatedSelfService,
                policy => policy.RequireAuthenticatedUser())
            .AddPolicy(
                IntegrationWebhookAuthenticationDefaults.Policy,
                policy =>
                {
                    policy.AuthenticationSchemes.Add(
                        IntegrationWebhookAuthenticationDefaults.Scheme);
                    policy.RequireAuthenticatedUser();
                })
            .AddPolicy(
                PermissionPolicyNames.UserRoleAdministration,
                policy =>
                {
                    policy.AddRequirements(new PermissionRequirement(PermissionKeys.UsersManage));
                    policy.AddRequirements(new PermissionRequirement(PermissionKeys.RolesManage));
                })
            .AddPolicy(
                PermissionPolicyNames.ReceiptRead,
                policy => policy.AddRequirements(new AnyPermissionRequirement(
                    PermissionKeys.ReceiptCreate,
                    PermissionKeys.ReceiptPost,
                    PermissionKeys.ReceiptPrint)))
            .AddPolicy(
                PermissionPolicyNames.PaymentRead,
                policy => policy.AddRequirements(new AnyPermissionRequirement(
                    PermissionKeys.PaymentCreate,
                    PermissionKeys.PaymentPost,
                    PermissionKeys.PaymentPrint)))
            .AddPolicy(
                PermissionPolicyNames.VoucherDraftMutation,
                policy => policy.AddRequirements(new AnyPermissionRequirement(
                    PermissionKeys.ReceiptCreate,
                    PermissionKeys.PaymentCreate)))
            .AddPolicy(
                PermissionPolicyNames.VoucherPost,
                policy => policy.AddRequirements(new AnyPermissionRequirement(
                    PermissionKeys.ReceiptPost,
                    PermissionKeys.PaymentPost)))
            .AddPolicy(
                PermissionPolicyNames.VoucherOutput,
                policy => policy.AddRequirements(new AnyPermissionRequirement(
                    PermissionKeys.ReceiptPrint,
                    PermissionKeys.PaymentPrint)));

        foreach (var permissionKey in SinglePermissionPolicies)
        {
            var captured = permissionKey;
            authorization.AddPolicy(
                captured,
                policy => policy.AddRequirements(new PermissionRequirement(captured)));
        }

        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();

        return services;
    }
}
