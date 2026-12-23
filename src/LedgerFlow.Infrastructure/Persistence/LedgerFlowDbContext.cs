using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Persistence;

public sealed class LedgerFlowDbContext(DbContextOptions<LedgerFlowDbContext> options) : DbContext(options)
{
    public DbSet<CurrencyMaster> CurrencyMasters => Set<CurrencyMaster>();
    public DbSet<ExchangeRateRecord> ExchangeRateRecords => Set<ExchangeRateRecord>();
    public DbSet<JournalLineCurrencyFact> JournalLineCurrencyFacts => Set<JournalLineCurrencyFact>();
    public DbSet<FxRevaluationRun> FxRevaluationRuns => Set<FxRevaluationRun>();
    public DbSet<FxRevaluationLine> FxRevaluationLines => Set<FxRevaluationLine>();
    public DbSet<TaxCodeRecord> TaxCodes => Set<TaxCodeRecord>();
    public DbSet<TaxRateVersionRecord> TaxRateVersions => Set<TaxRateVersionRecord>();
    public DbSet<JournalLineTaxFact> JournalLineTaxFacts => Set<JournalLineTaxFact>();
    public DbSet<TaxPeriodRecord> TaxPeriods => Set<TaxPeriodRecord>();
    public DbSet<TaxRegimeActivationRecord> TaxRegimeActivations => Set<TaxRegimeActivationRecord>();
    public DbSet<SupplierPurchasingProfileRecord> SupplierPurchasingProfiles => Set<SupplierPurchasingProfileRecord>();
    public DbSet<PurchaseRequisitionRecord> PurchaseRequisitions => Set<PurchaseRequisitionRecord>();
    public DbSet<PurchaseRequisitionLineRecord> PurchaseRequisitionLines => Set<PurchaseRequisitionLineRecord>();
    public DbSet<PurchaseOrderRecord> PurchaseOrders => Set<PurchaseOrderRecord>();
    public DbSet<PurchaseOrderLineRecord> PurchaseOrderLines => Set<PurchaseOrderLineRecord>();
    public DbSet<GoodsReceiptRecord> GoodsReceipts => Set<GoodsReceiptRecord>();
    public DbSet<GoodsReceiptLineRecord> GoodsReceiptLines => Set<GoodsReceiptLineRecord>();
    public DbSet<SupplierDocumentRecord> SupplierDocuments => Set<SupplierDocumentRecord>();
    public DbSet<SupplierDocumentLineRecord> SupplierDocumentLines => Set<SupplierDocumentLineRecord>();
    public DbSet<SupplierSettlementAllocationRecord> SupplierSettlementAllocations => Set<SupplierSettlementAllocationRecord>();
    public DbSet<CustomerSalesProfileRecord> CustomerSalesProfiles => Set<CustomerSalesProfileRecord>();
    public DbSet<SalesQuotation> SalesQuotations => Set<SalesQuotation>();
    public DbSet<SalesQuotationLine> SalesQuotationLines => Set<SalesQuotationLine>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<CustomerDocument> CustomerDocuments => Set<CustomerDocument>();
    public DbSet<CustomerDocumentLine> CustomerDocumentLines => Set<CustomerDocumentLine>();
    public DbSet<CustomerSettlementAllocation> CustomerSettlementAllocations => Set<CustomerSettlementAllocation>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
    public DbSet<ApplicationRelease> ApplicationReleases => Set<ApplicationRelease>();
    public DbSet<CommandExecution> CommandExecutions => Set<CommandExecution>();
    public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
    public DbSet<AccountingPeriod> AccountingPeriods => Set<AccountingPeriod>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<CostCenter> CostCenters => Set<CostCenter>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<ProjectDimension> Projects => Set<ProjectDimension>();
    public DbSet<ProfitCenter> ProfitCenters => Set<ProfitCenter>();
    public DbSet<DimensionPolicy> DimensionPolicies => Set<DimensionPolicy>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherLine> VoucherLines => Set<VoucherLine>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<SourceDocumentReference> SourceDocumentReferences => Set<SourceDocumentReference>();
    public DbSet<ApplicationUser> Users => Set<ApplicationUser>();
    public DbSet<SecurityRole> Roles => Set<SecurityRole>();
    public DbSet<PermissionDefinition> PermissionDefinitions => Set<PermissionDefinition>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermissionAssignment> RolePermissionAssignments => Set<RolePermissionAssignment>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<WorkflowPolicy> WorkflowPolicies => Set<WorkflowPolicy>();
    public DbSet<WorkflowApprovalRoute> WorkflowApprovalRoutes => Set<WorkflowApprovalRoute>();
    public DbSet<WorkflowApprovalRouteStep> WorkflowApprovalRouteSteps => Set<WorkflowApprovalRouteStep>();
    public DbSet<WorkflowInstance> WorkflowInstances => Set<WorkflowInstance>();
    public DbSet<WorkflowInstanceStep> WorkflowInstanceSteps => Set<WorkflowInstanceStep>();
    public DbSet<WorkflowDelegation> WorkflowDelegations => Set<WorkflowDelegation>();
    public DbSet<PrivacyRetentionPolicy> PrivacyRetentionPolicies => Set<PrivacyRetentionPolicy>();
    public DbSet<PrivacyGovernedRecord> PrivacyGovernedRecords => Set<PrivacyGovernedRecord>();
    public DbSet<PrivacyLegalHold> PrivacyLegalHolds => Set<PrivacyLegalHold>();
    public DbSet<PrivacySubjectRequest> PrivacySubjectRequests => Set<PrivacySubjectRequest>();
    public DbSet<PrivacySubjectRequestTarget> PrivacySubjectRequestTargets => Set<PrivacySubjectRequestTarget>();
    public DbSet<PrivacyNoticeVersion> PrivacyNoticeVersions => Set<PrivacyNoticeVersion>();
    public DbSet<PrivacyProcessingActivity> PrivacyProcessingActivities => Set<PrivacyProcessingActivity>();
    public DbSet<PrivacyConsentRecord> PrivacyConsentRecords => Set<PrivacyConsentRecord>();
    public DbSet<PrivacyIncident> PrivacyIncidents => Set<PrivacyIncident>();
    public DbSet<DocumentEvidence> DocumentEvidences => Set<DocumentEvidence>();
    public DbSet<DocumentEvidenceVersion> DocumentEvidenceVersions => Set<DocumentEvidenceVersion>();
    public DbSet<IntegrationInboxMessage> IntegrationInboxMessages => Set<IntegrationInboxMessage>();
    public DbSet<IntegrationOutboxMessage> IntegrationOutboxMessages => Set<IntegrationOutboxMessage>();
    public DbSet<IntegrationDeliveryAttempt> IntegrationDeliveryAttempts => Set<IntegrationDeliveryAttempt>();
    public DbSet<IntegrationAuditRecord> IntegrationAuditRecords => Set<IntegrationAuditRecord>();
    public DbSet<EInvoiceCompanyConfigurationRecord> EInvoiceCompanyConfigurations => Set<EInvoiceCompanyConfigurationRecord>();
    public DbSet<EInvoiceSubmissionRecord> EInvoiceSubmissions => Set<EInvoiceSubmissionRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.UseCollation(DatabaseTextSemantics.HumanTextCollation);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LedgerFlowDbContext).Assembly);
    }
}
