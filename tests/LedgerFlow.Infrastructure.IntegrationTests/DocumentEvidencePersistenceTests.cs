using System.Text;
using LedgerFlow.Application.Documents;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Domain.Vouchers;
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

            var firstBytes = Encoding.UTF8.GetBytes("%PDF-1.7\ndocument-evidence-v1");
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

            var secondBytes = Encoding.UTF8.GetBytes("%PDF-1.7\ndocument-evidence-v2");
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

            var bytes = Encoding.UTF8.GetBytes("%PDF-1.7\nexpired-document-evidence");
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

    [Fact]
    public async Task GovernanceProvisioningUsesConfiguredPolicyRejectsDraftAndStrengthensPartyLinkedVoucher()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDocumentGovernance_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var storageRoot = Path.Combine(
            Path.GetTempPath(),
            "ledgerflow-document-governance-" + Guid.NewGuid().ToString("N"));

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);

            var company = new Company
            {
                Code = "DGOV",
                NameEn = "Document Governance Test",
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
                Username = "document-governance-admin",
                DisplayName = "Document Governance Admin",
                PasswordHash = "integration-test-hash",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Users.Add(user);
            await context.SaveChangesAsync(cancellationToken);

            var policy = new PrivacyRetentionPolicy
            {
                CompanyId = company.Id,
                PolicyKey = "ACCOUNTING-EVIDENCE",
                MinimumClassification = (byte)DataClassification.Internal,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RetentionDays = 365,
                IsActive = true,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow
            };
            var fiscalYear = new FiscalYear
            {
                CompanyId = company.Id,
                Code = "FY2026",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = 0,
                IsCurrent = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            var account = new Account
            {
                CompanyId = company.Id,
                Code = "1100",
                NameEn = "Cash",
                AccountClass = (byte)AccountClass.Asset,
                NormalBalance = "D",
                IsPostingAccount = true,
                IsActive = true,
                RequiresParty = false,
                PartyRoleRequirement = 0,
                IsCashAccount = true,
                IsBankAccount = false,
                IsControlAccount = false,
                ControlAccountType = 0,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.PrivacyRetentionPolicies.Add(policy);
            context.FiscalYears.Add(fiscalYear);
            context.Accounts.Add(account);
            await context.SaveChangesAsync(cancellationToken);

            var period = new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fiscalYear.Id,
                PeriodNo = 12,
                Name = "December 2026",
                StartDate = new DateOnly(2026, 12, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = 0
            };
            context.AccountingPeriods.Add(period);
            await context.SaveChangesAsync(cancellationToken);

            var postedJournal = new JournalEntry
            {
                CompanyId = company.Id,
                JournalNo = "JV-2026-DOC-001",
                JournalType = (byte)JournalType.General,
                DocumentDate = new DateOnly(2026, 12, 10),
                PostingDate = new DateOnly(2026, 12, 10),
                FiscalYearId = fiscalYear.Id,
                AccountingPeriodId = period.Id,
                Description = "Posted evidence parent",
                Status = (byte)JournalStatus.Posted,
                TotalDebit = 100.000m,
                TotalCredit = 100.000m,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
                PostedByUserId = user.Id,
                PostedAtUtc = DateTime.UtcNow
            };
            var draftJournal = new JournalEntry
            {
                CompanyId = company.Id,
                JournalType = (byte)JournalType.General,
                DocumentDate = new DateOnly(2026, 12, 10),
                PostingDate = new DateOnly(2026, 12, 10),
                FiscalYearId = fiscalYear.Id,
                AccountingPeriodId = period.Id,
                Description = "Discardable Draft",
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow
            };
            var postedVoucher = new Voucher
            {
                CompanyId = company.Id,
                VoucherType = "P",
                VoucherNo = "PV-2026-DOC-001",
                VoucherDate = new DateOnly(2026, 12, 10),
                PostingDate = new DateOnly(2026, 12, 10),
                CashBankAccountId = account.Id,
                CounterpartyName = "Named counterparty",
                PaymentMethod = (byte)PaymentMethod.BankTransfer,
                Description = "Party-linked posted voucher",
                Amount = 10m,
                Status = (byte)VoucherStatus.Posted,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow,
                PostedByUserId = user.Id,
                PostedAtUtc = DateTime.UtcNow
            };
            context.JournalEntries.AddRange(postedJournal, draftJournal);
            context.Vouchers.Add(postedVoucher);
            await context.SaveChangesAsync(cancellationToken);

            var binaryStore = new FileSystemDocumentBinaryStore(storageRoot);
            var provisioner = new EfDocumentEvidenceGovernanceProvisioner(
                connectionString,
                new DocumentEvidenceGovernanceOptions(
                    "ACCOUNTING-EVIDENCE",
                    DataClassification.Confidential,
                    DataClassification.SensitivePersonal));
            var service = new DocumentEvidenceService(
                new EfDocumentEvidenceStore(connectionString),
                binaryStore,
                new CleanDocumentMalwareScanner(),
                new DocumentStorageOptions(storageRoot, 1024 * 1024),
                provisioner);
            var actor = Actor(company.Id, user.Id);

            // Seed a weaker pre-existing governed record for postedJournal so provisioning must strengthen it.
            await using (var preExisting = CreateContext(connectionString))
            {
                var retentionPolicyId = await preExisting.PrivacyRetentionPolicies
                    .Where(p => p.CompanyId == company.Id && p.PolicyKey == "ACCOUNTING-EVIDENCE")
                    .Select(p => p.Id)
                    .SingleAsync(cancellationToken);
                preExisting.PrivacyGovernedRecords.Add(new PrivacyGovernedRecord
                {
                    CompanyId = company.Id,
                    RecordType = "JournalEntry",
                    RecordId = postedJournal.Id,
                    Classification = (byte)DataClassification.Internal,
                    RetentionPolicyId = retentionPolicyId,
                    RecordDate = new DateOnly(2026, 12, 10),
                    RetentionUntil = new DateOnly(2027, 1, 9),
                    CreatedByUserId = user.Id,
                    CreatedAtUtc = DateTime.UtcNow
                });
                await preExisting.SaveChangesAsync(cancellationToken);
            }

            var strengthenedJournalPolicy = await service.GetPolicyAsync(
                actor,
                "JournalEntry",
                postedJournal.Id,
                cancellationToken);
            Assert.Equal(
                DocumentEvidenceOperationStatus.Success,
                strengthenedJournalPolicy.Status);
            Assert.NotNull(strengthenedJournalPolicy.Value);
            Assert.Equal(
                DataClassification.Confidential,
                strengthenedJournalPolicy.Value.Classification);
            Assert.Equal(
                new DateOnly(2027, 12, 10),
                strengthenedJournalPolicy.Value.RetentionUntil);

            // SQL trigger 51073 must reject weakening a strengthened governed record.
            await using (var weakened = CreateContext(connectionString))
            {
                var governedJournal = await weakened.PrivacyGovernedRecords
                    .SingleAsync(
                        row =>
                            row.CompanyId == company.Id &&
                            row.RecordType == "JournalEntry" &&
                            row.RecordId == postedJournal.Id,
                        cancellationToken);
                governedJournal.Classification = (byte)DataClassification.Internal;
                governedJournal.RetentionUntil = new DateOnly(2027, 1, 9);
                await Assert.ThrowsAsync<DbUpdateException>(() => weakened.SaveChangesAsync(cancellationToken));
            }

            var voucherPolicy = await service.GetPolicyAsync(
                actor,
                "Voucher",
                postedVoucher.Id,
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, voucherPolicy.Status);
            Assert.NotNull(voucherPolicy.Value);
            Assert.Equal(DataClassification.SensitivePersonal, voucherPolicy.Value.Classification);

            var draftPolicy = await service.GetPolicyAsync(
                actor,
                "JournalEntry",
                draftJournal.Id,
                cancellationToken);
            Assert.Equal(
                DocumentEvidenceOperationStatus.GovernanceUnavailable,
                draftPolicy.Status);
            Assert.Contains(
                draftPolicy.Errors,
                error => error.Contains("posted or reversed", StringComparison.OrdinalIgnoreCase));

            await using var verification = CreateContext(connectionString);
            var governed = await verification.PrivacyGovernedRecords
                .AsNoTracking()
                .OrderBy(row => row.RecordType)
                .ThenBy(row => row.RecordId)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, governed.Length);
            Assert.DoesNotContain(
                governed,
                row => row.RecordType == "JournalEntry" && row.RecordId == draftJournal.Id);
            Assert.Contains(
                governed,
                row =>
                    row.RecordType == "JournalEntry" &&
                    row.RecordId == postedJournal.Id &&
                    row.Classification == (byte)DataClassification.Confidential);
            Assert.Contains(
                governed,
                row =>
                    row.RecordType == "Voucher" &&
                    row.RecordId == postedVoucher.Id &&
                    row.Classification == (byte)DataClassification.SensitivePersonal);
            Assert.All(
                governed,
                row => Assert.Equal(new DateOnly(2027, 12, 10), row.RetentionUntil));

            var provisionAudits = await verification.AuditEvents
                .AsNoTracking()
                .CountAsync(
                    row =>
                        row.CompanyId == company.Id &&
                        row.EventType == "PRIVACY_GOVERNED_RECORD_PROVISIONED_FOR_EVIDENCE",
                    cancellationToken);
            Assert.Equal(1, provisionAudits);

            var strengtheningAudits = await verification.AuditEvents
                .AsNoTracking()
                .CountAsync(
                    row =>
                        row.CompanyId == company.Id &&
                        row.EventType == "PRIVACY_GOVERNED_RECORD_EVIDENCE_POLICY_STRENGTHENED",
                    cancellationToken);
            Assert.Equal(1, strengtheningAudits);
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
    public async Task RecoveryAuditDetectsOrphanTemporaryAndCorruptBinariesAndReturnsHealthyAfterRepair()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDocumentRecovery_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);
        var storageRoot = Path.Combine(
            Path.GetTempPath(),
            "ledgerflow-document-recovery-" + Guid.NewGuid().ToString("N"));

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);
            var fixture = await SeedAsync(
                context,
                DataClassification.Internal,
                new DateOnly(2026, 12, 9),
                365,
                new DateOnly(2027, 12, 9),
                cancellationToken);

            var service = Service(connectionString, storageRoot);
            var actor = Actor(fixture.CompanyId, fixture.UserId);
            var bytes = Encoding.UTF8.GetBytes("%PDF-1.7\nrecovery-audit-evidence");
            await using var stream = new MemoryStream(bytes, writable: false);
            var created = await service.CreateAsync(
                actor,
                new CreateDocumentEvidenceCommand(
                    "JournalEntry",
                    fixture.RecordId,
                    "SupportingEvidence",
                    "recovery.pdf",
                    "application/pdf",
                    bytes.LongLength,
                    stream,
                    DataClassification.Internal,
                    365,
                    null),
                cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, created.Status);

            string storageKey;
            await using (var read = CreateContext(connectionString))
            {
                storageKey = await read.DocumentEvidenceVersions
                    .AsNoTracking()
                    .Select(row => row.StorageKey)
                    .SingleAsync(cancellationToken);
            }

            var companyDirectory = Path.Combine(
                storageRoot,
                fixture.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(companyDirectory);
            var orphanPath = Path.Combine(companyDirectory, "orphanbinary");
            var temporaryPath = Path.Combine(companyDirectory, "crash.tmp-deadbeef");
            await File.WriteAllTextAsync(orphanPath, "orphan", cancellationToken);
            await File.WriteAllTextAsync(temporaryPath, "temporary", cancellationToken);

            var foreignCompanyDirectory = Path.Combine(storageRoot, "999999");
            Directory.CreateDirectory(foreignCompanyDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(foreignCompanyDirectory, "foreignbinary"),
                "other-company",
                cancellationToken);

            var binaryStore = new FileSystemDocumentBinaryStore(storageRoot);
            var recovery = new DocumentEvidenceRecoveryService(
                new EfDocumentEvidenceRecoveryStore(connectionString),
                binaryStore,
                binaryStore);

            var observed = await recovery.AuditAsync(actor, cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, observed.Status);
            Assert.NotNull(observed.Value);
            Assert.False(observed.Value.IsHealthy);
            Assert.Equal(1, observed.Value.ActiveExpectedCount);
            Assert.Equal(1, observed.Value.VerifiedActiveCount);
            Assert.Equal(1, observed.Value.OrphanBinaryCount);
            Assert.Equal(1, observed.Value.TemporaryArtifactCount);

            var activePath = StoragePath(storageRoot, storageKey);
            await File.WriteAllTextAsync(activePath, "corrupt", cancellationToken);
            var corrupt = await recovery.AuditAsync(actor, cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, corrupt.Status);
            Assert.NotNull(corrupt.Value);
            Assert.Equal(1, corrupt.Value.CorruptActiveCount);
            Assert.Equal(0, corrupt.Value.VerifiedActiveCount);

            await File.WriteAllBytesAsync(activePath, bytes, cancellationToken);
            File.Delete(orphanPath);
            File.Delete(temporaryPath);

            var repaired = await recovery.AuditAsync(actor, cancellationToken);
            Assert.Equal(DocumentEvidenceOperationStatus.Success, repaired.Status);
            Assert.NotNull(repaired.Value);
            Assert.True(repaired.Value.IsHealthy);
            Assert.Equal(1, repaired.Value.VerifiedActiveCount);
            Assert.Equal(0, repaired.Value.OrphanBinaryCount);
            Assert.Equal(0, repaired.Value.TemporaryArtifactCount);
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
