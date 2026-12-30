using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Operations;
using Xunit;

namespace LedgerFlow.Application.Tests;

public sealed class OperationsServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);
    private const string ValidGitSha = "0123456789abcdef0123456789abcdef01234567";
    private const string ValidArtifactSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static OperationsActor CreateActor(params string[] permissions) =>
        new(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            CorrelationId: Guid.NewGuid(),
            OccurredAtUtc: FixedNow,
            ClientMachine: "TEST-OPS-HOST");

    private static OperationsPrintActor CreatePrintActor(params string[] permissions) =>
        new(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            CorrelationId: Guid.NewGuid(),
            OccurredAtUtc: FixedNow);

    private static EnterpriseOperationsService CreateService(FakeEnterpriseOperationsStore store) =>
        new(store, new FixedTimeProvider(FixedNow));

    [Fact]
    public void PermissionKeysContainsEnterpriseOperationsPermissions()
    {
        Assert.Contains(PermissionKeys.OperationsView, PermissionKeys.All);
        Assert.Contains(PermissionKeys.OperationsManage, PermissionKeys.All);
        Assert.Contains(PermissionKeys.OperationsDiagnosticsExport, PermissionKeys.All);
    }

    [Fact]
    public async Task GetHealthCapacityAndListReleaseHistoryEnforcePermissions()
    {
        var store = new FakeEnterpriseOperationsStore();
        var service = CreateService(store);

        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.GetHealthCapacityAsync(CreateActor(), CancellationToken.None)).Status);

        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.ListReleaseHistoryAsync(CreateActor(), CancellationToken.None)).Status);

        var health = await service.GetHealthCapacityAsync(
            CreateActor(PermissionKeys.OperationsView),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, health.Status);
        Assert.NotNull(health.Value);
        Assert.False(health.Value.ProductionDeploymentClaim);
        Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerEn, health.Value.DisclaimerEn);
        Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerAr, health.Value.DisclaimerAr);

        var releases = await service.ListReleaseHistoryAsync(
            CreateActor(PermissionKeys.OperationsView),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, releases.Status);
        Assert.Single(releases.Value!);
    }

    [Fact]
    public async Task RehearsalWorkflowCoversPermissionsValidationPassedFailedAndLookup()
    {
        var store = new FakeEnterpriseOperationsStore();
        var service = CreateService(store);

        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.ListRehearsalsAsync(CreateActor(), new OperationalRehearsalQuery(), CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.GetRehearsalAsync(CreateActor(), 1, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.RecordRehearsalAsync(
                CreateActor(PermissionKeys.OperationsView),
                CreateValidRehearsalCommand(),
                CancellationToken.None)).Status);

        // GetRehearsal validation & not found
        Assert.Equal(
            OperationsOperationStatus.ValidationFailed,
            (await service.GetRehearsalAsync(CreateActor(PermissionKeys.OperationsView), 0, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.NotFound,
            (await service.GetRehearsalAsync(CreateActor(PermissionKeys.OperationsView), 999, CancellationToken.None)).Status);

        // RecordRehearsal validation failures (CommandId, length limits, domain rules)
        var invalidCmd = new RecordOperationalRehearsalCommand(
            CommandId: Guid.Empty,
            Kind: OperationalRehearsalKind.BackupRestore,
            ApplicationVersion: new string('v', 65),
            SchemaVersion: new string('s', 129),
            GitCommitSha: "bad-sha",
            ArtifactSha256: "bad-artifact",
            MeasuredRpoSeconds: -1,
            MeasuredRtoSeconds: -1,
            IntegrityIssueCount: -1,
            TrialBalanceDiff: 0m,
            ArReconciliationDiff: 0m,
            ApReconciliationDiff: 0m,
            DocumentRecoveryPassed: true,
            PrivacyReconciliationPassed: true,
            Notes: new string('n', 1001));

        var invalidResult = await service.RecordRehearsalAsync(
            CreateActor(PermissionKeys.OperationsManage),
            invalidCmd,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidResult.Status);
        Assert.True(invalidResult.Issues.Count >= 5);

        // Record passed rehearsal
        var passedResult = await service.RecordRehearsalAsync(
            CreateActor(PermissionKeys.OperationsManage),
            CreateValidRehearsalCommand(),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, passedResult.Status);
        Assert.Equal(OperationalRehearsalOutcome.Passed, passedResult.Value!.Outcome);
        Assert.True(OperationsRules.VerifySha256(
            passedResult.Value.EvidenceJson,
            Convert.FromHexString(passedResult.Value.EvidenceSha256Hex)));

        // Record failed rehearsal (integrity & reconciliation failures)
        var failedCmd = CreateValidRehearsalCommand() with
        {
            CommandId = Guid.NewGuid(),
            Kind = OperationalRehearsalKind.DisasterRecoveryDrill,
            IntegrityIssueCount = 2,
            TrialBalanceDiff = 10.500m,
            ArReconciliationDiff = 1.000m,
            ApReconciliationDiff = -2.000m,
            DocumentRecoveryPassed = false,
            PrivacyReconciliationPassed = false
        };
        var failedResult = await service.RecordRehearsalAsync(
            CreateActor(PermissionKeys.OperationsManage),
            failedCmd,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, failedResult.Status);
        Assert.Equal(OperationalRehearsalOutcome.Failed, failedResult.Value!.Outcome);

        // List & Get
        var all = await service.ListRehearsalsAsync(
            CreateActor(PermissionKeys.OperationsView),
            new OperationalRehearsalQuery(),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, all.Status);
        Assert.Equal(2, all.Value!.Count);

        var fetched = await service.GetRehearsalAsync(
            CreateActor(PermissionKeys.OperationsView),
            passedResult.Value.Id,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, fetched.Status);
        Assert.Equal(passedResult.Value.RunCode, fetched.Value!.RunCode);
    }

    [Fact]
    public async Task SlaPolicyWorkflowCoversPermissionsValidationUpsertAndArchive()
    {
        var store = new FakeEnterpriseOperationsStore();
        var service = CreateService(store);

        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.ListSlaPoliciesAsync(CreateActor(), new OperationalSlaPolicyQuery(), CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.UpsertSlaPolicyAsync(
                CreateActor(PermissionKeys.OperationsView),
                CreateValidSlaPolicyCommand(),
                CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.ArchiveSlaPolicyAsync(
                CreateActor(PermissionKeys.OperationsView),
                1,
                new ArchiveOperationalSlaPolicyCommand([1, 2, 3]),
                CancellationToken.None)).Status);

        // Upsert validation: empty CommandId, blank PolicyCode, long Notes, invalid bounds
        var invalidBlank = await service.UpsertSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            new UpsertOperationalSlaPolicyCommand(
                Guid.Empty, "   ", 10, 10, 0, 0, 16, -1, new string('x', 1001)),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidBlank.Status);
        Assert.True(invalidBlank.Issues.Count >= 4);

        // Upsert validation: PolicyCode > 64
        var invalidCodeLen = await service.UpsertSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            CreateValidSlaPolicyCommand() with { PolicyCode = new string('P', 65) },
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidCodeLen.Status);

        // Upsert success
        var created = await service.UpsertSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            CreateValidSlaPolicyCommand(),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, created.Status);
        Assert.Equal(OperationalSlaPolicyStatus.Active, created.Value!.Status);

        // List policies
        var listed = await service.ListSlaPoliciesAsync(
            CreateActor(PermissionKeys.OperationsView),
            new OperationalSlaPolicyQuery(OperationalSlaPolicyStatus.Active),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, listed.Status);
        Assert.Single(listed.Value!);

        // Archive validation failures
        var invalidArchive = await service.ArchiveSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            0,
            new ArchiveOperationalSlaPolicyCommand([], new string('z', 1001)),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidArchive.Status);
        Assert.Equal(3, invalidArchive.Issues.Count);

        var invalidNullRv = await service.ArchiveSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            created.Value.Id,
            new ArchiveOperationalSlaPolicyCommand(null!),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidNullRv.Status);

        // Archive not found & concurrency conflict
        Assert.Equal(
            OperationsOperationStatus.NotFound,
            (await service.ArchiveSlaPolicyAsync(
                CreateActor(PermissionKeys.OperationsManage),
                999,
                new ArchiveOperationalSlaPolicyCommand([1, 2, 3]),
                CancellationToken.None)).Status);

        Assert.Equal(
            OperationsOperationStatus.ConcurrencyConflict,
            (await service.ArchiveSlaPolicyAsync(
                CreateActor(PermissionKeys.OperationsManage),
                created.Value.Id,
                new ArchiveOperationalSlaPolicyCommand([9, 9, 9]),
                CancellationToken.None)).Status);

        // Archive success
        var archived = await service.ArchiveSlaPolicyAsync(
            CreateActor(PermissionKeys.OperationsManage),
            created.Value.Id,
            new ArchiveOperationalSlaPolicyCommand(created.Value.RowVersion, "Superseded"),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, archived.Status);
        Assert.Equal(OperationalSlaPolicyStatus.Archived, archived.Value!.Status);
    }

    [Fact]
    public async Task DiagnosticsBundleWorkflowCoversPermissionsValidationGenerationAndVerification()
    {
        var store = new FakeEnterpriseOperationsStore();
        var service = CreateService(store);

        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.ListDiagnosticsBundlesAsync(CreateActor(), CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.GetDiagnosticsBundleAsync(CreateActor(), 1, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.GenerateDiagnosticsBundleAsync(
                CreateActor(PermissionKeys.OperationsView),
                new GenerateOperationalDiagnosticsBundleCommand(Guid.NewGuid()),
                CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.Forbidden,
            (await service.VerifyDiagnosticsBundleAsync(CreateActor(), 1, CancellationToken.None)).Status);

        // Get & Verify validation and not found
        Assert.Equal(
            OperationsOperationStatus.ValidationFailed,
            (await service.GetDiagnosticsBundleAsync(CreateActor(PermissionKeys.OperationsView), 0, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.NotFound,
            (await service.GetDiagnosticsBundleAsync(CreateActor(PermissionKeys.OperationsView), 999, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.ValidationFailed,
            (await service.VerifyDiagnosticsBundleAsync(CreateActor(PermissionKeys.OperationsView), -1, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsOperationStatus.NotFound,
            (await service.VerifyDiagnosticsBundleAsync(CreateActor(PermissionKeys.OperationsView), 999, CancellationToken.None)).Status);

        // Generate validation failures
        var invalidGen = await service.GenerateDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsDiagnosticsExport),
            new GenerateOperationalDiagnosticsBundleCommand(Guid.Empty, new string('n', 1001)),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidGen.Status);
        Assert.Equal(2, invalidGen.Issues.Count);

        // Generate with OperationsDiagnosticsExport
        var gen1 = await service.GenerateDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsDiagnosticsExport),
            new GenerateOperationalDiagnosticsBundleCommand(Guid.NewGuid(), "Routine diagnostics"),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, gen1.Status);

        // Generate with OperationsManage
        var gen2 = await service.GenerateDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsManage),
            new GenerateOperationalDiagnosticsBundleCommand(Guid.NewGuid(), "Pre-upgrade snapshot"),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, gen2.Status);

        // List, Get, Verify
        var listed = await service.ListDiagnosticsBundlesAsync(
            CreateActor(PermissionKeys.OperationsView),
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, listed.Status);
        Assert.Equal(2, listed.Value!.Count);

        var detail = await service.GetDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsView),
            gen1.Value!.Summary.Id,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, detail.Status);

        var verified = await service.VerifyDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsView),
            gen1.Value.Summary.Id,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, verified.Status);
        Assert.True(verified.Value!.IsManifestHashValid);

        // Tamper manifest in fake store -> verify detects mismatch
        store.TamperBundleManifest(gen1.Value.Summary.Id, "{\"tampered\":true}");
        var tamperedVerify = await service.VerifyDiagnosticsBundleAsync(
            CreateActor(PermissionKeys.OperationsView),
            gen1.Value.Summary.Id,
            CancellationToken.None);
        Assert.Equal(OperationsOperationStatus.Success, tamperedVerify.Status);
        Assert.False(tamperedVerify.Value!.IsManifestHashValid);
        Assert.NotNull(tamperedVerify.Value.FailureReason);
    }

    [Fact]
    public async Task PrintModelServiceCoversRehearsalCertificateAndReadinessSummaryBranches()
    {
        var store = new FakeEnterpriseOperationsStore();
        var opsService = CreateService(store);
        var companyStore = new FakeCompanySettingsStore();
        var companyService = new CompanySettingsService(companyStore);
        var printService = new OperationsPrintModelService(
            companyService,
            opsService,
            new FixedTimeProvider(FixedNow));

        // Record a rehearsal first
        var recorded = await opsService.RecordRehearsalAsync(
            CreateActor(PermissionKeys.OperationsManage),
            CreateValidRehearsalCommand(),
            CancellationToken.None);
        var rehearsalId = recorded.Value!.Id;

        // Permission checks for RehearsalCertificateAsync
        Assert.Equal(
            OperationsPrintOperationStatus.Forbidden,
            (await printService.RehearsalCertificateAsync(CreatePrintActor(), rehearsalId, CancellationToken.None)).Status);
        Assert.Equal(
            OperationsPrintOperationStatus.Forbidden,
            (await printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView),
                rehearsalId,
                CancellationToken.None,
                OperationsPrintOutputPurpose.Print)).Status);
        Assert.Equal(
            OperationsPrintOperationStatus.Forbidden,
            (await printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView),
                rehearsalId,
                CancellationToken.None,
                OperationsPrintOutputPurpose.Export)).Status);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                rehearsalId,
                CancellationToken.None,
                (OperationsPrintOutputPurpose)99));

        // NotFound and ValidationFailed -> IntegrityFault
        Assert.Equal(
            OperationsPrintOperationStatus.NotFound,
            (await printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                999,
                CancellationToken.None)).Status);
        Assert.Equal(
            OperationsPrintOperationStatus.IntegrityFault,
            (await printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                0,
                CancellationToken.None)).Status);

        // Missing company profile & invalid currency policy
        companyStore.Profile = null;
        var missingProfile = await printService.RehearsalCertificateAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
            rehearsalId,
            CancellationToken.None);
        Assert.Equal(OperationsPrintOperationStatus.IntegrityFault, missingProfile.Status);
        Assert.Equal(OperationsPrintIssueCodes.CompanyProfileMissing, missingProfile.Issues[0].Code);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile with { BaseCurrencyCode = "USD" };
        var invalidCurrency = await printService.RehearsalCertificateAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
            rehearsalId,
            CancellationToken.None);
        Assert.Equal(OperationsPrintOperationStatus.IntegrityFault, invalidCurrency.Status);
        Assert.Equal(OperationsPrintIssueCodes.CompanyPolicyInvalid, invalidCurrency.Issues[0].Code);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile with { CurrencyScale = 2 };
        Assert.Equal(
            OperationsPrintOperationStatus.IntegrityFault,
            (await printService.RehearsalCertificateAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                rehearsalId,
                CancellationToken.None)).Status);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile;

        // RehearsalCertificate success (Print & Export)
        var certPrint = await printService.RehearsalCertificateAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.OperationsManage),
            rehearsalId,
            CancellationToken.None,
            OperationsPrintOutputPurpose.Print);
        Assert.Equal(OperationsPrintOperationStatus.Success, certPrint.Status);
        Assert.False(certPrint.Value!.Context.ProductionDeploymentClaim);
        Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerEn, certPrint.Value.Context.DisclaimerEn);
        Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerAr, certPrint.Value.Context.DisclaimerAr);

        var certExport = await printService.RehearsalCertificateAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.OperationsDiagnosticsExport),
            rehearsalId,
            CancellationToken.None,
            OperationsPrintOutputPurpose.Export);
        Assert.Equal(OperationsPrintOperationStatus.Success, certExport.Status);

        // ReadinessSummaryAsync permission & failure mapping branches
        Assert.Equal(
            OperationsPrintOperationStatus.Forbidden,
            (await printService.ReadinessSummaryAsync(CreatePrintActor(), CancellationToken.None)).Status);

        store.NextHealthResult = new OperationsResult<EnterpriseHealthCapacitySnapshot>(
            OperationsOperationStatus.Forbidden, null, []);
        Assert.Equal(
            OperationsPrintOperationStatus.Forbidden,
            (await printService.ReadinessSummaryAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                CancellationToken.None)).Status);

        store.NextHealthResult = new OperationsResult<EnterpriseHealthCapacitySnapshot>(
            OperationsOperationStatus.NotFound, null, [new OperationsIssue(OperationsIssueCodes.ResourceNotFound, "Missing")]);
        Assert.Equal(
            OperationsPrintOperationStatus.NotFound,
            (await printService.ReadinessSummaryAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                CancellationToken.None)).Status);

        store.NextHealthResult = new OperationsResult<EnterpriseHealthCapacitySnapshot>(
            OperationsOperationStatus.Conflict, null, [new OperationsIssue(OperationsIssueCodes.Conflict, "Conflict")]);
        Assert.Equal(
            OperationsPrintOperationStatus.Conflict,
            (await printService.ReadinessSummaryAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                CancellationToken.None)).Status);

        store.NextHealthResult = new OperationsResult<EnterpriseHealthCapacitySnapshot>(
            OperationsOperationStatus.ConcurrencyConflict, null, [new OperationsIssue(OperationsIssueCodes.ConcurrencyConflict, "Concurrency")]);
        Assert.Equal(
            OperationsPrintOperationStatus.Conflict,
            (await printService.ReadinessSummaryAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                CancellationToken.None)).Status);

        store.NextHealthResult = null;

        // Company profile missing for ReadinessSummary
        companyStore.Profile = null;
        Assert.Equal(
            OperationsPrintOperationStatus.IntegrityFault,
            (await printService.ReadinessSummaryAsync(
                CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
                CancellationToken.None)).Status);

        companyStore.Profile = FakeCompanySettingsStore.DefaultProfile;

        // ReadinessSummary success for Print and Export (ReportsExport)
        var readinessPrint = await printService.ReadinessSummaryAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsPrint),
            CancellationToken.None,
            OperationsPrintOutputPurpose.Print);
        Assert.Equal(OperationsPrintOperationStatus.Success, readinessPrint.Status);
        Assert.False(readinessPrint.Value!.Context.ProductionDeploymentClaim);
        Assert.Single(readinessPrint.Value.RecentReleases);

        var readinessExport = await printService.ReadinessSummaryAsync(
            CreatePrintActor(PermissionKeys.OperationsView, PermissionKeys.ReportsExport),
            CancellationToken.None,
            OperationsPrintOutputPurpose.Export);
        Assert.Equal(OperationsPrintOperationStatus.Success, readinessExport.Status);
    }

    private static RecordOperationalRehearsalCommand CreateValidRehearsalCommand() =>
        new(
            CommandId: Guid.NewGuid(),
            Kind: OperationalRehearsalKind.BackupRestore,
            ApplicationVersion: "1.0.0",
            SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
            GitCommitSha: ValidGitSha,
            ArtifactSha256: ValidArtifactSha,
            MeasuredRpoSeconds: 120,
            MeasuredRtoSeconds: 300,
            IntegrityIssueCount: 0,
            TrialBalanceDiff: 0m,
            ArReconciliationDiff: 0m,
            ApReconciliationDiff: 0m,
            DocumentRecoveryPassed: true,
            PrivacyReconciliationPassed: true,
            Notes: "Controlled staging backup/restore rehearsal.");

    private static UpsertOperationalSlaPolicyCommand CreateValidSlaPolicyCommand() =>
        new(
            CommandId: Guid.NewGuid(),
            PolicyCode: "SLA-DEFAULT-2026",
            TargetRpoSeconds: 900,
            TargetRtoSeconds: 3600,
            MaxBackupAgeHours: 24,
            RehearsalCadenceDays: 30,
            MaxDatabaseSizeMb: 4096,
            MaxOutboxBacklogCount: 50,
            Notes: "Baseline SLA policy.");

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeCompanySettingsStore : ICompanySettingsStore
    {
        public static readonly CompanyProfileSnapshot DefaultProfile = new(
            Id: 1,
            Code: "COMP01",
            NameEn: "LedgerFlow Test Co",
            NameAr: "شركة اختبار",
            TaxRegistrationNo: "123456789",
            NationalOrCompanyNo: "987654321",
            BaseCurrencyCode: "JOD",
            CurrencyScale: 3,
            IsActive: true,
            RowVersion: [1, 0, 0, 0]);

        public CompanyProfileSnapshot? Profile { get; set; } = DefaultProfile;

        public Task<CompanyProfileSnapshot?> GetCompanyAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult(Profile);

        public Task<CompanySettingsSnapshot?> GetSettingsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanySettingsSnapshot?>(null);

        public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CompanySettingsMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new CompanySettingsStoreUpdateResult(CompanySettingsStoreUpdateStatus.NotFound, null));
    }

    private sealed class FakeEnterpriseOperationsStore : IEnterpriseOperationsStore
    {
        private long _nextId = 1;
        private readonly List<OperationalRehearsalRunSnapshot> _rehearsals = [];
        private readonly List<OperationalSlaPolicySnapshot> _policies = [];
        private readonly List<OperationalDiagnosticsBundleDetailSnapshot> _bundles = [];

        public OperationsResult<EnterpriseHealthCapacitySnapshot>? NextHealthResult { get; set; }

        public void TamperBundleManifest(long bundleId, string tamperedJson)
        {
            var idx = _bundles.FindIndex(b => b.Summary.Id == bundleId);
            if (idx >= 0)
            {
                _bundles[idx] = _bundles[idx] with { ManifestJson = tamperedJson };
            }
        }

        public Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
            long companyId,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            if (NextHealthResult is not null)
            {
                return Task.FromResult(NextHealthResult);
            }

            var snapshot = new EnterpriseHealthCapacitySnapshot(
                CompanyId: companyId,
                DatabaseReachable: true,
                SchemaCompatible: true,
                ExpectedSchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                AppliedSchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                MaintenanceModeEnabled: false,
                DatabaseSizeMb: 128,
                IntegrityIssueCount: 0,
                PendingOutboxCount: 0,
                FailedOutboxCount: 0,
                LatestAuditSealSequenceNo: 4,
                LatestAuditSealUtc: generatedAtUtc.AddHours(-1),
                LatestRelease: DefaultRelease(companyId, generatedAtUtc),
                ActiveSlaPolicy: _policies.FirstOrDefault(p => p.Status == OperationalSlaPolicyStatus.Active),
                LastPassedRehearsalAgeDays: 2,
                LastMeasuredRpoSeconds: 120,
                LastMeasuredRtoSeconds: 300,
                ComplianceStatus: OperationalSlaComplianceStatus.Healthy,
                ComplianceFindings: [],
                ProductionDeploymentClaim: false,
                DisclaimerEn: OperationsRules.TargetEnvironmentDisclaimerEn,
                DisclaimerAr: OperationsRules.TargetEnvironmentDisclaimerAr,
                GeneratedAtUtc: generatedAtUtc);

            return Task.FromResult(new OperationsResult<EnterpriseHealthCapacitySnapshot>(
                OperationsOperationStatus.Success, snapshot, []));
        }

        public Task<IReadOnlyList<OperationalReleaseHistoryItem>> ListReleaseHistoryAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OperationalReleaseHistoryItem>>([DefaultRelease(companyId, FixedNow.UtcDateTime)]);

        public Task<IReadOnlyList<OperationalRehearsalRunSnapshot>> ListRehearsalsAsync(
            long companyId,
            OperationalRehearsalQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OperationalRehearsalRunSnapshot>>(_rehearsals.ToArray());

        public Task<OperationalRehearsalRunSnapshot?> GetRehearsalAsync(
            long companyId,
            long rehearsalId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_rehearsals.SingleOrDefault(r => r.Id == rehearsalId));

        public Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
            OperationsActor actor,
            RecordOperationalRehearsalCommand command,
            OperationalRehearsalEvaluationResult evaluation,
            string canonicalEvidenceJson,
            byte[] evidenceSha256,
            CancellationToken cancellationToken)
        {
            var id = _nextId++;
            var snap = new OperationalRehearsalRunSnapshot(
                id,
                actor.CompanyId,
                $"REH-20260615-{id:D4}",
                command.Kind,
                evaluation.Outcome,
                command.ApplicationVersion.Trim(),
                command.SchemaVersion.Trim(),
                command.GitCommitSha.Trim().ToLowerInvariant(),
                command.ArtifactSha256.Trim().ToLowerInvariant(),
                command.MeasuredRpoSeconds,
                command.MeasuredRtoSeconds,
                command.IntegrityIssueCount,
                command.TrialBalanceDiff,
                command.ArReconciliationDiff,
                command.ApReconciliationDiff,
                command.DocumentRecoveryPassed,
                command.PrivacyReconciliationPassed,
                canonicalEvidenceJson,
                Convert.ToHexString(evidenceSha256).ToLowerInvariant(),
                command.Notes,
                actor.UserId,
                actor.OccurredAtUtc.UtcDateTime,
                command.CommandId);
            _rehearsals.Add(snap);
            return Task.FromResult(new OperationsResult<OperationalRehearsalRunSnapshot>(
                OperationsOperationStatus.Success, snap, []));
        }

        public Task<IReadOnlyList<OperationalSlaPolicySnapshot>> ListSlaPoliciesAsync(
            long companyId,
            OperationalSlaPolicyQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OperationalSlaPolicySnapshot>>(_policies.ToArray());

        public Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
            OperationsActor actor,
            UpsertOperationalSlaPolicyCommand command,
            CancellationToken cancellationToken)
        {
            var snap = new OperationalSlaPolicySnapshot(
                _nextId++,
                actor.CompanyId,
                command.PolicyCode.Trim(),
                OperationalSlaPolicyStatus.Active,
                command.TargetRpoSeconds,
                command.TargetRtoSeconds,
                command.MaxBackupAgeHours,
                command.RehearsalCadenceDays,
                command.MaxDatabaseSizeMb,
                command.MaxOutboxBacklogCount,
                command.Notes,
                actor.UserId,
                actor.OccurredAtUtc.UtcDateTime,
                null,
                null,
                command.CommandId,
                [1, 2, 3, 4]);
            _policies.Add(snap);
            return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                OperationsOperationStatus.Success, snap, []));
        }

        public Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
            OperationsActor actor,
            long policyId,
            ArchiveOperationalSlaPolicyCommand command,
            CancellationToken cancellationToken)
        {
            var index = _policies.FindIndex(p => p.Id == policyId);
            if (index < 0)
            {
                return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                    OperationsOperationStatus.NotFound,
                    null,
                    [new OperationsIssue(OperationsIssueCodes.ResourceNotFound, "Not found")]));
            }

            var existing = _policies[index];
            if (!existing.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                    OperationsOperationStatus.ConcurrencyConflict,
                    null,
                    [new OperationsIssue(OperationsIssueCodes.ConcurrencyConflict, "Conflict")]));
            }

            var updated = existing with
            {
                Status = OperationalSlaPolicyStatus.Archived,
                Notes = command.Notes ?? existing.Notes,
                UpdatedByUserId = actor.UserId,
                UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime
            };
            _policies[index] = updated;
            return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                OperationsOperationStatus.Success, updated, []));
        }

        public Task<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>> ListDiagnosticsBundlesAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>>(
                _bundles.Select(b => b.Summary).ToArray());

        public Task<OperationalDiagnosticsBundleDetailSnapshot?> GetDiagnosticsBundleAsync(
            long companyId,
            long bundleId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_bundles.SingleOrDefault(b => b.Summary.Id == bundleId));

        public Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
            OperationsActor actor,
            GenerateOperationalDiagnosticsBundleCommand command,
            CancellationToken cancellationToken)
        {
            var id = _nextId++;
            var manifest = OperationsRules.SanitizeDiagnosticsJson("{\"productionDeploymentClaim\":false,\"status\":\"Healthy\"}");
            var hash = Convert.ToHexString(OperationsRules.ComputeSha256(manifest)).ToLowerInvariant();
            var summary = new OperationalDiagnosticsBundleSummarySnapshot(
                id,
                actor.CompanyId,
                $"OPDG-20260615-{id:D4}",
                "1.0.0",
                "20261230080905_AddEnterpriseOperationsPersistence",
                ValidGitSha,
                OperationalSlaComplianceStatus.Healthy,
                hash,
                command.Notes,
                actor.UserId,
                actor.OccurredAtUtc.UtcDateTime,
                command.CommandId);
            var detail = new OperationalDiagnosticsBundleDetailSnapshot(summary, manifest);
            _bundles.Add(detail);
            return Task.FromResult(new OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>(
                OperationsOperationStatus.Success, detail, []));
        }

        public Task<OperationalDiagnosticsBundleVerificationSnapshot?> VerifyDiagnosticsBundleAsync(
            long companyId,
            long bundleId,
            DateTime verifiedAtUtc,
            CancellationToken cancellationToken)
        {
            var bundle = _bundles.SingleOrDefault(b => b.Summary.Id == bundleId);
            if (bundle is null)
            {
                return Task.FromResult<OperationalDiagnosticsBundleVerificationSnapshot?>(null);
            }

            var computed = Convert.ToHexString(OperationsRules.ComputeSha256(bundle.ManifestJson)).ToLowerInvariant();
            var valid = string.Equals(computed, bundle.Summary.ManifestSha256Hex, StringComparison.Ordinal);
            return Task.FromResult<OperationalDiagnosticsBundleVerificationSnapshot?>(
                new OperationalDiagnosticsBundleVerificationSnapshot(
                    bundle.Summary.Id,
                    bundle.Summary.CompanyId,
                    bundle.Summary.BundleCode,
                    valid,
                    bundle.Summary.ManifestSha256Hex,
                    computed,
                    verifiedAtUtc,
                    valid ? null : "Computed SHA-256 hash does not match stored manifest hash."));
        }

        private static OperationalReleaseHistoryItem DefaultRelease(long companyId, DateTime installedAtUtc) =>
            new(
                Id: 1,
                CompanyId: companyId,
                ApplicationVersion: "1.0.0",
                ApiVersion: "v1",
                SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                GitCommitSha: ValidGitSha,
                ArtifactSha256Hex: ValidArtifactSha,
                InstalledAtUtc: installedAtUtc.AddDays(-1),
                InstalledByUserId: 10,
                OperatorNotes: "Initial release");
    }
}
