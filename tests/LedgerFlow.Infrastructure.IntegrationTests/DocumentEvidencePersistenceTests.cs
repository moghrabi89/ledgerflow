using System.Text;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Documents;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class DocumentEvidencePersistenceTests
{
    [Fact]
    public async Task EvidenceUploadVersionAndDownloadPreservePrivacyAndHashIntegrity()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDocuments_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var storageRoot = Path.Combine(
            Path.GetTempPath(),
            "ledgerflow-documents-" + Guid.NewGuid().ToString("N"));

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedAsync(context, cancellationToken);

            var service = new DocumentEvidenceService(
                new EfDocumentEvidenceStore(connectionString),
                new FileSystemDocumentBinaryStore(storageRoot),
                new DocumentStorageOptions(storageRoot, 1024 * 1024));

            var actor = new DocumentEvidenceActor(
                fixture.CompanyId,
                fixture.UserId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.DocumentsView,
                    PermissionKeys.DocumentsDownload,
                    PermissionKeys.DocumentsManage,
                    PermissionKeys.DocumentsRestricted
                },
                Guid.NewGuid(),
                DateTime.UtcNow);

            var firstBytes = Encoding.UTF8.GetBytes("document-evidence-v1");
            await using var firstStream = new MemoryStream(firstBytes, writable: false);
            var created = await service.CreateAsync(
                actor,
                new CreateDocumentEvidenceCommand(
                    "JournalEntry",
                    42,
                    "SupportingEvidence",
                    "invoice-v1.pdf",
                    "application/pdf",
                    firstBytes.LongLength,
                    firstStream,
                    DataClassification.Internal,
                    365,
                    null),
                cancellationToken);

            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
            Assert.NotNull(created.Value);
            Assert.Equal(DataClassification.SensitivePersonal, created.Value.Classification);
            Assert.Equal(fixture.RetentionUntil, created.Value.RetentionUntil);
            Assert.Equal(1, created.Value.CurrentVersionNumber);

            var secondBytes = Encoding.UTF8.GetBytes("document-evidence-v2");
            await using var secondStream = new MemoryStream(secondBytes, writable: false);
            var versioned = await service.AddVersionAsync(
                actor,
                new AddDocumentEvidenceVersionCommand(
                    created.Value.Id,
                    "invoice-v2.pdf",
                    "application/pdf",
                    secondBytes.LongLength,
                    secondStream,
                    null),
                cancellationToken);

            Assert.Equal(DocumentEvidenceOperationStatus.Success, versioned.Status);
            Assert.NotNull(versioned.Value);
            Assert.Equal(2, versioned.Value.CurrentVersionNumber);

            var downloaded = await service.DownloadAsync(
                actor,
                created.Value.Id,
                null,
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, downloaded.Status);
            Assert.NotNull(downloaded.Value);

            await using var downloadedStream = downloaded.Value.Content;
            using var memory = new MemoryStream();
            await downloadedStream.CopyToAsync(memory, cancellationToken);
            Assert.Equal(secondBytes, memory.ToArray());

            await using var verification = CreateContext(connectionString);
            var evidence = await verification.DocumentEvidences
                .AsNoTracking()
                .SingleAsync(cancellationToken);
            var versions = await verification.DocumentEvidenceVersions
                .AsNoTracking()
                .OrderBy(row => row.VersionNumber)
                .ToArrayAsync(cancellationToken);

            Assert.Equal(fixture.GovernedRecordId, evidence.PrivacyGovernedRecordId);
            Assert.Equal((byte)DataClassification.SensitivePersonal, evidence.Classification);
            Assert.Equal(2, evidence.CurrentVersionNumber);
            Assert.Equal(2, versions.Length);
            Assert.NotEqual(versions[0].StorageKey, versions[1].StorageKey);
            Assert.All(versions, row => Assert.Equal(64, row.ContentHashSha256.Length));
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }

            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<Fixture> SeedAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        var company = new Company
        {
            Code = "DOCS",
            NameEn = "Document Evidence Test",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "document-admin",
            DisplayName = "Document Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        var policy = new PrivacyRetentionPolicy
        {
            CompanyId = company.Id,
            PolicyKey = "DOCUMENT-EVIDENCE",
            MinimumClassification = (byte)DataClassification.SensitivePersonal,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            RetentionDays = 2555,
            IsActive = true,
            CreatedByUserId = user.Id
        };
        context.PrivacyRetentionPolicies.Add(policy);
        await context.SaveChangesAsync(cancellationToken);

        var retentionUntil = new DateOnly(2033, 12, 8);
        var governed = new PrivacyGovernedRecord
        {
            CompanyId = company.Id,
            RecordType = "JournalEntry",
            RecordId = 42,
            Classification = (byte)DataClassification.SensitivePersonal,
            RetentionPolicyId = policy.Id,
            RecordDate = new DateOnly(2026, 12, 9),
            RetentionUntil = retentionUntil,
            CreatedByUserId = user.Id
        };
        context.PrivacyGovernedRecords.Add(governed);
        await context.SaveChangesAsync(cancellationToken);

        return new(company.Id, user.Id, governed.Id, retentionUntil);
    }

    private sealed record Fixture(
        long CompanyId,
        long UserId,
        long GovernedRecordId,
        DateOnly RetentionUntil);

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
