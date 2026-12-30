namespace LedgerFlow.Application.Security;

public static class PermissionKeys
{
    public const string SettingsManage = "Settings.Manage";
    public const string CurrenciesView = "Currencies.View";
    public const string CurrenciesManage = "Currencies.Manage";
    public const string FxRevaluationView = "Fx.Revaluation.View";
    public const string FxRevaluationPost = "Fx.Revaluation.Post";
    public const string FxRevaluationReverse = "Fx.Revaluation.Reverse";
    public const string TaxDocumentsPost = "Tax.Documents.Post";
    public const string TaxDocumentsReverse = "Tax.Documents.Reverse";
    public const string TaxPeriodsManage = "Tax.Periods.Manage";
    public const string TaxActivationManage = "Tax.Activation.Manage";
    public const string TaxReportsView = "Tax.Reports.View";
    public const string PurchasingView = "Purchasing.View";
    public const string PurchasingProfilesManage = "Purchasing.Profiles.Manage";
    public const string PurchasingRequisitionsManage = "Purchasing.Requisitions.Manage";
    public const string PurchasingRequisitionsApprove = "Purchasing.Requisitions.Approve";
    public const string PurchasingOrdersManage = "Purchasing.Orders.Manage";
    public const string PurchasingOrdersApprove = "Purchasing.Orders.Approve";
    public const string PurchasingReceiptsRecord = "Purchasing.Receipts.Record";
    public const string SupplierDocumentsManage = "Purchasing.SupplierDocuments.Manage";
    public const string SupplierDocumentsPost = "Purchasing.SupplierDocuments.Post";
    public const string SupplierDocumentsReverse = "Purchasing.SupplierDocuments.Reverse";
    public const string SupplierSettlementsManage = "Purchasing.Settlements.Manage";
    public const string PayablesReportsView = "Purchasing.Payables.View";
    public const string SalesProfileView = "Sales.Profile.View";
    public const string SalesProfileManage = "Sales.Profile.Manage";
    public const string SalesQuotationsView = "Sales.Quotations.View";
    public const string SalesQuotationsCreate = "Sales.Quotations.Create";
    public const string SalesQuotationsApprove = "Sales.Quotations.Approve";
    public const string SalesOrdersView = "Sales.Orders.View";
    public const string SalesOrdersCreate = "Sales.Orders.Create";
    public const string SalesOrdersApprove = "Sales.Orders.Approve";
    public const string SalesDocumentsView = "Sales.Documents.View";
    public const string SalesDocumentsCreate = "Sales.Documents.Create";
    public const string SalesDocumentsPost = "Sales.Documents.Post";
    public const string SalesDocumentsReverse = "Sales.Documents.Reverse";
    public const string SalesSettlementsManage = "Sales.Settlements.Manage";
    public const string SalesAgingView = "Sales.Aging.View";
    public const string UsersManage = "Users.Manage";
    public const string RolesManage = "Roles.Manage";
    public const string AuditView = "Audit.View";
    public const string AuditSeal = "Audit.Seal";
    public const string AuditExport = "Audit.Export";
    public const string ComplianceView = "Compliance.View";
    public const string ComplianceManage = "Compliance.Manage";
    public const string ComplianceAttest = "Compliance.Attest";
    public const string PrivacyRequestsView = "Privacy.Requests.View";
    public const string PrivacyRequestsManage = "Privacy.Requests.Manage";
    public const string PrivacyGovernanceView = "Privacy.Governance.View";
    public const string PrivacyGovernanceManage = "Privacy.Governance.Manage";
    public const string DocumentsView = "Documents.View";
    public const string DocumentsDownload = "Documents.Download";
    public const string DocumentsManage = "Documents.Manage";
    public const string DocumentsDelete = "Documents.Delete";
    public const string DocumentsRestricted = "Documents.Restricted";
    public const string AccountsView = "Accounts.View";
    public const string AccountsCreate = "Accounts.Create";
    public const string AccountsEdit = "Accounts.Edit";
    public const string PartiesView = "Parties.View";
    public const string PartiesCreate = "Parties.Create";
    public const string PartiesEdit = "Parties.Edit";
    public const string PartiesDeactivate = "Parties.Deactivate";
    public const string DimensionsView = "Dimensions.View";
    public const string DimensionsManage = "Dimensions.Manage";
    public const string PeriodsLock = "Periods.Lock";
    public const string PeriodsReopen = "Periods.Reopen";
    public const string JournalView = "Journal.View";
    public const string JournalCreate = "Journal.Create";
    public const string JournalEditDraft = "Journal.EditDraft";
    public const string JournalPost = "Journal.Post";
    public const string ReportsView = "Reports.View";
    public const string ReportsPrint = "Reports.Print";
    public const string ReportsExport = "Reports.Export";
    public const string ReceiptCreate = "Receipt.Create";
    public const string ReceiptPost = "Receipt.Post";
    public const string ReceiptPrint = "Receipt.Print";
    public const string PaymentCreate = "Payment.Create";
    public const string PaymentPost = "Payment.Post";
    public const string PaymentPrint = "Payment.Print";
    public const string WorkflowView = "Workflow.View";
    public const string WorkflowSubmit = "Workflow.Submit";
    public const string WorkflowDecide = "Workflow.Decide";
    public const string WorkflowOverride = "Workflow.Override";
    public const string WorkflowDelegate = "Workflow.Delegate";
    public const string WorkflowManagePolicies = "Workflow.ManagePolicies";
    public const string WorkflowApproveSupervisor = "Workflow.Approve.Supervisor";
    public const string WorkflowApproveManager = "Workflow.Approve.Manager";
    public const string EInvoicingView = "EInvoicing.View";
    public const string EInvoicingSubmit = "EInvoicing.Submit";
    public const string EInvoicingConfigure = "EInvoicing.Configure";
    public const string EInvoicingActivate = "EInvoicing.Activate";
    public const string EInvoicingResubmit = "EInvoicing.Resubmit";
    public const string TreasuryView = "Treasury.View";
    public const string TreasuryManage = "Treasury.Manage";
    public const string TreasuryReconcile = "Treasury.Reconcile";
    public const string TreasuryPost = "Treasury.Post";
    public const string InventoryView = "Inventory.View";
    public const string InventoryManage = "Inventory.Manage";
    public const string InventoryTransact = "Inventory.Transact";
    public const string InventoryAdjust = "Inventory.Adjust";
    public const string FixedAssetsView = "FixedAssets.View";
    public const string FixedAssetsManage = "FixedAssets.Manage";
    public const string FixedAssetsDepreciate = "FixedAssets.Depreciate";
    public const string FixedAssetsDispose = "FixedAssets.Dispose";
    public const string ClosingView = "Closing.View";
    public const string ClosingManage = "Closing.Manage";
    public const string ClosingReopen = "Closing.Reopen";
    public const string ClosingYearEnd = "Closing.YearEnd";
    public const string IfrsView = "Ifrs.View";
    public const string IfrsManagePolicies = "Ifrs.ManagePolicies";
    public const string IfrsManageMappings = "Ifrs.ManageMappings";
    public const string IfrsActivate = "Ifrs.Activate";
    public const string FinancialStatementsPublish = "FinancialStatements.Publish";
    public const string BudgetingView = "Budgeting.View";
    public const string BudgetingManage = "Budgeting.Manage";
    public const string BudgetingApprove = "Budgeting.Approve";
    public const string BudgetingLock = "Budgeting.Lock";
    public const string PayrollView = "Payroll.View";
    public const string PayrollEmployeesManage = "Payroll.Employees.Manage";
    public const string PayrollRulesManage = "Payroll.Rules.Manage";
    public const string PayrollActivationManage = "Payroll.Activation.Manage";
    public const string PayrollRunsManage = "Payroll.Runs.Manage";
    public const string PayrollRunsApprove = "Payroll.Runs.Approve";
    public const string PayrollRunsPost = "Payroll.Runs.Post";
    public const string PayrollRunsReverse = "Payroll.Runs.Reverse";
    public const string AnalyticsView = "Analytics.View";
    public const string AnalyticsManage = "Analytics.Manage";
    public const string AnalyticsExport = "Analytics.Export";
    public const string OperationsView = "Operations.View";
    public const string OperationsManage = "Operations.Manage";
    public const string OperationsDiagnosticsExport = "Operations.Diagnostics.Export";

