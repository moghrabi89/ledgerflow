using System.Text;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Integrations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class IntegrationImportStagingPersistenceTests
{
    [Fact]
    public async Task CsvImportStagesOnlyValidatedUniqueRowsAndNeverMutatesAccountingTruth()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = string.Concat(
            "LedgerFlowImportStage_",
            Guid.NewGuid().ToString("N"));
        var connectionString = WithDatabase(
            masterConnectionString,
            databaseName);

        try
        {
            long companyId;
            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);
                var company = new Company
                {
                    Code = "IMPORT",
                    NameEn = "Import Staging Test",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;
            }

            var profile = new IntegrationImportMappingProfile(
                "BANK_IMPORT",
                new IntegrationContractVersion(1, 0),
                [
                    new IntegrationImportColumnMapping(
                        "External Id",
                        "ExternalId",
                        required: true),
                    new IntegrationImportColumnMapping(
                        "Amount",
                        "AmountText",
                        required: true)
                ],
                ["External Id"]);
            var content = Encoding.UTF8.GetBytes(
                string.Join(
                    "\r\n",
                    "External Id,Amount,Description",
                    "TX-1,10.500,first",
                    "TX-1,11.000,duplicate",
                    "TX-2,,missing",
                    "TX-3,30.000,third"));

            var service = new IntegrationImportStagingService(
                new EfIntegrationStateStore(connectionString),
                new IntegrationTabularReaderRegistry(
                    [
                        new CsvIntegrationTabularReader(),
                        new XlsxIntegrationTabularReader()
                    ]),
                TimeProvider.System,
                IntegrationImportReadLimits.SafeDefault);

            var request = new IntegrationImportStageRequest(
                companyId,
                "BANK.API",
                Guid.NewGuid(),
                "bank-import.csv",
                "text/csv",
                profile,
                content);

            var first = await service.StageAsync(
                request,
                cancellationToken);
            Assert.Equal(
                IntegrationImportStageStatus.PartiallyStaged,
                first.Status);
            Assert.Equal(2, first.StagedRows);
            Assert.Equal(1, first.DuplicateRows);
            Assert.Equal(1, first.RejectedRows);

            var second = await service.StageAsync(
                new IntegrationImportStageRequest(
                    companyId,
                    "BANK.API",
                    Guid.NewGuid(),
                    "bank-import.csv",
                    "text/csv",
                    profile,
                    content),
                cancellationToken);
            Assert.Equal(
                IntegrationImportStageStatus.Rejected,
                second.Status);
            Assert.Equal(0, second.StagedRows);
            Assert.Equal(3, second.DuplicateRows);
            Assert.Equal(1, second.RejectedRows);

            await using var readback = CreateContext(connectionString);
            Assert.Equal(
                2,
                await readback.IntegrationInboxMessages.CountAsync(
                    cancellationToken));
            Assert.Equal(
                2,
                await readback.IntegrationAuditRecords.CountAsync(
                    cancellationToken));
            Assert.Equal(
                0,
                await readback.JournalEntries.CountAsync(
                    cancellationToken));
            Assert.Equal(
                0,
                await readback.Vouchers.CountAsync(
                    cancellationToken));

            var stagedRows = await readback.IntegrationInboxMessages
                .AsNoTracking()
                .OrderBy(row => row.Id)
                .ToArrayAsync(cancellationToken);
            Assert.All(
                stagedRows,
                row =>
                {
                    Assert.Equal(
                        (byte)LedgerFlow.Domain.Integrations.IntegrationInboxStatus.Pending,
                        row.Status);
                    Assert.Equal("BANK.API", row.SystemKey);
                    Assert.StartsWith(
                        "IMPORT:BANK_IMPORT:1.0:",
                        row.ExternalId,
                        StringComparison.Ordinal);
                    Assert.Equal(64, row.IdentityKeySha256.Length);
                    Assert.Equal(64, row.PayloadHashSha256.Length);
                });
        }
        finally
        {
            DropDatabase(
                masterConnectionString,
                databaseName);
        }
    }

    private static LedgerFlowDbContext CreateContext(
        string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable(
            "LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string WithDatabase(
        string connectionString,
        string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(
        string masterConnectionString,
        string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(
            masterConnectionString);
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
        command.Parameters.AddWithValue(
            "@DatabaseName",
            databaseName);
        command.ExecuteNonQuery();
    }
}
