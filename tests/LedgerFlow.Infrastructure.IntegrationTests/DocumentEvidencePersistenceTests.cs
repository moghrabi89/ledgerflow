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
    public async Task EvidenceUploadVersionAndDownloadPreserveScanPrivacyHashAndAuditEvidence()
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
            var fixture = await SeedAsync(
                context,
                DataClassification.SensitivePersonal,
                new DateOnly(2026, 12, 9),
                2555,
                new DateOnly(2033, 12, 8),
                cancellationToken);

            var service = Service(connectionString, storageRoot);
            var actor = Actor(fixture.CompanyId, fixture.UserId);

            var firstBytes = Encoding.UTF8.GetBytes("document-evidence-v1");
            await using var firstStream = new MemoryStream(firstBytes, writable: false);
            var created = await service.CreateAsync(
                actor,
                new CreateDocumentEvidenceCommand(
                    "JournalEntry",
                    fixture.RecordId,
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
            Assert.Equal("integration-test-scanner", created.Value.LatestVersion.MalwareScanEngine);
            Assert.NotNull(created.Value.LatestVersion.MalwareScannedAtUtc);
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
            var auditTypes = await verification.AuditEvents
                .AsNoTracking()
                .Where(row =>
                    row.CompanyId == fixture.CompanyId &&
                    row.EntityType == "DocumentEvidence" &&
                    row.EntityId == evidence.Id)
                .Select(row => row.EventType)
                .ToArrayAsync(cancellationToken);

            Assert.Equal(fixture.GovernedRecordId, evidence.PrivacyGovernedRecordId);
            Assert.Equal((byte)DataClassification.SensitivePersonal, evidence.Classification);
            Assert.Equal(2, evidence.CurrentVersionNumber);
            Assert.Equal(2, versions.Length);
            Assert.NotEqual(versions[0].StorageKey, versions[1].StorageKey);
            Assert.All(versions, row =>
            {
                Assert.Equal(64, row.ContentHashSha256.Length);
                Assert.Equal((byte)DocumentMalwareScanVerdict.Clean, row.MalwareScanStatus);
                Assert.Equal("integration-test-scanner", row.MalwareScanEngine);
                Assert.NotNull(row.MalwareScannedAtUtc);
            });
            Assert.Contains("DOCUMENT_EVIDENCE_UPLOADED", auditTypes);
            Assert.Contains("DOCUMENT_EVIDENCE_VERSION_ADDED", auditTypes);
            Assert.Contains("DOCUMENT_EVIDENCE_RESTRICTED_DOWNLOADED", auditTypes);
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

    [Fact]
    public async Task ControlledDeletionBlocksLegalHoldThenPurgesAfterReleaseAndRetentionExpiry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDocumentsDelete_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var storageRoot = Path.Combine(
            Path.GetTempPath(),
            "ledgerflow-documents-delete-" + Guid.NewGuid().ToString("N"));

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedAsync(
                context,
                DataClassification.Internal,
                new DateOnly(2020, 1, 1),
                1,
                new DateOnly(2020, 1, 2),
                cancellationToken);

            var service = Service(connectionString, storageRoot);
            var actor = Actor(fixture.CompanyId, fixture.UserId);

            var bytes = Encoding.UTF8.GetBytes("expired-document-evidence");
            await using var uploadStream = new MemoryStream(bytes, writable: false);
            var created = await service.CreateAsync(
                actor,
                new CreateDocumentEvidenceCommand(
                    "JournalEntry",
                    fixture.RecordId,
                    "SupportingEvidence",
                    "expired.pdf",
                    "application/pdf",
                    bytes.LongLength,
                    uploadStream,
                    DataClassification.Internal,
                    1,
                    null),
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);
            Assert.NotNull(created.Value);

            await using (var holdContext = CreateContext(connectionString))
            {
                holdContext.PrivacyLegalHolds.Add(new PrivacyLegalHold
                {
                    CompanyId = fixture.CompanyId,
                    PrivacyGovernedRecordId = fixture.GovernedRecordId,
                    HoldKey = "DOC-HOLD-001",
                    Reason = "Preserve evidence for review.",
                    PlacedAtUtc = actor.OccurredAtUtc.AddMinutes(-1),
                    PlacedByUserId = fixture.UserId
                });
                await holdContext.SaveChangesAsync(cancellationToken);
            }

            var blocked = await service.DeleteAsync(
                actor,
                new DeleteDocumentEvidenceCommand(
                    created.Value.Id,
                    "Retention disposal review approved.",
                    created.Value.RowVersion),
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.LegalHoldBlocked, blocked.Status);

            await using (var releaseContext = CreateContext(connectionString))
            {
                var hold = await releaseContext.PrivacyLegalHolds
                    .SingleAsync(cancellationToken);
                hold.ReleasedAtUtc = actor.OccurredAtUtc.AddSeconds(-1);
                hold.ReleasedByUserId = fixture.UserId;
                hold.ReleaseReason = "Review complete.";
                await releaseContext.SaveChangesAsync(cancellationToken);
            }

            var current = await service.GetAsync(
                actor,
                created.Value.Id,
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, current.Status);
            Assert.NotNull(current.Value);

            var deleted = await service.DeleteAsync(
                actor,
                new DeleteDocumentEvidenceCommand(
                    current.Value.Id,
                    "Retention disposal review approved.",
                    current.Value.RowVersion),
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, deleted.Status);

            var after = await service.GetAsync(
                actor,
                created.Value.Id,
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.NotFound, after.Status);

            await using var verification = CreateContext(connectionString);
            var evidence = await verification.DocumentEvidences
                .AsNoTracking()
                .SingleAsync(cancellationToken);
            var storageKeys = await verification.DocumentEvidenceVersions
                .AsNoTracking()
                .Where(row => row.DocumentEvidenceId == evidence.Id)
                .Select(row => row.StorageKey)
                .ToArrayAsync(cancellationToken);
            var auditTypes = await verification.AuditEvents
                .AsNoTracking()
                .Where(row =>
                    row.CompanyId == fixture.CompanyId &&
                    row.EntityType == "DocumentEvidence" &&
                    row.EntityId == evidence.Id)
                .Select(row => row.EventType)
                .ToArrayAsync(cancellationToken);

            Assert.NotNull(evidence.DeletionRequestedAtUtc);
            Assert.NotNull(evidence.DeletionRequestedByUserId);
            Assert.NotNull(evidence.DeletedAtUtc);
            Assert.Equal("Retention disposal review approved.", evidence.DeletionReason);
            Assert.All(
                storageKeys,
                key => Assert.False(File.Exists(StoragePath(storageRoot, key))));
            Assert.Contains("DOCUMENT_EVIDENCE_DELETION_AUTHORIZED", auditTypes);
            Assert.Contains("DOCUMENT_EVIDENCE_DELETED", auditTypes);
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

    private static DocumentEvidenceService Service(
        string connectionString,
        string storageRoot) =>
        new(
            new EfDocumentEvidenceStore(connectionString),
            new FileSystemDocumentBinaryStore(storageRoot),
            new CleanDocumentMalwareScanner(),
            new DocumentStorageOptions(storageRoot, 1024 * 1024));

    private static DocumentEvidenceActor Actor(long companyId, long userId) =>
        new(
            companyId,
            userId,
            new HashSet<string>(StringComparer.Ordinal)
            {
                PermissionKeys.DocumentsView,
                PermissionKeys.DocumentsDownload,
                PermissionKeys.DocumentsManage,
                PermissionKeys.DocumentsDelete,
                PermissionKeys.DocumentsRestricted
            },
            Guid.NewGuid(),
            new DateTime(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc));

    private static async Task<Fixture> SeedAsync(
        LedgerFlowDbContext context,
        DataClassification classification,
        DateOnly recordDate,
        int retentionDays,
        DateOnly retentionUntil,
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
            MinimumClassification = (byte)classification,
            EffectiveFrom = new DateOnly(2019, 1, 1),
            RetentionDays = retentionDays,
            IsActive = true,
            CreatedByUserId = user.Id
        };
        context.PrivacyRetentionPolicies.Add(policy);
        await context.SaveChangesAsync(cancellationToken);

        const long recordId = 42;
        var governed = new PrivacyGovernedRecord
        {
            CompanyId = company.Id,
            RecordType = "JournalEntry",
            RecordId = recordId,
            Classification = (byte)classification,
            RetentionPolicyId = policy.Id,
            RecordDate = recordDate,
            RetentionUntil = retentionUntil,
            CreatedByUserId = user.Id
        };
        context.PrivacyGovernedRecords.Add(governed);
        await context.SaveChangesAsync(cancellationToken);

        return new(
            company.Id,
            user.Id,
            governed.Id,
            recordId,
            retentionUntil);
    }

    private static string StoragePath(string root, string storageKey) =>
        Path.Combine(
            [root, .. storageKey.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private sealed record Fixture(
        long CompanyId,
        long UserId,
        long GovernedRecordId,
        long RecordId,
        DateOnly RetentionUntil);

    private sealed class CleanDocumentMalwareScanner : IDocumentMalwareScanner
    {
        public Task<DocumentMalwareScanResult> ScanAsync(
            DocumentMalwareScanRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                new DocumentMalwareScanResult(
                    DocumentMalwareScanVerdict.Clean,
                    "integration-test-scanner",
                    "integration-test-signatures",
                    null,
                    null));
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
