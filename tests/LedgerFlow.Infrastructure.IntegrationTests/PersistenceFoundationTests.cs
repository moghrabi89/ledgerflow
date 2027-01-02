using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PersistenceFoundationTests
{
    private const string ExpectedSqlServerVersion = "17.0.5065.9";
    private const string InitialMigrationId = "20261206102910_InitialLedgerSchema";
    private const string IntegrityMigrationId = "20261206110000_AddPersistenceIntegrityGuards";
    private const string DimensionMigrationId = "20261208133015_AddOrganizationalDimensions";
    private const string WorkflowMigrationId = "20261208192309_AddWorkflowApprovalFoundation";
    private const string PartyApprovalMigrationId = "20261208205848_AddPartyApprovalState";
    private const string PrivacyGovernanceMigrationId = "20261209174500_AddPrivacyGovernancePersistence";
    private const string PrivacySubjectRequestMigrationId = "20261209190000_AddPrivacySubjectRequestWorkflow";
    private const string PrivacyProcessingGovernanceMigrationId = "20261209193000_AddPrivacyProcessingGovernanceRegistry";
    private const string PrivacyOperationalAssuranceMigrationId = "20261209200000_AddPrivacyOperationalAssurance";
    private const string DocumentEvidenceMigrationId = "20261209213000_AddDocumentEvidencePersistence";
    private const string DocumentEvidenceAssuranceMigrationId = "20261209235000_AddDocumentEvidenceAssurance";
    private const string CompanyPresentationMigrationId = "20261210110000_AddCompanyPresentationSettings";
    private const string IntegrationPersistenceMigrationId = "20261210144500_AddIntegrationPersistenceFoundation";
    private const string CurrencyPersistenceMigrationId = "20261211183000_AddCurrencyPersistenceFoundation";
    private const string FxRevaluationMigrationId = "20261211210000_AddFxRevaluationLifecycle";
    private const string TaxRulesMigrationId = "20261215090000_AddTaxRulesPersistence";
    private const string TaxDocumentMigrationId = "20261215120000_AddTaxDocumentPosting";
    private const string TaxComplianceMigrationId = "20261215180000_AddTaxComplianceControls";
    private const string PurchasingSourceMigrationId = "20261216090000_AddPurchasingSourcePersistence";
    private const string FinancialImmutabilityGuardsMigrationId = "20261216125454_AddFinancialImmutabilityGuards";
    private const string SalesSourceMigrationId = "20261217072830_AddSalesSourcePersistence";
    private const string JordanEInvoicingMigrationId = "20261217125928_AddJordanEInvoicingPersistence";
    private const string CashAndTreasuryMigrationId = "20261226124156_AddCashAndTreasuryPersistence";
    private const string InventoryMigrationId = "20261227062959_AddInventoryAndWarehousingPersistence";
    private const string FixedAssetsMigrationId = "20261227073532_AddFixedAssetsPersistence";
    private const string PeriodAndYearEndClosingMigrationId = "20261227115018_AddPeriodAndYearEndClosingPersistence";
    private const string IfrsAccountingReadinessMigrationId = "20261227133801_AddIfrsAccountingReadinessPersistence";
    private const string FinancialStatementsMigrationId = "20261228063402_AddFinancialStatementsPersistence";
    private const string ComprehensiveFinancialImmutabilityHardeningMigrationId = "20261228090841_AddComprehensiveFinancialImmutabilityHardening";
    private const string BudgetingAndForecastingMigrationId = "20261229064635_AddBudgetingAndForecastingPersistence";
    private const string PayrollAndEmployeeAccountingMigrationId = "20261229104337_AddPayrollAndEmployeeAccountingPersistence";
    private const string AdvancedAuditAndComplianceMigrationId = "20261229132323_AddAdvancedAuditAndCompliancePersistence";
    private const string ReportingAndBusinessIntelligenceMigrationId = "20261230063620_AddReportingAndBusinessIntelligencePersistence";
    private const string EnterpriseOperationsMigrationId = "20261230080905_AddEnterpriseOperationsPersistence";
    private const string FinalPersistenceImmutabilityHardeningMigrationId = "20261230112207_AddFinalPersistenceImmutabilityHardening";
    private const string GovernanceImmutabilityTriggersHardeningMigrationId = "20261230132000_AddGovernanceImmutabilityTriggersHardening";
    private const string AdvancedIfrsExtensionsMigrationId = "20261230150207_AddAdvancedIfrsExtensionsPersistence";
    private const string WithholdingAndCorporateTaxMigrationId = "20261230215031_AddWithholdingAndCorporateTaxPersistence";
    private const string RuntimeRolePermissionsAndSequenceHardeningMigrationId = "20270101231428_AddRuntimeRolePermissionsAndSequenceHardening";
    private const string TaxAndDocumentIndexHardeningMigrationId = "20270102001618_AddTaxAndDocumentIndexHardening";
    private const int ExpectedTotalTriggerCount = 88;

    [Fact]
    public void CleanMigrationEnforcesThePersistenceContract()
    {
        var masterConnectionString = RequiredTestConnectionString();
        VerifySqlServerBaseline(masterConnectionString);

        var databaseName = $"LedgerFlowPersistence_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
            }

            VerifyMigrationHistory(connectionString, expectedCount: 40);
            VerifySchemaAndSecurity(connectionString);
            VerifyCollationSemantics(connectionString);
            VerifyEntityMappingsAndDatabaseConstraints(connectionString);
            VerifyDiagnostics(connectionString);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void UpgradeRollbackAndReapplyPreserveExistingData()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(InitialMigrationId);
                context.Companies.Add(new Company
                {
                    Code = "UPGRADE",
                    NameEn = "Upgrade Evidence",
                    NameAr = "دليل الترقية",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                });
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM [core].[Company] WHERE [Code] = N'UPGRADE';"));
            Assert.Equal(1, TriggerCount(connectionString));
            Assert.Equal(ExpectedTotalTriggerCount, TotalTriggerCount(connectionString));
            VerifyMigrationHistory(connectionString, expectedCount: 40);

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(InitialMigrationId);
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM [core].[Company] WHERE [Code] = N'UPGRADE';"));
            Assert.Equal(0, TriggerCount(connectionString));
            Assert.Equal(0, TotalTriggerCount(connectionString));
            VerifyMigrationHistory(connectionString, expectedCount: 1);

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM [core].[Company] WHERE [Code] = N'UPGRADE';"));
            Assert.Equal(1, TriggerCount(connectionString));
            Assert.Equal(ExpectedTotalTriggerCount, TotalTriggerCount(connectionString));
            VerifyMigrationHistory(connectionString, expectedCount: 40);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static void VerifySqlServerBaseline(string masterConnectionString)
    {
        Assert.Equal(ExpectedSqlServerVersion, ExecuteScalarString(masterConnectionString, "SELECT CONVERT(nvarchar(50), SERVERPROPERTY('ProductVersion'));"));
        Assert.Contains("Express Edition", ExecuteScalarString(masterConnectionString, "SELECT CONVERT(nvarchar(100), SERVERPROPERTY('Edition'));"), StringComparison.Ordinal);
    }

    private static void VerifyMigrationHistory(string connectionString, int expectedCount)
    {
        Assert.Equal(expectedCount, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory];"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{InitialMigrationId}';"));

        var expectedIntegrityCount = expectedCount >= 2 ? 1 : 0;
        Assert.Equal(expectedIntegrityCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{IntegrityMigrationId}';"));

        var expectedDimensionCount = expectedCount >= 3 ? 1 : 0;
        Assert.Equal(expectedDimensionCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{DimensionMigrationId}';"));

        var expectedWorkflowCount = expectedCount >= 4 ? 1 : 0;
        Assert.Equal(expectedWorkflowCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{WorkflowMigrationId}';"));

        var expectedPartyApprovalCount = expectedCount >= 5 ? 1 : 0;
        Assert.Equal(expectedPartyApprovalCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PartyApprovalMigrationId}';"));

        var expectedPrivacyGovernanceCount = expectedCount >= 6 ? 1 : 0;
        Assert.Equal(expectedPrivacyGovernanceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PrivacyGovernanceMigrationId}';"));

        var expectedPrivacySubjectRequestCount = expectedCount >= 7 ? 1 : 0;
        Assert.Equal(expectedPrivacySubjectRequestCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PrivacySubjectRequestMigrationId}';"));

        var expectedPrivacyProcessingGovernanceCount = expectedCount >= 8 ? 1 : 0;
        Assert.Equal(expectedPrivacyProcessingGovernanceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PrivacyProcessingGovernanceMigrationId}';"));

        var expectedPrivacyOperationalAssuranceCount = expectedCount >= 9 ? 1 : 0;
        Assert.Equal(expectedPrivacyOperationalAssuranceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PrivacyOperationalAssuranceMigrationId}';"));

        var expectedDocumentEvidenceCount = expectedCount >= 10 ? 1 : 0;
        Assert.Equal(expectedDocumentEvidenceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{DocumentEvidenceMigrationId}';"));

        var expectedDocumentEvidenceAssuranceCount = expectedCount >= 11 ? 1 : 0;
        Assert.Equal(expectedDocumentEvidenceAssuranceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{DocumentEvidenceAssuranceMigrationId}';"));

        var expectedCompanyPresentationCount = expectedCount >= 12 ? 1 : 0;
        Assert.Equal(expectedCompanyPresentationCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{CompanyPresentationMigrationId}';"));

        var expectedIntegrationPersistenceCount = expectedCount >= 13 ? 1 : 0;
        Assert.Equal(expectedIntegrationPersistenceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{IntegrationPersistenceMigrationId}';"));

        var expectedCurrencyPersistenceCount = expectedCount >= 14 ? 1 : 0;
        Assert.Equal(expectedCurrencyPersistenceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{CurrencyPersistenceMigrationId}';"));

        var expectedFxRevaluationCount = expectedCount >= 15 ? 1 : 0;
        Assert.Equal(expectedFxRevaluationCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{FxRevaluationMigrationId}';"));

        var expectedTaxRulesCount = expectedCount >= 16 ? 1 : 0;
        Assert.Equal(expectedTaxRulesCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{TaxRulesMigrationId}';"));

        var expectedTaxDocumentCount = expectedCount >= 17 ? 1 : 0;
        Assert.Equal(expectedTaxDocumentCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{TaxDocumentMigrationId}';"));

        var expectedTaxComplianceCount = expectedCount >= 18 ? 1 : 0;
        Assert.Equal(expectedTaxComplianceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{TaxComplianceMigrationId}';"));

        var expectedPurchasingSourceCount = expectedCount >= 19 ? 1 : 0;
        Assert.Equal(expectedPurchasingSourceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PurchasingSourceMigrationId}';"));

        var expectedFinancialImmutabilityCount = expectedCount >= 20 ? 1 : 0;
        Assert.Equal(expectedFinancialImmutabilityCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{FinancialImmutabilityGuardsMigrationId}';"));

        var expectedSalesSourceCount = expectedCount >= 21 ? 1 : 0;
        Assert.Equal(expectedSalesSourceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{SalesSourceMigrationId}';"));

        var expectedJordanEInvoicingCount = expectedCount >= 22 ? 1 : 0;
        Assert.Equal(expectedJordanEInvoicingCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{JordanEInvoicingMigrationId}';"));

        var expectedCashAndTreasuryCount = expectedCount >= 23 ? 1 : 0;
        Assert.Equal(expectedCashAndTreasuryCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{CashAndTreasuryMigrationId}';"));

        var expectedInventoryCount = expectedCount >= 24 ? 1 : 0;
        Assert.Equal(expectedInventoryCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{InventoryMigrationId}';"));

        var expectedFixedAssetsCount = expectedCount >= 25 ? 1 : 0;
        Assert.Equal(expectedFixedAssetsCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{FixedAssetsMigrationId}';"));

        var expectedPeriodAndYearEndClosingCount = expectedCount >= 26 ? 1 : 0;
        Assert.Equal(expectedPeriodAndYearEndClosingCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PeriodAndYearEndClosingMigrationId}';"));

        var expectedIfrsAccountingReadinessCount = expectedCount >= 27 ? 1 : 0;
        Assert.Equal(expectedIfrsAccountingReadinessCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{IfrsAccountingReadinessMigrationId}';"));

        var expectedFinancialStatementsCount = expectedCount >= 28 ? 1 : 0;
        Assert.Equal(expectedFinancialStatementsCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{FinancialStatementsMigrationId}';"));

        var expectedHardeningCount = expectedCount >= 29 ? 1 : 0;
        Assert.Equal(expectedHardeningCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{ComprehensiveFinancialImmutabilityHardeningMigrationId}';"));

        var expectedBudgetingCount = expectedCount >= 30 ? 1 : 0;
        Assert.Equal(expectedBudgetingCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{BudgetingAndForecastingMigrationId}';"));

        var expectedPayrollCount = expectedCount >= 31 ? 1 : 0;
        Assert.Equal(expectedPayrollCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{PayrollAndEmployeeAccountingMigrationId}';"));

        var expectedAdvancedAuditAndComplianceCount = expectedCount >= 32 ? 1 : 0;
        Assert.Equal(expectedAdvancedAuditAndComplianceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{AdvancedAuditAndComplianceMigrationId}';"));

        var expectedReportingAndBusinessIntelligenceCount = expectedCount >= 33 ? 1 : 0;
        Assert.Equal(expectedReportingAndBusinessIntelligenceCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{ReportingAndBusinessIntelligenceMigrationId}';"));

        var expectedEnterpriseOperationsCount = expectedCount >= 34 ? 1 : 0;
        Assert.Equal(expectedEnterpriseOperationsCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{EnterpriseOperationsMigrationId}';"));

        var expectedFinalHardeningCount = expectedCount >= 35 ? 1 : 0;
        Assert.Equal(expectedFinalHardeningCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{FinalPersistenceImmutabilityHardeningMigrationId}';"));

        var expectedGovernanceHardeningCount = expectedCount >= 36 ? 1 : 0;
        Assert.Equal(expectedGovernanceHardeningCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{GovernanceImmutabilityTriggersHardeningMigrationId}';"));

        var expectedAdvancedIfrsExtensionsCount = expectedCount >= 37 ? 1 : 0;
        Assert.Equal(expectedAdvancedIfrsExtensionsCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{AdvancedIfrsExtensionsMigrationId}';"));

        var expectedWithholdingAndCorporateTaxCount = expectedCount >= 38 ? 1 : 0;
        Assert.Equal(expectedWithholdingAndCorporateTaxCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{WithholdingAndCorporateTaxMigrationId}';"));

        var expectedRuntimeRoleAndSequenceHardeningCount = expectedCount >= 39 ? 1 : 0;
        Assert.Equal(expectedRuntimeRoleAndSequenceHardeningCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{RuntimeRolePermissionsAndSequenceHardeningMigrationId}';"));

        var expectedTaxAndDocumentIndexHardeningCount = expectedCount >= 40 ? 1 : 0;
        Assert.Equal(expectedTaxAndDocumentIndexHardeningCount, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'{TaxAndDocumentIndexHardeningMigrationId}';"));
    }

    private static void VerifySchemaAndSecurity(string connectionString)
    {
        Assert.Equal(DatabaseTextSemantics.HumanTextCollation, ExecuteScalarString(connectionString, "SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Collation'));"));
        Assert.Equal(118, ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name IN (N'core', N'acct', N'sec', N'audit');"));
        Assert.Equal(4, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.schemas WHERE name IN (N'core', N'acct', N'sec', N'audit');"));
        Assert.Equal(6, ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'wf';"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.schemas WHERE name = N'wf';"));
        Assert.Equal(9, ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'privacy';"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.schemas WHERE name = N'privacy';"));
        Assert.Equal(2, ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'docs';"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.schemas WHERE name = N'docs';"));
        Assert.Equal(8, ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'integration';"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.schemas WHERE name = N'integration';"));
        Assert.Equal(3, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.database_principals WHERE type = 'R' AND name IN (N'ledgerflow_app', N'ledgerflow_migration', N'ledgerflow_readonly');"));
        Assert.Equal(1, TriggerCount(connectionString));
        Assert.Equal(ExpectedTotalTriggerCount, TotalTriggerCount(connectionString));
        Assert.Equal(2, ExecuteScalarInt(
            connectionString,
            """
            SELECT COUNT(*)
            FROM sys.database_permissions AS p
            INNER JOIN sys.database_principals AS r ON r.principal_id = p.grantee_principal_id
            INNER JOIN sys.objects AS o ON o.object_id = p.major_id
            INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE r.name = N'ledgerflow_app'
              AND s.name = N'audit'
              AND o.name = N'AuditEvent'
              AND p.state_desc = N'DENY'
              AND p.permission_name IN (N'UPDATE', N'DELETE');
            """));
    }

    private static void VerifyCollationSemantics(string connectionString)
    {
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'Ledger' COLLATE Arabic_100_CI_AS_SC_UTF8 = N'ledger' COLLATE Arabic_100_CI_AS_SC_UTF8 THEN 1 ELSE 0 END;"));
        Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'cafe' COLLATE Arabic_100_CI_AS_SC_UTF8 = N'café' COLLATE Arabic_100_CI_AS_SC_UTF8 THEN 1 ELSE 0 END;"));
        Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'سلام' COLLATE Arabic_100_CI_AS_SC_UTF8 = N'سَلام' COLLATE Arabic_100_CI_AS_SC_UTF8 THEN 1 ELSE 0 END;"));
        Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'ACC100' COLLATE Latin1_General_100_BIN2 = N'acc100' COLLATE Latin1_General_100_BIN2 THEN 1 ELSE 0 END;"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'شركة النور Office' COLLATE Arabic_100_CI_AS_SC_UTF8 LIKE N'شركة%' THEN 1 ELSE 0 END;"));
        Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT CASE WHEN N'شركة النور Office' COLLATE Arabic_100_CI_AS_SC_UTF8 LIKE N'%النور%' THEN 1 ELSE 0 END;"));
        Assert.Equal("ا,ب,ت", ExecuteScalarString(
            connectionString,
            "SELECT STRING_AGG([Value], N',') WITHIN GROUP (ORDER BY [Value] COLLATE Arabic_100_CI_AS_SC_UTF8) FROM (VALUES (N'ت'), (N'ا'), (N'ب')) AS v([Value]);"));
        Assert.Equal("A,B,C", ExecuteScalarString(
            connectionString,
            "SELECT STRING_AGG([Value], N',') WITHIN GROUP (ORDER BY [Value] COLLATE Arabic_100_CI_AS_SC_UTF8) FROM (VALUES (N'C'), (N'A'), (N'B')) AS v([Value]);"));
    }

    private static void VerifyEntityMappingsAndDatabaseConstraints(string connectionString)
    {
        long companyId;
        long secondCompanyId;
        long accountId;
        long partyId;
        long fiscalYearId;
        long periodId;
        long journalId;
        long voucherId;
        long auditEventId;

        using (var context = CreateContext(connectionString))
        {
            var company = new Company
            {
                Code = "COMPANY1",
                NameEn = "Company One",
                NameAr = "شركة النور",
                BaseCurrencyCode = "JOD",
                CurrencyScale = 3,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            var secondCompany = new Company
            {
                Code = "COMPANY2",
                NameEn = "Company Two",
                NameAr = "الشركة الثانية",
                BaseCurrencyCode = "JOD",
                CurrencyScale = 3,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Companies.AddRange(company, secondCompany);
            context.SaveChanges();
            companyId = company.Id;
            secondCompanyId = secondCompany.Id;

            var account = new Account
            {
                CompanyId = companyId,
                Code = "CASH100",
                NameEn = "Cash",
                NameAr = "النقدية",
                AccountClass = 1,
                NormalBalance = "D",
                IsPostingAccount = true,
                IsActive = true,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Accounts.Add(account);
            context.SaveChanges();
            accountId = account.Id;
            Assert.NotEmpty(account.RowVersion);

            var firstRowVersion = Convert.ToHexString(account.RowVersion);
            account.NameEn = "Cash Updated";
            account.UpdatedAtUtc = DateTime.UtcNow;
            context.SaveChanges();
            Assert.NotEqual(firstRowVersion, Convert.ToHexString(account.RowVersion));

            var party = new Party
            {
                CompanyId = companyId,
                PartyCode = "CUSTOMER100",
                PartyType = 1,
                NameEn = "Customer One",
                NameAr = "العميل الأول",
                DefaultReceivableAccountId = accountId,
                IsActive = true,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Parties.Add(party);
            context.SaveChanges();
            partyId = party.Id;

            var fiscalYear = new FiscalYear
            {
                CompanyId = companyId,
                Code = "FY2026",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = 0,
                IsCurrent = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.FiscalYears.Add(fiscalYear);
            context.SaveChanges();
            fiscalYearId = fiscalYear.Id;

            var period = new AccountingPeriod
            {
                CompanyId = companyId,
                FiscalYearId = fiscalYearId,
                PeriodNo = 12,
                Name = "December 2026",
                StartDate = new DateOnly(2026, 12, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = 0
            };
            context.AccountingPeriods.Add(period);
            context.SaveChanges();
            periodId = period.Id;

            var journal = NewJournal(companyId, fiscalYearId, periodId, "J-2026-000001");
            context.JournalEntries.Add(journal);
            context.SaveChanges();
            journalId = journal.Id;

            context.JournalEntryLines.AddRange(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = 1,
                    AccountId = accountId,
                    PartyId = partyId,
                    Debit = 10.000m,
                    Credit = 0m,
                    Description = "مدين Debit",
                    CreatedAtUtc = DateTime.UtcNow
                },
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = 2,
                    AccountId = accountId,
                    PartyId = partyId,
                    Debit = 0m,
                    Credit = 10.000m,
                    Description = "دائن Credit",
                    CreatedAtUtc = DateTime.UtcNow
                });
            context.SaveChanges();

            var voucher = new Voucher
            {
                CompanyId = companyId,
                VoucherType = "R",
                VoucherNo = "RV-2026-000001",
                VoucherDate = new DateOnly(2026, 12, 6),
                PostingDate = new DateOnly(2026, 12, 6),
                CashBankAccountId = accountId,
                PrimaryPartyId = partyId,
                PaymentMethod = 1,
                Description = "قبض Office 2026",
                Amount = 12.345m,
                Status = 0,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Vouchers.Add(voucher);
            context.SaveChanges();
            voucherId = voucher.Id;

            context.CommandExecutions.Add(new CommandExecution
            {
                CompanyId = companyId,
                CommandId = Guid.Parse("cd4b4d0c-9dd8-48ba-9fe4-0c339c9dfbe7"),
                CommandType = "PersistenceProbe",
                TargetEntityType = "Voucher",
                TargetEntityId = voucherId,
                RequestHash = Enumerable.Repeat((byte)0x2A, 32).ToArray(),
                Status = 0,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            });

            var auditEvent = new AuditEvent
            {
                CompanyId = companyId,
                EventType = "PERSISTENCE_PROBE",
                EntityType = "Voucher",
                EntityId = voucherId,
                OccurredAtUtc = DateTime.UtcNow,
                CorrelationId = Guid.NewGuid(),
                AfterJson = "{\"probe\":true}"
            };
            context.AuditEvents.Add(auditEvent);
            context.SaveChanges();
            auditEventId = auditEvent.Id;
        }

        using (var context = CreateContext(connectionString))
        {
            Assert.Equal("شركة النور", context.Companies.AsNoTracking().Single(x => x.Id == companyId).NameAr);
            Assert.Equal("العميل الأول", context.Parties.AsNoTracking().Single(x => x.Id == partyId).NameAr);
            var voucher = context.Vouchers.AsNoTracking().Single(x => x.Id == voucherId);
            Assert.Equal("قبض Office 2026", voucher.Description);
            Assert.Equal(12.345m, voucher.Amount);
        }

        Assert.Equal(12.345m, ExecuteScalarDecimal(connectionString, $"SELECT [Amount] FROM [acct].[Voucher] WHERE [Id] = {voucherId};"));

        using (var first = CreateContext(connectionString))
        using (var second = CreateContext(connectionString))
        {
            var firstCopy = first.Accounts.Single(x => x.Id == accountId);
            var staleCopy = second.Accounts.Single(x => x.Id == accountId);
            firstCopy.NameEn = "Concurrency Winner";
            firstCopy.UpdatedAtUtc = DateTime.UtcNow;
            first.SaveChanges();
            staleCopy.NameEn = "Concurrency Loser";
            staleCopy.UpdatedAtUtc = DateTime.UtcNow;
            Assert.Throws<DbUpdateConcurrencyException>(() => second.SaveChanges());
        }

        AssertDatabaseUpdateRejected(connectionString, new Account
        {
            CompanyId = companyId,
            Code = "CASH100",
            NameEn = "Duplicate Account",
            AccountClass = 1,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertDatabaseUpdateRejected(connectionString, new Party
        {
            CompanyId = companyId,
            PartyCode = "CUSTOMER100",
            PartyType = 1,
            NameEn = "Duplicate Party",
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertDatabaseUpdateRejected(connectionString, new Account
        {
            CompanyId = secondCompanyId,
            Code = "CROSSCOMPANY",
            NameEn = "Cross Company Parent",
            ParentAccountId = accountId,
            AccountClass = 1,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertDatabaseUpdateRejected(connectionString, new Party
        {
            CompanyId = secondCompanyId,
            PartyCode = "CROSSPARTY",
            PartyType = 1,
            NameEn = "Cross Company Party",
            DefaultReceivableAccountId = accountId,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertDatabaseUpdateRejected(connectionString, new AccountingPeriod
        {
            CompanyId = secondCompanyId,
            FiscalYearId = fiscalYearId,
            PeriodNo = 1,
            Name = "Cross Company Period",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 1, 31),
            Status = 0
        });

        AssertDatabaseUpdateRejected(connectionString, NewJournal(companyId, fiscalYearId, periodId, "J-2026-000001"));

        AssertDatabaseUpdateRejected(connectionString, new Voucher
        {
            CompanyId = companyId,
            VoucherType = "R",
            VoucherNo = "RV-2026-000001",
            VoucherDate = new DateOnly(2026, 12, 6),
            PostingDate = new DateOnly(2026, 12, 6),
            CashBankAccountId = accountId,
            PrimaryPartyId = partyId,
            PaymentMethod = 1,
            Description = "Duplicate official number",
            Amount = 1.000m,
            Status = 0,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertDatabaseUpdateRejected(connectionString, new CommandExecution
        {
            CompanyId = companyId,
            CommandId = Guid.Parse("cd4b4d0c-9dd8-48ba-9fe4-0c339c9dfbe7"),
            CommandType = "PersistenceProbe",
            TargetEntityType = "Voucher",
            RequestHash = Enumerable.Repeat((byte)0x3B, 32).ToArray(),
            Status = 0,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        AssertJournalLineRejected(connectionString, companyId, journalId, accountId, 3, debit: 1m, credit: 1m);
        AssertJournalLineRejected(connectionString, companyId, journalId, accountId, 4, debit: 0m, credit: 0m);
        AssertJournalLineRejected(connectionString, companyId, journalId, accountId, 5, debit: -1m, credit: 0m);

        AssertSqlRejected(connectionString, "UPDATE [audit].[AuditEvent] SET [Reason] = N'forbidden' WHERE [Id] = @Id;", auditEventId);
        AssertSqlRejected(connectionString, "DELETE FROM [audit].[AuditEvent] WHERE [Id] = @Id;", auditEventId);
        Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [audit].[AuditEvent] WHERE [Id] = {auditEventId};"));
    }

    private static JournalEntry NewJournal(long companyId, long fiscalYearId, long periodId, string? journalNo) =>
        new()
        {
            CompanyId = companyId,
            JournalNo = journalNo,
            JournalType = 1,
            DocumentDate = new DateOnly(2026, 12, 6),
            PostingDate = new DateOnly(2026, 12, 6),
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            Description = "Persistence journal",
            Status = 0,
            TotalDebit = 10.000m,
            TotalCredit = 10.000m,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertJournalLineRejected(
        string connectionString,
        long companyId,
        long journalId,
        long accountId,
        int lineNo,
        decimal debit,
        decimal credit)
    {
        AssertDatabaseUpdateRejected(connectionString, new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journalId,
            LineNo = lineNo,
            AccountId = accountId,
            Debit = debit,
            Credit = credit,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlRejected(string connectionString, string commandText, long id)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(commandText, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(51001, exception.Number);
    }

    private static void VerifyDiagnostics(string connectionString)
    {
        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open();
            using var command = new SqlCommand(DatabaseIntegrityDiagnostics.SuiteSql, connection);
            using var reader = command.ExecuteReader();
            var rowCount = 0;
            while (reader.Read())
            {
                Assert.Equal(0L, reader.GetInt64(1));
                rowCount++;
            }

            Assert.True(rowCount >= 10, "The diagnostic suite must report the controlled persistence checks.");
        }

        using (var connection = new SqlConnection(connectionString))
        {
            connection.Open();
            using var command = new SqlCommand("DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS;", connection);
            using var reader = command.ExecuteReader();
            Assert.False(reader.Read(), "DBCC CHECKCONSTRAINTS reported an integrity violation.");
        }
    }

    private static int TriggerCount(string connectionString) =>
        ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.triggers AS t INNER JOIN sys.objects AS o ON o.object_id = t.parent_id INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id WHERE s.name = N'audit' AND o.name = N'AuditEvent' AND t.name = N'TR_AuditEvent_AppendOnly';");

    private static int TotalTriggerCount(string connectionString) =>
        ExecuteScalarInt(
            connectionString,
            "SELECT COUNT(*) FROM sys.triggers AS t INNER JOIN sys.objects AS o ON o.object_id = t.parent_id INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id WHERE t.is_ms_shipped = 0 AND t.is_disabled = 0 AND s.name IN (N'core', N'acct', N'sec', N'audit', N'wf', N'privacy', N'docs', N'integration');");

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for SQL Server persistence integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }

    private static int ExecuteScalarInt(string connectionString, string commandText)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(commandText, connection);
        return (int)command.ExecuteScalar()!;
    }

    private static decimal ExecuteScalarDecimal(string connectionString, string commandText)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(commandText, connection);
        return (decimal)command.ExecuteScalar()!;
    }

    private static string ExecuteScalarString(string connectionString, string commandText)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(commandText, connection);
        return (string)command.ExecuteScalar()!;
    }
}
