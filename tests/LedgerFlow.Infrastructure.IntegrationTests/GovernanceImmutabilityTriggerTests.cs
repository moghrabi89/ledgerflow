using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class GovernanceImmutabilityTriggerTests
{
    private static readonly string[] ExpectedGovernanceTriggers =
    [
        "TR_WorkflowPolicy_ImmutableDeactivated",
        "TR_WorkflowApprovalRoute_AppendOnly",
        "TR_WorkflowApprovalRouteStep_AppendOnly",
        "TR_Workflow_ImmutableFinalized",
        "TR_WorkflowStep_ImmutableDecided",
        "TR_WorkflowDelegation_ImmutableDeactivated",
        "TR_PrivacyRetentionPolicy_ImmutableDeactivated",
        "TR_PrivacyGovernedRecord_ImmutableIdentity",
        "TR_PrivacyLegalHold_ImmutableReleased",
        "TR_PrivacySubjectRequest_ImmutableFinalized",
        "TR_PrivacySubjectRequestTarget_AppendOnly",
        "TR_PrivacyNoticeVersion_AppendOnly",
        "TR_PrivacyProcessingActivity_AppendOnly",
        "TR_PrivacyConsentRecord_ImmutableWithdrawn",
        "TR_PrivacyIncident_ImmutableClosed"
    ];

    [Fact]
    public async Task GovernanceAndTightenedTriggersBlockDeletesAndInvalidMutations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowGovTriggers_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
            }

            // Verify 88 total enabled triggers and all 15 governance triggers exist
            var totalTriggers = ExecuteScalarInt(
                connectionString,
                "SELECT COUNT(*) FROM sys.triggers AS t INNER JOIN sys.objects AS o ON o.object_id = t.parent_id INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id WHERE t.is_ms_shipped = 0 AND t.is_disabled = 0 AND s.name IN (N'core', N'acct', N'sec', N'audit', N'wf', N'privacy', N'docs', N'integration');");
            Assert.Equal(88, totalTriggers);

            foreach (var triggerName in ExpectedGovernanceTriggers)
            {
                var present = ExecuteScalarInt(
                    connectionString,
                    $"SELECT COUNT(*) FROM sys.triggers WHERE name = N'{triggerName}' AND is_disabled = 0;");
                Assert.Equal(1, present);
            }

            // Seed baseline company + user + governance entities
            var nowUtc = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            long companyId;
            long userId;
            long wfPolicyId;
            long wfRouteId;
            long privacyPolicyId;
            long governedRecordId;
            long standaloneGovernedRecordId;
            long legalHoldId;
            long taxActivationId;

            await using (var context = CreateContext(connectionString))
            {
                var company = new Company
                {
                    Code = "GOVTRG",
                    NameEn = "Governance Trigger Co",
                    NameAr = "شركة الحوكمة",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = nowUtc
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "gov.admin",
                    DisplayName = "Governance Admin",
                    PasswordHash = "hash",
                    IsActive = true,
                    CreatedAtUtc = nowUtc
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var wfPolicy = new WorkflowPolicy
                {
                    CompanyId = companyId,
                    PolicyKey = "JOURNAL_APPROVAL",
                    SubjectType = "JournalEntry",
                    RequireMakerCheckerSeparation = true,
                    EffectiveFromUtc = nowUtc.AddDays(-1),
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = nowUtc
                };
                context.WorkflowPolicies.Add(wfPolicy);
                await context.SaveChangesAsync(cancellationToken);
                wfPolicyId = wfPolicy.Id;

                var wfRoute = new WorkflowApprovalRoute
                {
                    CompanyId = companyId,
                    WorkflowPolicyId = wfPolicyId,
                    MinimumAmountInclusive = 0m
                };
                context.WorkflowApprovalRoutes.Add(wfRoute);
                await context.SaveChangesAsync(cancellationToken);
                wfRouteId = wfRoute.Id;

                var privacyPolicy = new PrivacyRetentionPolicy
                {
                    CompanyId = companyId,
                    PolicyKey = "RET-DEFAULT",
                    MinimumClassification = (byte)DataClassification.SensitivePersonal,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    RetentionDays = 365,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = nowUtc
                };
                context.PrivacyRetentionPolicies.Add(privacyPolicy);
                await context.SaveChangesAsync(cancellationToken);
                privacyPolicyId = privacyPolicy.Id;

                var governedRecord = new PrivacyGovernedRecord
                {
                    CompanyId = companyId,
                    RecordType = "Party",
                    RecordId = 100,
                    Classification = (byte)DataClassification.SensitivePersonal,
                    RetentionPolicyId = privacyPolicyId,
                    RecordDate = new DateOnly(2026, 1, 15),
                    RetentionUntil = new DateOnly(2027, 1, 15),
                    CreatedByUserId = userId,
                    CreatedAtUtc = nowUtc
                };
                context.PrivacyGovernedRecords.Add(governedRecord);
                await context.SaveChangesAsync(cancellationToken);
                governedRecordId = governedRecord.Id;

                var standaloneGovernedRecord = new PrivacyGovernedRecord
                {
                    CompanyId = companyId,
                    RecordType = "Party",
                    RecordId = 101,
                    Classification = (byte)DataClassification.SensitivePersonal,
                    RetentionPolicyId = privacyPolicyId,
                    RecordDate = new DateOnly(2026, 1, 15),
                    RetentionUntil = new DateOnly(2027, 1, 15),
                    CreatedByUserId = userId,
                    CreatedAtUtc = nowUtc
                };
                context.PrivacyGovernedRecords.Add(standaloneGovernedRecord);

                var legalHold = new PrivacyLegalHold
                {
                    CompanyId = companyId,
                    PrivacyGovernedRecordId = governedRecordId,
                    HoldKey = "HOLD-001",
                    Reason = "Litigation hold",
                    PlacedAtUtc = nowUtc,
                    PlacedByUserId = userId
                };
                context.PrivacyLegalHolds.Add(legalHold);

                var taxActivation = new TaxRegimeActivationRecord
                {
                    CompanyId = companyId,
                    IsActive = true,
                    AuthorityReference = "ISTD-REF-1",
                    AuthorityVerifiedOn = new DateOnly(2026, 1, 1),
                    ProfessionalReviewReference = "PR-TAX-1",
                    ReviewValidUntil = new DateOnly(2026, 12, 31),
                    UpdatedByUserId = userId,
                    UpdatedAtUtc = nowUtc
                };
                context.TaxRegimeActivations.Add(taxActivation);
                await context.SaveChangesAsync(cancellationToken);
                legalHoldId = legalHold.Id;
                taxActivationId = taxActivation.Id;
                standaloneGovernedRecordId = standaloneGovernedRecord.Id;
            }

            // 51067: wf.ApprovalRoute is strictly append-only (UPDATE and DELETE blocked)
            AssertSqlThrows(connectionString, $"UPDATE [wf].[ApprovalRoute] SET [MinimumAmountInclusive] = 10 WHERE [Id] = {wfRouteId};", 51067);
            AssertSqlThrows(connectionString, $"DELETE FROM [wf].[ApprovalRoute] WHERE [Id] = {wfRouteId};", 51067);

            // 51066: wf.Policy blocks DELETE (cascade hits 51067 when routes exist) and allows governed deactivation, then blocks further edits
            AssertSqlThrows(connectionString, $"DELETE FROM [wf].[Policy] WHERE [Id] = {wfPolicyId};", 51067);
            ExecuteNonQuery(connectionString, $"UPDATE [wf].[Policy] SET [IsActive] = 0, [UpdatedByUserId] = {userId}, [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [Id] = {wfPolicyId};");
            AssertSqlThrows(connectionString, $"UPDATE [wf].[Policy] SET [IsActive] = 1 WHERE [Id] = {wfPolicyId};", 51066);

            // 51073: privacy.GovernedRecord allows strengthening, blocks weakening and DELETE
            ExecuteNonQuery(connectionString, $"UPDATE [privacy].[GovernedRecord] SET [RetentionUntil] = '2028-01-15', [UpdatedByUserId] = {userId}, [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [Id] = {governedRecordId};");
            AssertSqlThrows(connectionString, $"UPDATE [privacy].[GovernedRecord] SET [RetentionUntil] = '2026-06-01' WHERE [Id] = {governedRecordId};", 51073);
            AssertSqlThrows(connectionString, $"DELETE FROM [privacy].[GovernedRecord] WHERE [Id] = {standaloneGovernedRecordId};", 51073);

            // 51074: privacy.LegalHold allows release, then blocks further mutation and DELETE
            AssertSqlThrows(connectionString, $"DELETE FROM [privacy].[LegalHold] WHERE [Id] = {legalHoldId};", 51074);
            ExecuteNonQuery(connectionString, $"UPDATE [privacy].[LegalHold] SET [ReleasedAtUtc] = SYSUTCDATETIME(), [ReleasedByUserId] = {userId}, [ReleaseReason] = N'Resolved' WHERE [Id] = {legalHoldId};");
            AssertSqlThrows(connectionString, $"UPDATE [privacy].[LegalHold] SET [ReleaseReason] = N'Tampered' WHERE [Id] = {legalHoldId};", 51074);

            // 51063: acct.TaxRegimeActivation blocks DELETE and backdated timestamp regression
            AssertSqlThrows(connectionString, $"DELETE FROM [acct].[TaxRegimeActivation] WHERE [Id] = {taxActivationId};", 51063);
            AssertSqlThrows(connectionString, $"UPDATE [acct].[TaxRegimeActivation] SET [UpdatedAtUtc] = '2025-01-01T00:00:00' WHERE [Id] = {taxActivationId};", 51063);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static void AssertSqlThrows(string connectionString, string sql, int expectedErrorNumber)
    {
        var exception = Assert.Throws<SqlException>(() => ExecuteNonQuery(connectionString, sql));
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

    private static void ExecuteNonQuery(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return (int)command.ExecuteScalar()!;
    }

    private static LedgerFlowDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<LedgerFlowDbContext>().UseSqlServer(connectionString).Options);

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for SQL Server persistence integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName) =>
        new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName }.ConnectionString;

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
