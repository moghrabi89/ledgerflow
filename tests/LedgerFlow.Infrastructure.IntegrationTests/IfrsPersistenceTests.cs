using System.Globalization;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class IfrsPersistenceTests
{
    private const string PreviousMigrationId = "20261227115018_AddPeriodAndYearEndClosingPersistence";
    private const string IfrsMigrationId = "20261227133801_AddIfrsAccountingReadinessPersistence";

    private static readonly string[] ExpectedIfrsTables =
    [
        "AccountingPolicyVersion",
        "ReportMappingVersion",
        "ReportMappingLine",
        "ReportAccountMapping",
        "IfrsAuthorityVerification",
        "Ifrs18ReadinessAssessment"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_AccountingPolicyVersion_ImmutableApproved",
        "TR_ReportMappingVersion_ImmutableApproved",
        "TR_IfrsAuthorityVerification_AppendOnly"
    ];

    [Fact]
    public void IfrsMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(IfrsMigrationId, applied);
            }

            foreach (var tableName in ExpectedIfrsTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(IfrsMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedIfrsTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(0, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(IfrsMigrationId, appliedAfterReapply);
            }

            foreach (var tableName in ExpectedIfrsTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void IfrsConstraintsAntiDoubleCountingIndexAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrs_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long cashAccountId;
            long activePolicyId;
            long draftPolicyId;
            long activeMappingVersionId;
            long childlessActiveMappingVersionId;
            long draftMappingVersionId;
            long line1Id;
            long line2Id;
            long verificationId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "IFRS-CO",
                    NameEn = "IFRS Persistence Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fiscalYear);

                var cashAccount = NewAccount(companyId, "1010-CASH", "Cash and Cash Equivalents", (byte)AccountClass.Asset, "D");
                context.Accounts.Add(cashAccount);
                context.SaveChanges();

                fiscalYearId = fiscalYear.Id;
                cashAccountId = cashAccount.Id;

                var now = DateTimeOffset.UtcNow;

                var activePolicy = new AccountingPolicyVersionRecord
                {
                    CompanyId = companyId,
                    PolicyCode = "POL-IAS2-INV",
                    Title = "Inventory Measurement Policy",
                    Scope = (byte)AccountingPolicyScope.Inventories,
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference = "IAS 2",
                    StandardVersion = "2026",
                    VersionNumber = 1,
                    EffectiveFrom = new DateOnly(2027, 1, 1),
                    EffectiveTo = null,
                    ApprovedTreatment = "Lower of cost and net realizable value using weighted average.",
                    ReportMappingImpact = "Maps to Current Assets -> Inventories.",
                    ReviewerReference = "PR-IFRS-2027-001",
                    Status = (byte)PolicyVersionStatus.Active,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    ActivatedByUserId = 1,
                    ActivatedAtUtc = now
                };
                var draftPolicy = new AccountingPolicyVersionRecord
                {
                    CompanyId = companyId,
                    PolicyCode = "POL-IAS2-INV",
                    Title = "Inventory Measurement Policy v2 Draft",
                    Scope = (byte)AccountingPolicyScope.Inventories,
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference = "IAS 2",
                    StandardVersion = "2027",
                    VersionNumber = 2,
                    EffectiveFrom = new DateOnly(2028, 1, 1),
                    EffectiveTo = null,
                    ApprovedTreatment = "Draft revision.",
                    ReportMappingImpact = "No change.",
                    Status = (byte)PolicyVersionStatus.Draft,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                };
                context.AccountingPolicyVersions.AddRange(activePolicy, draftPolicy);

                var activeMappingVersion = new ReportMappingVersionRecord
                {
                    CompanyId = companyId,
                    MappingCode = "IFRS-FULL-2027",
                    NameEn = "IFRS Financial Statements Mapping 2027",
                    NameAr = "ربط القوائم المالية وفق المعايير الدولية 2027",
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber = 1,
                    EffectiveFrom = new DateOnly(2027, 1, 1),
                    EffectiveTo = null,
                    Status = (byte)ReportMappingVersionStatus.Draft,
                    CompletenessSha256 = new string('a', 64),
                    ReviewerReference = "PR-IFRS-2027-002",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    ActivatedByUserId = null,
                    ActivatedAtUtc = null
                };
                var draftMappingVersion = new ReportMappingVersionRecord
                {
                    CompanyId = companyId,
                    MappingCode = "IFRS-FULL-2027",
                    NameEn = "IFRS Financial Statements Mapping 2027 Draft v2",
                    NameAr = "مسودة ربط القوائم المالية 2027",
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber = 2,
                    EffectiveFrom = new DateOnly(2028, 1, 1),
                    EffectiveTo = null,
                    Status = (byte)ReportMappingVersionStatus.Draft,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                };
                var childlessActiveMappingVersion = new ReportMappingVersionRecord
                {
                    CompanyId = companyId,
                    MappingCode = "IFRS-DELETE-GUARD",
                    NameEn = "IFRS Delete Guard Mapping",
                    NameAr = "ربط حماية الحذف",
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber = 1,
                    EffectiveFrom = new DateOnly(2027, 1, 1),
                    EffectiveTo = null,
                    Status = (byte)ReportMappingVersionStatus.Active,
                    CompletenessSha256 = new string('b', 64),
                    ReviewerReference = "PR-IFRS-2027-003",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    ActivatedByUserId = 1,
                    ActivatedAtUtc = now
                };
                context.ReportMappingVersions.AddRange(activeMappingVersion, childlessActiveMappingVersion, draftMappingVersion);
                context.SaveChanges();

                activePolicyId = activePolicy.Id;
                draftPolicyId = draftPolicy.Id;
                activeMappingVersionId = activeMappingVersion.Id;
                childlessActiveMappingVersionId = childlessActiveMappingVersion.Id;
                draftMappingVersionId = draftMappingVersion.Id;

                var line1 = new ReportMappingLineRecord
                {
                    CompanyId = companyId,
                    ReportMappingVersionId = activeMappingVersionId,
                    LineCode = "SFP-CA-CASH",
                    StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                    SectionCode = "CURRENT_ASSETS",
                    DisplayOrder = 1,
                    NameEn = "Cash and Cash Equivalents",
                    NameAr = "النقد وما في حكمه",
                    ExpectedAccountClass = (byte)AccountClass.Asset,
                    IsContraAllowed = false,
                    LinkedPolicyCode = "POL-IAS1-PRES"
                };
                var line2 = new ReportMappingLineRecord
                {
                    CompanyId = companyId,
                    ReportMappingVersionId = activeMappingVersionId,
                    LineCode = "SFP-CA-OTHER",
                    StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                    SectionCode = "CURRENT_ASSETS",
                    DisplayOrder = 2,
                    NameEn = "Other Current Assets",
                    NameAr = "أصول متداولة أخرى",
                    ExpectedAccountClass = (byte)AccountClass.Asset,
                    IsContraAllowed = false,
                    LinkedPolicyCode = "POL-IAS1-PRES"
                };
                context.ReportMappingLines.AddRange(line1, line2);
                context.SaveChanges();

                line1Id = line1.Id;
                line2Id = line2.Id;

                context.ReportAccountMappings.Add(new ReportAccountMappingRecord
                {
                    CompanyId = companyId,
                    ReportMappingVersionId = activeMappingVersionId,
                    ReportMappingLineId = line1Id,
                    AccountId = cashAccountId,
                    MappedByUserId = 1,
                    MappedAtUtc = now
                });
                context.SaveChanges();

                activeMappingVersion.Status = (byte)ReportMappingVersionStatus.Active;
                activeMappingVersion.ActivatedByUserId = 1;
                activeMappingVersion.ActivatedAtUtc = now;
                context.SaveChanges();

                var verification = new IfrsAuthorityVerificationRecord
                {
                    CompanyId = companyId,
                    AuthorityCode = "JACPA",
                    SourceTitle = "Jordan Association of Certified Public Accountants IFRS Circular",
                    SourceReference = "https://jacpa.org.jo/circulars/2027-ifrs",
                    VerifiedAtUtc = now,
                    NextReviewDueDate = new DateOnly(2028, 1, 1),
                    HasConflict = false,
                    EvidenceReference = "DOC-JACPA-2027-01",
                    PrIfrsApproved = true,
                    PrIfrsReviewerReference = "CPA-JO-1042",
                    RecordedByUserId = 1,
                    RecordedAtUtc = now
                };
                context.IfrsAuthorityVerifications.Add(verification);

                context.Ifrs18ReadinessAssessments.Add(new Ifrs18ReadinessAssessmentRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    Status = (byte)Ifrs18ReadinessStatus.InAssessment,
                    PresentationStructureReviewed = true,
                    MpmInventoryReviewed = false,
                    MappingDeltaReviewed = false,
                    ComparativeImpactReviewed = false,
                    TransitionPlanReviewed = false,
                    ReviewerReference = "CPA-JO-1042",
                    Notes = "Initial IFRS 18 assessment",
                    AssessedByUserId = 1,
                    AssessedAtUtc = now
                });

                context.SaveChanges();
                verificationId = verification.Id;
            }

            // 1. Critical anti-double-counting unique index UX_ReportAccountMapping_Company_Version_Account
            //    rejects mapping the same account to a second line in the same mapping version.
            AssertDatabaseUpdateRejected(
                connectionString,
                new ReportAccountMappingRecord
                {
                    CompanyId = companyId,
                    ReportMappingVersionId = activeMappingVersionId,
                    ReportMappingLineId = line2Id,
                    AccountId = cashAccountId,
                    MappedByUserId = 1,
                    MappedAtUtc = DateTimeOffset.UtcNow
                });

            // 2. Duplicate Ifrs18ReadinessAssessment for same (CompanyId, FiscalYearId) is rejected.
            AssertDatabaseUpdateRejected(
                connectionString,
                new Ifrs18ReadinessAssessmentRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    Status = (byte)Ifrs18ReadinessStatus.NotStarted,
                    AssessedByUserId = 1,
                    AssessedAtUtc = DateTimeOffset.UtcNow
                });

            // 3. Trigger 51022 blocks unauthorized UPDATE and DELETE on Active AccountingPolicyVersion.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[AccountingPolicyVersion] SET [ApprovedTreatment] = N'Tampered' WHERE [Id] = @Id;",
                activePolicyId,
                51022);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[AccountingPolicyVersion] WHERE [Id] = @Id;",
                activePolicyId,
                51022);

            // 4. Draft AccountingPolicyVersion can still be updated and deleted.
            using (var context = CreateContext(connectionString))
            {
                var draft = context.AccountingPolicyVersions.Single(x => x.Id == draftPolicyId);
                draft.Title = "Inventory Measurement Policy v2 Draft Updated";
                context.SaveChanges();

                context.AccountingPolicyVersions.Remove(draft);
                context.SaveChanges();
            }

            // 5. Governed Active (2) -> Superseded (3) transition on AccountingPolicyVersion succeeds.
            using (var context = CreateContext(connectionString))
            {
                var active = context.AccountingPolicyVersions.Single(x => x.Id == activePolicyId);
                active.Status = (byte)PolicyVersionStatus.Superseded;
                active.EffectiveTo = new DateOnly(2027, 12, 31);
                active.SupersededAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // 6. After superseding, further UPDATE or DELETE on Superseded AccountingPolicyVersion fails with 51022.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[AccountingPolicyVersion] SET [Status] = 2 WHERE [Id] = @Id;",
                activePolicyId,
                51022);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[AccountingPolicyVersion] WHERE [Id] = @Id;",
                activePolicyId,
                51022);

            // 7. Trigger 51023 blocks unauthorized UPDATE and DELETE on Active ReportMappingVersion.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[ReportMappingVersion] SET [NameEn] = N'Tampered' WHERE [Id] = @Id;",
                activeMappingVersionId,
                51023);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[ReportMappingVersion] WHERE [Id] = @Id;",
                childlessActiveMappingVersionId,
                51023);

            // 8. Draft ReportMappingVersion can still be updated and deleted.
            using (var context = CreateContext(connectionString))
            {
                var draft = context.ReportMappingVersions.Single(x => x.Id == draftMappingVersionId);
                draft.NameEn = "IFRS Financial Statements Mapping 2027 Draft v2 Updated";
                context.SaveChanges();

                context.ReportMappingVersions.Remove(draft);
                context.SaveChanges();
            }

            // 9. Governed Active (2) -> Retired (4) transition on ReportMappingVersion succeeds.
            using (var context = CreateContext(connectionString))
            {
                var active = context.ReportMappingVersions.Single(x => x.Id == activeMappingVersionId);
                active.Status = (byte)ReportMappingVersionStatus.Retired;
                active.EffectiveTo = new DateOnly(2027, 12, 31);
                context.SaveChanges();
            }

            // 10. After retirement, further UPDATE on Retired ReportMappingVersion fails with 51023.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[ReportMappingVersion] SET [Status] = 2 WHERE [Id] = @Id;",
                activeMappingVersionId,
                51023);

            // 11. Trigger 51024 blocks ALL UPDATE and DELETE on IfrsAuthorityVerification.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[IfrsAuthorityVerification] SET [PrIfrsApproved] = 0 WHERE [Id] = @Id;",
                verificationId,
                51024);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[IfrsAuthorityVerification] WHERE [Id] = @Id;",
                verificationId,
                51024);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        byte accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static int TableExistsInAcctSchema(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'acct' AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int TriggerExists(string connectionString, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.triggers WHERE name = @TriggerName;",
            connection);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for IFRS persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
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
}
