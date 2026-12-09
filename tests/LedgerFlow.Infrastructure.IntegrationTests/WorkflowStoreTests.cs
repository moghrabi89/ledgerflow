using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class WorkflowStoreTests
{
    private const string PayloadHash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task WorkflowPersistenceKeepsCompanyScopeAuditAndApprovalAtomic()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowWorkflow_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var cancellationToken = TestContext.Current.CancellationToken;

        try
        {
            long companyId;
            long adminUserId;
            long makerUserId;
            long checkerUserId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "WFTEST",
                    NameEn = "Workflow Test",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var users = new[]
                {
                    User(companyId, "wf-admin", "Workflow Admin"),
                    User(companyId, "wf-maker", "Workflow Maker"),
                    User(companyId, "wf-checker", "Workflow Checker")
                };
                context.Users.AddRange(users);
                await context.SaveChangesAsync(cancellationToken);

                adminUserId = users[0].Id;
                makerUserId = users[1].Id;
                checkerUserId = users[2].Id;
            }

            var store = new EfWorkflowStore(connectionString);
            var administration = new WorkflowAdministrationService(store);
            var runtime = new WorkflowService(store);
            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

            var policyResult = await administration.CreatePolicyAsync(
                Actor(
                    companyId,
                    adminUserId,
                    now,
                    PermissionKeys.WorkflowManagePolicies),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        "manual-journal",
                        "ManualJournal",
                        true,
                        [
                            new WorkflowThresholdRoute(
                                0m,
                                null,
                                [
                                    new WorkflowApprovalStepDefinition(
                                        1,
                                        PermissionKeys.WorkflowApproveSupervisor)
                                ])
                        ]),
                    now.AddDays(-1),
                    null),
                cancellationToken);

            Assert.Equal(WorkflowAdministrationOperationStatus.Success, policyResult.Status);

            var submit = await runtime.SubmitAsync(
                Actor(
                    companyId,
                    makerUserId,
                    now.AddMinutes(1),
                    PermissionKeys.WorkflowSubmit,
                    PermissionKeys.WorkflowView),
                new SubmitWorkflowCommand(
                    "manual-journal",
                    "ManualJournal",
                    42,
                    100.000m,
                    1,
                    PayloadHash),
                cancellationToken);

            Assert.Equal(WorkflowOperationStatus.Success, submit.Status);
            Assert.NotNull(submit.Workflow);
            Assert.Equal(WorkflowState.Submitted, submit.Workflow!.State);

            var decision = await runtime.DecideAsync(
                Actor(
                    companyId,
                    checkerUserId,
                    now.AddMinutes(2),
                    PermissionKeys.WorkflowDecide,
                    PermissionKeys.WorkflowApproveSupervisor),
                submit.Workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    submit.Workflow.PayloadVersion,
                    submit.Workflow.PayloadHash,
                    submit.Workflow.RowVersion,
                    null),
                cancellationToken);

            Assert.Equal(WorkflowOperationStatus.Success, decision.Status);
            Assert.Equal(WorkflowState.Approved, decision.Workflow?.State);
            Assert.Equal(checkerUserId, decision.Workflow?.Steps.Single().DecidedByUserId);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(6, await WorkflowTableCountAsync(verification, cancellationToken));
            var eventTypes = await verification.AuditEvents
                .Where(entry =>
                    entry.CompanyId == companyId &&
                    entry.EntityType.StartsWith("Workflow"))
                .Select(entry => entry.EventType)
                .ToArrayAsync(cancellationToken);

            Assert.Contains("WORKFLOW_POLICY_CREATED", eventTypes);
            Assert.Contains("WORKFLOW_SUBMITTED", eventTypes);
            Assert.Contains("WORKFLOW_APPROVED_STEP", eventTypes);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static WorkflowActor Actor(
        long companyId,
        long userId,
        DateTime occurredAtUtc,
        params string[] permissions) =>
        new(
            companyId,
            userId,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.NewGuid(),
            occurredAtUtc);

    private static ApplicationUser User(
        long companyId,
        string username,
        string displayName) =>
        new()
        {
            CompanyId = companyId,
            Username = username,
            DisplayName = displayName,
            PasswordHash = "TEST-HASH",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static async Task<int> WorkflowTableCountAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*) AS [Value]
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            WHERE s.name = N'wf'
            """)
            .SingleAsync(cancellationToken);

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
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for workflow SQL integration tests.")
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
}