    public static IReadOnlyList<string> All { get; } =
    [
        SettingsManage,
        CurrenciesView,
        CurrenciesManage,
        FxRevaluationView,
        FxRevaluationPost,
        FxRevaluationReverse,
        TaxDocumentsPost,
        TaxDocumentsReverse,
        TaxPeriodsManage,
        TaxActivationManage,
        TaxReportsView,
        PurchasingView,
        PurchasingProfilesManage,
        PurchasingRequisitionsManage,
        PurchasingRequisitionsApprove,
        PurchasingOrdersManage,
        PurchasingOrdersApprove,
        PurchasingReceiptsRecord,
        SupplierDocumentsManage,
        SupplierDocumentsPost,
        SupplierDocumentsReverse,
        SupplierSettlementsManage,
        PayablesReportsView,
        SalesProfileView,
        SalesProfileManage,
        SalesQuotationsView,
        SalesQuotationsCreate,
        SalesQuotationsApprove,
        SalesOrdersView,
        SalesOrdersCreate,
        SalesOrdersApprove,
        SalesDocumentsView,
        SalesDocumentsCreate,
        SalesDocumentsPost,
        SalesDocumentsReverse,
        SalesSettlementsManage,
        SalesAgingView,
        UsersManage,
        RolesManage,
        AuditView,
        AuditSeal,
        AuditExport,
        ComplianceView,
        ComplianceManage,
        ComplianceAttest,
        PrivacyRequestsView,
        PrivacyRequestsManage,
        PrivacyGovernanceView,
        PrivacyGovernanceManage,
        DocumentsView,
        DocumentsDownload,
        DocumentsManage,
        DocumentsDelete,
        DocumentsRestricted,
        AccountsView,
        AccountsCreate,
        AccountsEdit,
        PartiesView,
        PartiesCreate,
        PartiesEdit,
        PartiesDeactivate,
        DimensionsView,
        DimensionsManage,
        PeriodsLock,
        PeriodsReopen,
        JournalView,
        JournalCreate,
        JournalEditDraft,
        JournalPost,
        ReportsView,
        ReportsPrint,
        ReportsExport,
        ReceiptCreate,
        ReceiptPost,
        ReceiptPrint,
        PaymentCreate,
        PaymentPost,
        PaymentPrint,
        WorkflowView,
        WorkflowSubmit,
        WorkflowDecide,
        WorkflowOverride,
        WorkflowDelegate,
        WorkflowManagePolicies,
        WorkflowApproveSupervisor,
        WorkflowApproveManager,
        EInvoicingView,
        EInvoicingSubmit,
        EInvoicingConfigure,
        EInvoicingActivate,
        EInvoicingResubmit,
        TreasuryView,
        TreasuryManage,
        TreasuryReconcile,
        TreasuryPost,
        InventoryView,
        InventoryManage,
        InventoryTransact,
        InventoryAdjust,
        FixedAssetsView,
        FixedAssetsManage,
        FixedAssetsDepreciate,
        FixedAssetsDispose,
        ClosingView,
        ClosingManage,
        ClosingReopen,
        ClosingYearEnd,
        IfrsView,
        IfrsManagePolicies,
        IfrsManageMappings,
        IfrsActivate,
        FinancialStatementsPublish,
        BudgetingView,
        BudgetingManage,
        BudgetingApprove,
        BudgetingLock,
        PayrollView,
        PayrollEmployeesManage,
        PayrollRulesManage,
        PayrollActivationManage,
        PayrollRunsManage,
        PayrollRunsApprove,
        PayrollRunsPost,
        PayrollRunsReverse,
        AnalyticsView,
        AnalyticsManage,
        AnalyticsExport,
        OperationsView,
        OperationsManage,
        OperationsDiagnosticsExport
    ];
}

