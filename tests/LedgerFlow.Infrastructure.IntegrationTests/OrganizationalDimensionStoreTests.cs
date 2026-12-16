using LedgerFlow.Application.Dimensions;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class OrganizationalDimensionStoreTests
{
    [Fact]
    public async Task ManagedDimensionAndPolicyWorkflowIsCompanyScopedAuditedAndEffectiveDated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDimensionStore_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long accountId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = NewCompany("DIM-STORE-A", "Dimension Store A");
                var secondCompany = NewCompany("DIM-STORE-B", "Dimension Store B");
                context.Companies.AddRange(company, secondCompany);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "dimension.store.test",
                    DisplayName = "Dimension Store Test",
                    PasswordHash = "test-only",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var account = new Account
                {
                    CompanyId = companyId,
                    Code = "5100-DIM",
                    NameEn = "Dimension Expense",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.Add(account);
                await context.SaveChangesAsync(cancellationToken);
                accountId = account.Id;
            }

            var store = new EfOrganizationalDimensionStore(connectionString);
            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
            var correlationId = Guid.Parse("C3359BD4-7647-4AFA-B519-A9BD30C70C76");

            var created = await store.CreateAsync(
                companyId,
                userId,
                correlationId,
                now,
                OrganizationalDimensionType.CostCenter,
                new OrganizationalDimensionMutation(
                    "OPS",
                    "Operations",
                    "العمليات",
                    new DateOnly(2026, 1, 1),
                    null),
                cancellationToken);

            Assert.Equal(DimensionStoreWriteStatus.Success, created.Status);
            Assert.NotNull(created.Dimension);
            Assert.NotEmpty(created.Dimension.RowVersion);

            var search = await store.SearchAsync(
                companyId,
                new OrganizationalDimensionSearchCriteria(
                    OrganizationalDimensionType.CostCenter,
                    "oper",
                    true,
                    new DateOnly(2026, 12, 8),
                    1,
                    50),
                cancellationToken);

            var item = Assert.Single(search.Items);
            Assert.Equal("OPS", item.Code);
            Assert.Equal("العمليات", item.NameAr);

            var normalizedArabicSearch = await store.SearchAsync(
                companyId,
                new OrganizationalDimensionSearchCriteria(
                    OrganizationalDimensionType.CostCenter,
                    "الـعَمَلِيَّات",
                    true,
                    new DateOnly(2026, 12, 8),
                    1,
                    50),
                cancellationToken);
            var normalizedArabicDimension = Assert.Single(normalizedArabicSearch.Items);
            Assert.Equal(item.Id, normalizedArabicDimension.Id);

            var otherCompany = await store.SearchAsync(
                secondCompanyId,
                new OrganizationalDimensionSearchCriteria(
                    OrganizationalDimensionType.CostCenter,
                    null,
                    false,
                    null,
                    1,
                    50),
                cancellationToken);

            Assert.Empty(otherCompany.Items);

            var updated = await store.UpdateAsync(
                companyId,
                item.Id,
                userId,
                correlationId,
                now.AddMinutes(1),
                OrganizationalDimensionType.CostCenter,
                new OrganizationalDimensionMutation(
                    "OPS",
                    "Operations Updated",
                    "العمليات المحدثة",
                    new DateOnly(2026, 1, 1),
                    null),
                item.RowVersion,
                cancellationToken);

            Assert.Equal(DimensionStoreWriteStatus.Success, updated.Status);
            Assert.Equal("Operations Updated", updated.Dimension?.NameEn);

            var deactivated = await store.SetActiveAsync(
                companyId,
                item.Id,
                userId,
                correlationId,
                now.AddMinutes(2),
                OrganizationalDimensionType.CostCenter,
                false,
                updated.Dimension!.RowVersion,
                cancellationToken);

            Assert.Equal(DimensionStoreWriteStatus.Success, deactivated.Status);
            Assert.False(deactivated.Dimension!.IsActive);

            var activeSearch = await store.SearchAsync(
                companyId,
                new OrganizationalDimensionSearchCriteria(
                    OrganizationalDimensionType.CostCenter,
                    null,
                    true,
                    new DateOnly(2026, 12, 8),
                    1,
                    50),
                cancellationToken);

            Assert.Empty(activeSearch.Items);

            var policy = await store.CreatePolicyAsync(
                companyId,
                userId,
                correlationId,
                now.AddMinutes(3),
                new DimensionPolicyMutation(
                    DimensionPolicyTargetType.Account,
                    accountId,
                    null,
                    OrganizationalDimensionType.CostCenter,
                    DimensionRequirement.Required,
                    new DateOnly(2026, 1, 1),
                    null),
                cancellationToken);

            Assert.Equal(DimensionStoreWriteStatus.Success, policy.Status);
            Assert.NotNull(policy.Policy);

            var effectivePolicies = await store.ListEffectivePoliciesAsync(
                companyId,
                new DateOnly(2026, 12, 8),
                cancellationToken);

            var effective = Assert.Single(effectivePolicies);
            Assert.Equal(DimensionRequirement.Required, effective.Requirement);
            Assert.Equal(accountId, effective.AccountId);

            await using var verification = CreateContext(connectionString);
            var auditTypes = await verification.AuditEvents
                .AsNoTracking()
                .Where(entry => entry.CompanyId == companyId)
                .Select(entry => entry.EventType)
                .ToArrayAsync(cancellationToken);

            Assert.Contains("DIMENSION_CREATED", auditTypes);
            Assert.Contains("DIMENSION_CHANGED", auditTypes);
            Assert.Contains("DIMENSION_DEACTIVATED", auditTypes);
            Assert.Contains("DIMENSION_POLICY_CREATED", auditTypes);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Company NewCompany(string code, string nameEn) =>
        new()
        {
            Code = code,
            NameEn = nameEn,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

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
                "LEDGERFLOW_TEST_CONNECTION is required for dimension store tests.")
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
