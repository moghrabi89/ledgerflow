using System.Text.Json;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class CompanySettingsStoreTests
{
    [Fact]
    public async Task SettingsUpdateIsAtomicAuditedAndRejectsAStaleRowVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompanySettings_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "DEMO",
                    NameEn = "Demo Company",
                    NameAr = "الشركة التجريبية",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                context.CompanySettings.Add(new CompanySettings
                {
                    CompanyId = companyId,
                    DefaultFiscalStartMonth = 1,
                    DefaultFiscalStartDay = 1,
                    RetentionYears = 5,
                    LegalHoldEnabled = false,
                    AllowSoftClose = false,
                    RequireReversalReason = true,
                    TimeZoneId = "Asia/Amman",
                    CreatedAtUtc = DateTime.UtcNow,
                    UpdatedAtUtc = DateTime.UtcNow
                });

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "settings-admin",
                    DisplayName = "Settings Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfCompanySettingsStore(connectionString);
            var companyProfile = await store.GetCompanyAsync(companyId, cancellationToken)
                ?? throw new InvalidOperationException("Company profile was not persisted.");
            var original = await store.GetSettingsAsync(companyId, cancellationToken)
                ?? throw new InvalidOperationException("Company settings were not persisted.");

            Assert.Equal("JOD", companyProfile.BaseCurrencyCode);
            Assert.Equal((byte)3, companyProfile.CurrencyScale);
            Assert.Equal("الشركة التجريبية", companyProfile.NameAr);
            Assert.Equal(8, original.RowVersion.Length);

            var occurredAtUtc = new DateTime(2026, 12, 6, 12, 30, 0, DateTimeKind.Utc);
            var correlationId = Guid.Parse("1f332e97-1882-4213-860b-e0f92f1163aa");
            var mutation = new CompanySettingsMutation(
                4,
                1,
                7,
                true,
                true,
                true,
                "Asia/Amman",
                "Financial Reports",
                "التقارير المالية",
                "ledgerflow.png");

            var updated = await store.UpdateSettingsAsync(
                companyId,
                userId,
                correlationId,
                occurredAtUtc,
                mutation,
                original.RowVersion,
                cancellationToken);
            var updatedSettings = updated.Settings
                ?? throw new InvalidOperationException("Updated settings response was empty.");

            Assert.Equal(CompanySettingsStoreUpdateStatus.Updated, updated.Status);
            Assert.Equal((short)7, updatedSettings.RetentionYears);
            Assert.True(updatedSettings.LegalHoldEnabled);
            Assert.Equal("Financial Reports", updatedSettings.ReportHeaderEn);
            Assert.Equal("التقارير المالية", updatedSettings.ReportHeaderAr);
            Assert.Equal("ledgerflow.png", updatedSettings.ReportLogoAssetName);
            Assert.NotEqual(
                Convert.ToHexString(original.RowVersion),
                Convert.ToHexString(updatedSettings.RowVersion));

            var stale = await store.UpdateSettingsAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(1),
                mutation with { RetentionYears = 8 },
                original.RowVersion,
                cancellationToken);

            Assert.Equal(CompanySettingsStoreUpdateStatus.ConcurrencyConflict, stale.Status);

            await using var verification = CreateContext(connectionString);
            var persisted = await verification.CompanySettings
                .AsNoTracking()
                .SingleAsync(candidate => candidate.CompanyId == companyId, cancellationToken);
            var auditEvents = await verification.AuditEvents
                .AsNoTracking()
                .Where(candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.EventType == "COMPANY_SETTINGS_CHANGED")
                .ToArrayAsync(cancellationToken);

            Assert.Equal((short)7, persisted.RetentionYears);
            Assert.True(persisted.LegalHoldEnabled);
            Assert.Equal("Financial Reports", persisted.ReportHeaderEn);
            Assert.Equal("التقارير المالية", persisted.ReportHeaderAr);
            Assert.Equal("ledgerflow.png", persisted.ReportLogoAssetName);
            Assert.Single(auditEvents);
            Assert.True(auditEvents[0].UserId.HasValue);
            Assert.Equal(userId, auditEvents[0].UserId.GetValueOrDefault());
            Assert.Equal(correlationId, auditEvents[0].CorrelationId);

            var beforeJson = auditEvents[0].BeforeJson
                ?? throw new InvalidOperationException("Settings audit BeforeJson was not captured.");
            var afterJson = auditEvents[0].AfterJson
                ?? throw new InvalidOperationException("Settings audit AfterJson was not captured.");
            using var beforeDocument = JsonDocument.Parse(beforeJson);
            using var afterDocument = JsonDocument.Parse(afterJson);
            Assert.Equal(5, beforeDocument.RootElement.GetProperty("RetentionYears").GetInt32());
            Assert.Equal(7, afterDocument.RootElement.GetProperty("RetentionYears").GetInt32());
            Assert.Equal(
                "ledgerflow.png",
                afterDocument.RootElement.GetProperty("ReportLogoAssetName").GetString());
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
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
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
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