public sealed record SecurityUser(
    long Id,
    long CompanyId,
    string Username,
    string DisplayName,
    string PasswordHash,
    bool IsActive,
    int FailedAccessCount,
    DateTime? LockoutEndUtc,
    IReadOnlyList<string> Permissions);

public sealed record AuthenticationFailureState(
    int FailedAccessCount,
    DateTime? LockoutEndUtc,
    bool BecameLocked);

public sealed record SecurityAuditEntry(
    long CompanyId,
    long? UserId,
    string EventType,
    string EntityType,
    long? EntityId,
    DateTime OccurredAtUtc,
    string? ClientMachine,
    Guid CorrelationId,
    string? Reason);

public interface IUserIdentityStore
{
    Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken);

    Task<SecurityUser?> FindByUsernameAsync(
        string username,
        string? companyCode,
        CancellationToken cancellationToken) =>
        FindByUsernameAsync(username, cancellationToken);

    Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken);

    Task<AuthenticationFailureState> RecordFailedLoginAsync(
        long userId,
        int maxFailedAccessAttempts,
        TimeSpan lockoutDuration,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken);

    Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken);

    Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken);
}

public enum PasswordVerificationOutcome
{
    Failed = 0,
    Success = 1,
    SuccessRehashNeeded = 2
}

public interface IPasswordHashService
{
    string DummyHash { get; }

    string HashPassword(string password);

    PasswordVerificationOutcome VerifyHashedPassword(string hashedPassword, string providedPassword);
}
