using System.Security.Cryptography;
using System.Text.Json;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Compliance;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Payroll;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class ComplianceMandatoryTests
{
    private static readonly IReadOnlySet<string> FullCompliancePermissions = new HashSet<string>(
        [
            PermissionKeys.AuditView,
            PermissionKeys.AuditSeal,
            PermissionKeys.AuditExport,
            PermissionKeys.ComplianceView,
            PermissionKeys.ComplianceManage,
            PermissionKeys.ComplianceAttest,
            PermissionKeys.ReportsView,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport,
            PermissionKeys.PayrollView,
            PermissionKeys.PayrollEmployeesManage,
            PermissionKeys.PayrollRulesManage,
            PermissionKeys.PayrollActivationManage,
            PermissionKeys.PayrollRunsManage,
            PermissionKeys.PayrollRunsPost
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task HashChainSealingSupportsIdempotentReplayAndFullChainVerification()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompChain_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 3, 15, 10, 0, 0, TimeSpan.Zero));
            var service = CreateComplianceService(connectionString, clock);

            // Seed slice 1 audit events.
            await using (var ctx = CreateContext(connectionString))
            {
                ctx.AuditEvents.AddRange(
                    NewAuditEvent(env.CompanyId, env.AdminUserId, "JOURNAL_POSTED", "JournalEntry", 101, new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc), "{\"journalNo\":\"JV-0001\"}"),
                    NewAuditEvent(env.CompanyId, env.AdminUserId, "JOURNAL_POSTED", "JournalEntry", 102, new DateTime(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc), "{\"journalNo\":\"JV-0002\"}"));
                await ctx.SaveChangesAsync(ct);
            }

            var actor1 = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var sealCmd1 = new SealAuditChainCommand(Guid.NewGuid(), "March slice 1 seal");

            var seal1 = await service.SealAuditChainAsync(actor1, sealCmd1, ct);
            Assert.Equal(ComplianceOperationStatus.Success, seal1.Status);
            Assert.NotNull(seal1.Value);
            Assert.Equal(1, seal1.Value.SequenceNo);
            Assert.Equal(2, seal1.Value.EventCount);
            Assert.Equal(new string('0', 64), seal1.Value.PreviousSealHashSha256Hex);

            // Idempotent replay with the exact same CommandId and payload.
            var seal1Replay = await service.SealAuditChainAsync(actor1, sealCmd1, ct);
            Assert.Equal(ComplianceOperationStatus.Success, seal1Replay.Status);
            Assert.NotNull(seal1Replay.Value);
            Assert.Equal(seal1.Value.Id, seal1Replay.Value.Id);
            Assert.Equal(seal1.Value.SequenceNo, seal1Replay.Value.SequenceNo);
            Assert.Equal(seal1.Value.SealHashSha256Hex, seal1Replay.Value.SealHashSha256Hex);
            Assert.Equal(seal1.Value.ChainRootSha256Hex, seal1Replay.Value.ChainRootSha256Hex);

            // Reusing CommandId with a different payload must fail with CommandIdReuseMismatch.
            var mismatchReplay = await service.SealAuditChainAsync(
                actor1,
                new SealAuditChainCommand(sealCmd1.CommandId, "Mutated notes"),
                ct);
            Assert.Equal(ComplianceOperationStatus.Conflict, mismatchReplay.Status);
            Assert.Contains(mismatchReplay.Issues, i => i.Code == ComplianceIssueCodes.CommandIdReuseMismatch);

            // Seed slice 2 audit events (plus the AUDIT_CHAIN_SEALED event written by seal 1).
            clock.Advance(TimeSpan.FromHours(2));
            await using (var ctx = CreateContext(connectionString))
            {
                ctx.AuditEvents.AddRange(
                    NewAuditEvent(env.CompanyId, env.AdminUserId, "VOUCHER_POSTED", "Voucher", 201, new DateTime(2026, 3, 15, 11, 0, 0, DateTimeKind.Utc), "{\"voucherNo\":\"RV-0001\"}"),
                    NewAuditEvent(env.CompanyId, env.AdminUserId, "VOUCHER_POSTED", "Voucher", 202, new DateTime(2026, 3, 15, 11, 30, 0, DateTimeKind.Utc), "{\"voucherNo\":\"PV-0001\"}"));
                await ctx.SaveChangesAsync(ct);
            }

            var actor2 = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var seal2 = await service.SealAuditChainAsync(
                actor2,
                new SealAuditChainCommand(Guid.NewGuid(), "March slice 2 seal"),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, seal2.Status);
            Assert.NotNull(seal2.Value);
            Assert.Equal(2, seal2.Value.SequenceNo);
            Assert.Equal(seal1.Value.SealHashSha256Hex, seal2.Value.PreviousSealHashSha256Hex);
            Assert.True(seal2.Value.FromAuditEventId > seal1.Value.ToAuditEventId);
            Assert.True(seal2.Value.EventCount >= 3);

            // Verify full chain integrity.
            var verifyResult = await service.VerifyAuditChainAsync(actor2, ct);
            Assert.Equal(ComplianceOperationStatus.Success, verifyResult.Status);
            Assert.NotNull(verifyResult.Value);
            Assert.True(verifyResult.Value.IsValid);
            Assert.Equal(2, verifyResult.Value.VerifiedSealCount);
            Assert.Equal(2, verifyResult.Value.TotalSealCount);
            Assert.Equal(seal2.Value.ToAuditEventId, verifyResult.Value.LatestSealedAuditEventId);
            Assert.Null(verifyResult.Value.BrokenSequenceNo);
            Assert.Null(verifyResult.Value.FailureReason);

            var listResult = await service.ListSealsAsync(actor2, ct);
            Assert.Equal(ComplianceOperationStatus.Success, listResult.Status);
            Assert.Equal(2, listResult.Value!.Count);
            Assert.Equal([2L, 1L], listResult.Value.Select(s => s.SequenceNo).ToArray());
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ComplianceScanDetectsDeduplicatesAndGovernsFindingsLifecycleWithConcurrency()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompScan_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 4, 10, 12, 0, 0, TimeSpan.Zero));
            var service = CreateComplianceService(connectionString, clock);

            long postedJournalId;
            long workflowInstanceId;
            long periodCloseRunId;

            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = new DateTime(2026, 4, 10, 9, 0, 0, DateTimeKind.Utc);

                // 1. Seed a posted JournalEntry without a matching AuditEvent (also self-posted by MakerUserId).
                var journal = new JournalEntry
                {
                    CompanyId = env.CompanyId,
                    FiscalYearId = env.FiscalYearId,
                    AccountingPeriodId = env.Periods[3].Id,
                    JournalNo = "JV-2026-00099",
                    DocumentDate = new DateOnly(2026, 4, 5),
                    PostingDate = new DateOnly(2026, 4, 5),
                    JournalType = (byte)JournalType.General,
                    Status = (byte)JournalStatus.Posted,
                    Description = "Direct posted journal for compliance scan",
                    TotalDebit = 500.000m,
                    TotalCredit = 500.000m,
                    CreatedByUserId = env.MakerUserId,
                    CreatedAtUtc = nowUtc,
                    PostedByUserId = env.MakerUserId,
                    PostedAtUtc = nowUtc
                };
                ctx.JournalEntries.Add(journal);

                // 2. Seed a user holding toxic permission pair (Users.Manage + Audit.View).
                var toxicRole = new SecurityRole
                {
                    CompanyId = env.CompanyId,
                    Name = "ToxicAdminAuditor",
                    IsSystemRole = false,
                    CreatedAtUtc = nowUtc
                };
                ctx.Roles.Add(toxicRole);

                var permUsersManage = new PermissionDefinition
                {
                    PermissionKey = PermissionKeys.UsersManage,
                    Description = "Manage users"
                };
                var permAuditView = new PermissionDefinition
                {
                    PermissionKey = PermissionKeys.AuditView,
                    Description = "View audit logs"
                };
                ctx.PermissionDefinitions.AddRange(permUsersManage, permAuditView);
                await ctx.SaveChangesAsync(ct);

                ctx.UserRoles.Add(new UserRole
                {
                    UserId = env.MakerUserId,
                    RoleId = toxicRole.Id
                });
                ctx.RolePermissionAssignments.AddRange(
                    new RolePermissionAssignment { RoleId = toxicRole.Id, PermissionId = permUsersManage.Id },
                    new RolePermissionAssignment { RoleId = toxicRole.Id, PermissionId = permAuditView.Id });

                // 3. Seed WorkflowInstance + WorkflowInstanceStep with MakerUserId == DecidedByUserId.
                var policy = new WorkflowPolicy
                {
                    CompanyId = env.CompanyId,
                    PolicyKey = "JOURNAL_POST_APPROVAL",
                    SubjectType = "JournalEntry",
                    RequireMakerCheckerSeparation = true,
                    EffectiveFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = nowUtc
                };
                ctx.WorkflowPolicies.Add(policy);
                await ctx.SaveChangesAsync(ct);

                var workflowInstance = new WorkflowInstance
                {
                    CompanyId = env.CompanyId,
                    WorkflowPolicyId = policy.Id,
                    PolicyKey = policy.PolicyKey,
                    SubjectType = "JournalEntry",
                    SubjectId = journal.Id,
                    State = (byte)WorkflowState.Approved,
                    Amount = 500.000m,
                    MakerUserId = env.MakerUserId,
                    PayloadVersion = 1,
                    PayloadHash = SHA256.HashData("workflow-payload"u8),
                    CurrentStepSequence = 1,
                    RequireMakerCheckerSeparation = true,
                    SubmittedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };
                ctx.WorkflowInstances.Add(workflowInstance);
                await ctx.SaveChangesAsync(ct);

                ctx.WorkflowInstanceSteps.Add(new WorkflowInstanceStep
                {
                    CompanyId = env.CompanyId,
                    WorkflowInstanceId = workflowInstance.Id,
                    Sequence = 1,
                    RequiredPermission = PermissionKeys.WorkflowApproveSupervisor,
                    Decision = (byte)WorkflowDecisionKind.Approve,
                    DecidedByUserId = env.MakerUserId,
                    DecidedAtUtc = nowUtc.AddMinutes(2),
                    Reason = "Self-approved step"
                });

                // 4. Seed WORKFLOW_OVERRIDDEN audit event (also leaves audit log unsealed -> AuditGap).
                ctx.AuditEvents.Add(NewAuditEvent(
                    env.CompanyId,
                    env.AdminUserId,
                    "WORKFLOW_EMERGENCY_OVERRIDE",
                    "WorkflowInstance",
                    workflowInstance.Id,
                    nowUtc.AddMinutes(5),
                    "{\"overrideReason\":\"Urgent close\"}"));

                // 5. Seed a reopened PeriodCloseRunRecord.
                var closeRun = new PeriodCloseRunRecord
                {
                    CompanyId = env.CompanyId,
                    FiscalYearId = env.FiscalYearId,
                    AccountingPeriodId = env.Periods[2].Id,
                    Mode = 1,
                    Status = 3,
                    CommandId = Guid.NewGuid(),
                    BlockingCount = 0,
                    WarningCount = 0,
                    InitiatedByUserId = env.MakerUserId,
                    InitiatedAtUtc = new DateTimeOffset(nowUtc, TimeSpan.Zero),
                    CompletedByUserId = env.CheckerUserId,
                    CompletedAtUtc = new DateTimeOffset(nowUtc.AddMinutes(10), TimeSpan.Zero),
                    ReopenedByUserId = env.AdminUserId,
                    ReopenedAtUtc = new DateTimeOffset(nowUtc.AddMinutes(20), TimeSpan.Zero),
                    ReopenReason = "Late adjustment required"
                };
                ctx.PeriodCloseRuns.Add(closeRun);

                await ctx.SaveChangesAsync(ct);
                postedJournalId = journal.Id;
                workflowInstanceId = workflowInstance.Id;
                periodCloseRunId = closeRun.Id;
            }

            var actor = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // First scan: detects all anomalies.
            var scan1 = await service.RunComplianceScanAsync(actor, new RunComplianceScanCommand(Notes: "Initial scan"), ct);
            Assert.Equal(ComplianceOperationStatus.Success, scan1.Status);
            Assert.NotNull(scan1.Value);
            Assert.True(scan1.Value.NewFindingsCreated >= 6);
            Assert.Equal(0, scan1.Value.ExistingOpenFindingsMatched);
            Assert.Equal(scan1.Value.NewFindingsCreated, scan1.Value.TotalOpenFindings);

            var findings = scan1.Value.Findings;
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.AuditGap);
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.SegregationOfDuties && f.SubjectType == "ApplicationUser" && f.SubjectId == env.MakerUserId);
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.SegregationOfDuties && f.SubjectType == "JournalEntry" && f.SubjectId == postedJournalId);
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.SegregationOfDuties && f.SubjectType == "WorkflowInstance" && f.SubjectId == workflowInstanceId);
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.WorkflowOverride && f.SubjectType == "WorkflowInstance" && f.SubjectId == workflowInstanceId);
            Assert.Contains(findings, f => f.Category == ComplianceFindingCategory.PeriodReopenAnomaly && f.SubjectType == "PeriodCloseRun" && f.SubjectId == periodCloseRunId);

            // Second scan: deduplicates all open findings cleanly.
            clock.Advance(TimeSpan.FromMinutes(15));
            var actor2 = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var scan2 = await service.RunComplianceScanAsync(actor2, new RunComplianceScanCommand(Notes: "Second scan"), ct);
            Assert.Equal(ComplianceOperationStatus.Success, scan2.Status);
            Assert.NotNull(scan2.Value);
            Assert.Equal(0, scan2.Value.NewFindingsCreated);
            Assert.Equal(scan1.Value.TotalOpenFindings, scan2.Value.ExistingOpenFindingsMatched);
            Assert.Equal(scan1.Value.TotalOpenFindings, scan2.Value.TotalOpenFindings);

            // Lifecycle: Open -> Acknowledged -> Resolved with RowVersion concurrency protection.
            var targetFinding = findings.First(f => f.Category == ComplianceFindingCategory.SegregationOfDuties && f.SubjectType == "ApplicationUser");
            var originalRowVersion = targetFinding.RowVersion;

            var ackResult = await service.AcknowledgeFindingAsync(
                actor2,
                targetFinding.Id,
                new AcknowledgeComplianceFindingCommand("Assigned to security lead", originalRowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, ackResult.Status);
            Assert.Equal(ComplianceFindingStatus.Acknowledged, ackResult.Value!.Status);
            Assert.Equal(env.AdminUserId, ackResult.Value.AcknowledgedByUserId);
            Assert.NotNull(ackResult.Value.AcknowledgedAtUtc);

            // Stale RowVersion must be rejected with ConcurrencyConflict.
            var staleResolve = await service.ResolveFindingAsync(
                actor2,
                targetFinding.Id,
                new ResolveComplianceFindingCommand("Attempt with stale version", originalRowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.ConcurrencyConflict, staleResolve.Status);
            Assert.Contains(staleResolve.Issues, i => i.Code == ComplianceIssueCodes.ConcurrencyConflict);

            // Fresh RowVersion resolves cleanly.
            var resolveResult = await service.ResolveFindingAsync(
                actor2,
                targetFinding.Id,
                new ResolveComplianceFindingCommand("Removed Audit.View from user administration role", ackResult.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, resolveResult.Status);
            Assert.Equal(ComplianceFindingStatus.Resolved, resolveResult.Value!.Status);
            Assert.Equal(env.AdminUserId, resolveResult.Value.ResolvedByUserId);
            Assert.NotNull(resolveResult.Value.ResolvedAtUtc);

            // Re-resolving an already resolved finding fails with FindingAlreadyResolved.
            var reResolve = await service.ResolveFindingAsync(
                actor2,
                targetFinding.Id,
                new ResolveComplianceFindingCommand("Duplicate resolution attempt", resolveResult.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Conflict, reResolve.Status);
            Assert.Contains(reResolve.Issues, i => i.Code == ComplianceIssueCodes.FindingAlreadyResolved);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task UnifiedComplianceDashboardEnforcesMarketSignOffValidityCapAndAttestationRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompDash_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero));
            var service = CreateComplianceService(connectionString, clock);
            var actor = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // 1. Initial dashboard contains all 6 PR-* checkpoints.
            var initialDash = await service.GetDashboardAsync(actor, ct);
            Assert.Equal(ComplianceOperationStatus.Success, initialDash.Status);
            var checkpointKeys = initialDash.Value!.Checkpoints.Select(c => c.CheckpointKey).ToHashSet(StringComparer.Ordinal);
            foreach (var requiredKey in new[] { "PR-TAX", "PR-EINV", "PR-IFRS", "PR-PAYROLL", "PR-PRIVACY", "PR-MARKET" })
            {
                Assert.Contains(requiredKey, checkpointKeys);
            }

            // 2. Internal attestation on PR-MARKET must keep PR-MARKET in PendingProfessionalReview.
            var internalMarketAtt = await service.RecordAttestationAsync(
                actor,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-MARKET",
                    ScopeDescription: "Internal readiness self-assessment",
                    AuthorityReference: "INT-QA-2026-01",
                    AttestedBy: "Internal Compliance Officer",
                    AttestedOn: new DateOnly(2026, 5, 1),
                    ValidUntil: new DateOnly(2026, 11, 1),
                    IsExternalProfessionalSignOff: false,
                    ResidualRisks: "Awaiting external CPA sign-off"),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, internalMarketAtt.Status);
            Assert.Equal(ComplianceAttestationStatus.Active, internalMarketAtt.Value!.Status);

            var dashAfterInternalMarket = await service.GetDashboardAsync(actor, ct);
            Assert.Equal(ComplianceOperationStatus.Success, dashAfterInternalMarket.Status);
            var marketCheckpoint = dashAfterInternalMarket.Value!.Checkpoints.Single(c => c.CheckpointKey == "PR-MARKET");
            Assert.True(marketCheckpoint.IsActive);
            Assert.False(marketCheckpoint.IsExternalProfessionalSignOff);
            Assert.Equal(ComplianceCheckpointReadiness.PendingProfessionalReview, marketCheckpoint.Readiness);

            // 3. Enforce 366-day validity cap on RecordAttestationAsync.
            var overCapResult = await service.RecordAttestationAsync(
                actor,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-TAX",
                    ScopeDescription: "Annual tax compliance review",
                    AuthorityReference: "ISTD-2026-REF",
                    AttestedBy: "Licensed Tax Advisor",
                    AttestedOn: new DateOnly(2026, 5, 1),
                    ValidUntil: new DateOnly(2026, 5, 1).AddDays(367),
                    IsExternalProfessionalSignOff: true),
                ct);
            Assert.Equal(ComplianceOperationStatus.ValidationFailed, overCapResult.Status);
            Assert.Contains(overCapResult.Issues, i => i.Code == ComplianceIssueCodes.DomainRuleViolation);

            // Exact 366-day validity succeeds and brings PR-TAX to ReadyWithAttestation.
            var validTaxAtt = await service.RecordAttestationAsync(
                actor,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-TAX",
                    ScopeDescription: "Annual tax compliance review",
                    AuthorityReference: "ISTD-2026-REF",
                    AttestedBy: "Licensed Tax Advisor",
                    AttestedOn: new DateOnly(2026, 5, 1),
                    ValidUntil: new DateOnly(2026, 5, 1).AddDays(366),
                    IsExternalProfessionalSignOff: true),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, validTaxAtt.Status);

            var dashAfterTax = await service.GetDashboardAsync(actor, ct);
            var taxCheckpoint = dashAfterTax.Value!.Checkpoints.Single(c => c.CheckpointKey == "PR-TAX");
            Assert.Equal(ComplianceCheckpointReadiness.ReadyWithAttestation, taxCheckpoint.Readiness);

            // 4. Governed Active -> Revoked with RowVersion concurrency check and RevocationReason.
            var staleRevoke = await service.RevokeAttestationAsync(
                actor,
                validTaxAtt.Value!.Id,
                new RevokeComplianceAttestationCommand("Stale test", [0, 0, 0, 0, 0, 0, 0, 1]),
                ct);
            Assert.Equal(ComplianceOperationStatus.ConcurrencyConflict, staleRevoke.Status);

            var revoked = await service.RevokeAttestationAsync(
                actor,
                validTaxAtt.Value.Id,
                new RevokeComplianceAttestationCommand("Superseded by amended statutory filing review", validTaxAtt.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, revoked.Status);
            Assert.Equal(ComplianceAttestationStatus.Revoked, revoked.Value!.Status);
            Assert.Equal(env.AdminUserId, revoked.Value.RevokedByUserId);
            Assert.NotNull(revoked.Value.RevokedAtUtc);
            Assert.Equal("Superseded by amended statutory filing review", revoked.Value.RevocationReason);

            var doubleRevoke = await service.RevokeAttestationAsync(
                actor,
                validTaxAtt.Value.Id,
                new RevokeComplianceAttestationCommand("Second revocation attempt", revoked.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Conflict, doubleRevoke.Status);
            Assert.Contains(doubleRevoke.Issues, i => i.Code == ComplianceIssueCodes.AttestationAlreadyRevoked);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AuditorEvidencePackIsTamperEvidentAndRedactsDeepPdplPiiSecretsAndEmployeePayroll()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompPack_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 1, 28, 15, 0, 0, TimeSpan.Zero));
            var complianceService = CreateComplianceService(connectionString, clock);
            var payrollService = CreatePayrollService(connectionString);

            const string rawPartyNationalId = "9988776655";
            const string rawPartyPhone = "+962-79-555-8899";
            const string rawPartyEmail = "sensitive.customer@example.jo";
            const string rawPartyAddress = "Building 42, Mecca Street, Amman";
            const string rawSecretToken = "tok_live_99a88b77c66d55e44f";
            const string rawApiKey = "ak_prod_secret_88442211";
            const string rawEmp1NationalId = "9911887766";
            const string rawEmp1Iban = "JO94CBJO0010000000000131999888";
            const string rawEmp1Name = "Sami Al-Khatib";
            const string rawEmp2NationalId = "9922776655";
            const string rawEmp2Iban = "JO71ARAB1000000000999888777666";
            const string rawEmp2Name = "Nadia Mansour";

            // 1. Seed an audit event containing raw Party PII and secret keys.
            await using (var ctx = CreateContext(connectionString))
            {
                var piiPayload = JsonSerializer.Serialize(new
                {
                    PartyCode = "CUST-001",
                    NationalOrCompanyNo = rawPartyNationalId,
                    Phone = rawPartyPhone,
                    Email = rawPartyEmail,
                    Address = rawPartyAddress,
                    Auth = new
                    {
                        Token = rawSecretToken,
                        ApiKey = rawApiKey
                    }
                });

                ctx.AuditEvents.Add(NewAuditEvent(
                    env.CompanyId,
                    env.AdminUserId,
                    "PARTY_UPDATED",
                    "Party",
                    501,
                    new DateTime(2026, 1, 20, 10, 0, 0, DateTimeKind.Utc),
                    piiPayload,
                    reason: $"Sync with Bearer {rawSecretToken}"));
                await ctx.SaveChangesAsync(ct);
            }

            // 2. Seed PayrollEmployees & post a PayrollRun so PayrollRunAggregates are included without per-employee PII.
            var payrollActor = new PayrollActor(
                env.CompanyId,
                env.AdminUserId,
                FullCompliancePermissions,
                Guid.NewGuid(),
                new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero),
                "integration-test-host");

            var activationResult = await payrollService.RecordRegimeActivationAsync(
                payrollActor,
                new RecordPayrollRegimeActivationCommand(
                    ActivationState: PayrollActivationState.Active,
                    AuthorityReference: "JO-SSC-ISTD-2026",
                    AuthorityVerifiedOn: new DateOnly(2026, 1, 1),
                    ProfessionalReviewReference: "CPA-2026-001",
                    ReviewedBy: "Licensed CPA",
                    PrivacyAssessmentReference: "PDPL-DPIA-2026-001",
                    ReviewValidUntil: new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, activationResult.Status);

            var ruleCreated = await payrollService.CreateStatutoryRuleVersionAsync(
                payrollActor,
                new CreatePayrollStatutoryRuleVersionCommand(
                    RuleCode: "JO-STAT",
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    EmployeeSscRate: 0.075000m,
                    EmployerSscRate: 0.142500m,
                    SscMonthlySalaryCeiling: 3612.000m,
                    StandardAnnualExemption: 9000.000m,
                    AuthorityReference: "JO-SSC-ISTD-2026",
                    AuthorityVerifiedOn: new DateOnly(2026, 1, 1),
                    Notes: "Standard statutory rule",
                    TaxBrackets: [new PayrollTaxBracketDefinition(1, 0.000m, null, 0.050000m)]),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, ruleCreated.Status);

            var ruleActivated = await payrollService.ActivateStatutoryRuleVersionAsync(
                payrollActor,
                ruleCreated.Value!.Id,
                new ActivatePayrollStatutoryRuleVersionCommand(ruleCreated.Value.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, ruleActivated.Status);

            var emp1 = await payrollService.CreateEmployeeAsync(
                payrollActor,
                new CreatePayrollEmployeeCommand(
                    EmployeeCode: "EMP-PII-001",
                    FullNameEn: rawEmp1Name,
                    FullNameAr: "سامي الخطيب",
                    NationalId: rawEmp1NationalId,
                    Iban: rawEmp1Iban,
                    BankName: "Arab Bank",
                    HireDate: new DateOnly(2025, 1, 1),
                    BaseSalary: 1735.500m,
                    HousingAllowance: 0.000m,
                    TransportAllowance: 0.000m,
                    OtherFixedAllowance: 0.000m,
                    IsSocialSecurityEligible: true,
                    IsIncomeTaxExempt: false,
                    AnnualPersonalExemption: 9000.000m,
                    ExpenseAccountId: env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp1.Status);

            var emp2 = await payrollService.CreateEmployeeAsync(
                payrollActor,
                new CreatePayrollEmployeeCommand(
                    EmployeeCode: "EMP-PII-002",
                    FullNameEn: rawEmp2Name,
                    FullNameAr: "نادية منصور",
                    NationalId: rawEmp2NationalId,
                    Iban: rawEmp2Iban,
                    BankName: "Housing Bank",
                    HireDate: new DateOnly(2025, 2, 1),
                    BaseSalary: 1264.500m,
                    HousingAllowance: 0.000m,
                    TransportAllowance: 0.000m,
                    OtherFixedAllowance: 0.000m,
                    IsSocialSecurityEligible: false,
                    IsIncomeTaxExempt: true,
                    AnnualPersonalExemption: 9000.000m,
                    ExpenseAccountId: env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp2.Status);

            var calcRun = await payrollService.CreateAndCalculateRunAsync(
                payrollActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, calcRun.Status);

            var postedRun = await payrollService.PostRunAsync(
                payrollActor,
                calcRun.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calcRun.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, postedRun.Status);

            // 3. Generate tamper-evident auditor evidence pack.
            var complianceActor = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var packCommand = new GenerateAuditEvidencePackCommand(
                CommandId: Guid.NewGuid(),
                FromUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                ToUtc: new DateTime(2026, 1, 31, 23, 59, 59, DateTimeKind.Utc),
                FiscalYearId: env.FiscalYearId,
                Notes: "January auditor evidence pack");

            var packResult = await complianceService.GenerateEvidencePackAsync(complianceActor, packCommand, ct);
            Assert.Equal(ComplianceOperationStatus.Success, packResult.Status);
            Assert.NotNull(packResult.Value);

            // Idempotent replay with same CommandId returns identical pack.
            var packReplay = await complianceService.GenerateEvidencePackAsync(complianceActor, packCommand, ct);
            Assert.Equal(ComplianceOperationStatus.Success, packReplay.Status);
            Assert.Equal(packResult.Value.Summary.Id, packReplay.Value!.Summary.Id);
            Assert.Equal(packResult.Value.Summary.ManifestSha256Hex, packReplay.Value.Summary.ManifestSha256Hex);

            // 4. Verify evidence pack hash integrity.
            var verifyResult = await complianceService.VerifyEvidencePackAsync(complianceActor, packResult.Value.Summary.Id, ct);
            Assert.Equal(ComplianceOperationStatus.Success, verifyResult.Status);
            Assert.NotNull(verifyResult.Value);
            Assert.True(verifyResult.Value.IsManifestHashValid);
            Assert.Equal(verifyResult.Value.ExpectedManifestSha256Hex, verifyResult.Value.ComputedManifestSha256Hex);
            Assert.Null(verifyResult.Value.FailureReason);

            // 5. Assert deep PDPL redaction in ManifestJson.
            var manifest = packResult.Value.ManifestJson;
            Assert.Contains(ComplianceRules.RedactedPlaceholder, manifest, StringComparison.Ordinal);
            Assert.Contains(postedRun.Value!.Summary.RunNo, manifest, StringComparison.Ordinal);
            Assert.Contains("\"employeeCount\":2", manifest, StringComparison.Ordinal);

            // Raw Party PII and secrets must NEVER appear.
            Assert.DoesNotContain(rawPartyNationalId, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawPartyPhone, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawPartyEmail, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawPartyAddress, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawSecretToken, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawApiKey, manifest, StringComparison.OrdinalIgnoreCase);

            // Individual employee PII, IBAN, and individual salaries must NEVER appear.
            Assert.DoesNotContain(rawEmp1NationalId, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawEmp1Iban, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawEmp1Name, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("1735.5", manifest, StringComparison.Ordinal);
            Assert.DoesNotContain(rawEmp2NationalId, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawEmp2Iban, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(rawEmp2Name, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("1264.5", manifest, StringComparison.Ordinal);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CrossCompanyTenantIsolationBlocksAllComplianceReadsAndMutations()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompTenant_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var envA = await SeedEnvironmentAsync(connectionString, ct, companyCode: "COMP-A");
            var envB = await SeedAdditionalCompanyAsync(connectionString, "COMP-B", ct);

            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
            var service = CreateComplianceService(connectionString, clock);

            // Seed Company A audit event so Company A can generate a finding, seal, attestation, and evidence pack.
            await using (var ctx = CreateContext(connectionString))
            {
                ctx.AuditEvents.Add(NewAuditEvent(
                    envA.CompanyId,
                    envA.AdminUserId,
                    "WORKFLOW_EMERGENCY_OVERRIDE",
                    "WorkflowInstance",
                    777,
                    new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
                    "{\"override\":true}"));
                await ctx.SaveChangesAsync(ct);
            }

            var actorA = ComplianceActorFor(envA.CompanyId, envA.AdminUserId, clock.GetUtcNow());
            var actorB = ComplianceActorFor(envB.CompanyId, envB.AdminUserId, clock.GetUtcNow());

            // Company A creates finding, seal, attestation, and evidence pack.
            var scanA = await service.RunComplianceScanAsync(actorA, new RunComplianceScanCommand(), ct);
            Assert.Equal(ComplianceOperationStatus.Success, scanA.Status);
            var findingA = scanA.Value!.Findings[0];

            var sealA = await service.SealAuditChainAsync(actorA, new SealAuditChainCommand(Guid.NewGuid(), "Company A seal"), ct);
            Assert.Equal(ComplianceOperationStatus.Success, sealA.Status);

            var attA = await service.RecordAttestationAsync(
                actorA,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-PRIVACY",
                    ScopeDescription: "Company A privacy review",
                    AuthorityReference: "PDPL-2026-A",
                    AttestedBy: "DPO",
                    AttestedOn: new DateOnly(2026, 6, 1),
                    ValidUntil: new DateOnly(2026, 12, 31),
                    IsExternalProfessionalSignOff: true),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, attA.Status);

            var packA = await service.GenerateEvidencePackAsync(
                actorA,
                new GenerateAuditEvidencePackCommand(
                    CommandId: Guid.NewGuid(),
                    FromUtc: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                    ToUtc: new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                    FiscalYearId: envA.FiscalYearId),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, packA.Status);

            // Company B cannot view any Company A seals, findings, attestations, or evidence packs.
            var sealsB = await service.ListSealsAsync(actorB, ct);
            Assert.Equal(ComplianceOperationStatus.Success, sealsB.Status);
            Assert.Empty(sealsB.Value!);

            var verifyChainB = await service.VerifyAuditChainAsync(actorB, ct);
            Assert.Equal(ComplianceOperationStatus.Success, verifyChainB.Status);
            Assert.Equal(0, verifyChainB.Value!.TotalSealCount);
            Assert.Equal(0, verifyChainB.Value.VerifiedSealCount);

            var findingsB = await service.ListFindingsAsync(actorB, new ComplianceFindingQuery(), ct);
            Assert.Equal(ComplianceOperationStatus.Success, findingsB.Status);
            Assert.Empty(findingsB.Value!);

            var attB = await service.ListAttestationsAsync(actorB, new ComplianceAttestationQuery(), ct);
            Assert.Equal(ComplianceOperationStatus.Success, attB.Status);
            Assert.Empty(attB.Value!);

            var packsB = await service.ListEvidencePacksAsync(actorB, ct);
            Assert.Equal(ComplianceOperationStatus.Success, packsB.Status);
            Assert.Empty(packsB.Value!);

            var dashB = await service.GetDashboardAsync(actorB, ct);
            Assert.Equal(ComplianceOperationStatus.Success, dashB.Status);
            Assert.Equal(0, dashB.Value!.TotalAuditSeals);
            Assert.Equal(0, dashB.Value.OpenFindingsCount);
            Assert.Equal(0, dashB.Value.ActiveAttestationsCount);
            Assert.Equal(0, dashB.Value.EvidencePacksCount);

            // Company B cannot acknowledge, resolve, revoke, fetch, or verify Company A's resources.
            var crossAck = await service.AcknowledgeFindingAsync(
                actorB,
                findingA.Id,
                new AcknowledgeComplianceFindingCommand("Cross-tenant ack", findingA.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.NotFound, crossAck.Status);

            var crossResolve = await service.ResolveFindingAsync(
                actorB,
                findingA.Id,
                new ResolveComplianceFindingCommand("Cross-tenant resolve", findingA.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.NotFound, crossResolve.Status);

            var crossRevoke = await service.RevokeAttestationAsync(
                actorB,
                attA.Value!.Id,
                new RevokeComplianceAttestationCommand("Cross-tenant revoke", attA.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.NotFound, crossRevoke.Status);

            var crossGetPack = await service.GetEvidencePackAsync(actorB, packA.Value!.Summary.Id, ct);
            Assert.Equal(ComplianceOperationStatus.NotFound, crossGetPack.Status);

            var crossVerifyPack = await service.VerifyEvidencePackAsync(actorB, packA.Value.Summary.Id, ct);
            Assert.Equal(ComplianceOperationStatus.NotFound, crossVerifyPack.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SqlImmutabilityTriggersEnforceExactErrorNumbers51001And51042Through51045()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompImmut_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero));
            var service = CreateComplianceService(connectionString, clock);

            long auditEventId;
            await using (var ctx = CreateContext(connectionString))
            {
                var ev = NewAuditEvent(
                    env.CompanyId,
                    env.AdminUserId,
                    "WORKFLOW_EMERGENCY_OVERRIDE",
                    "WorkflowInstance",
                    888,
                    new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc),
                    "{\"immutable\":true}");
                ctx.AuditEvents.Add(ev);
                await ctx.SaveChangesAsync(ct);
                auditEventId = ev.Id;
            }

            var actor = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // Create finding and transition Open -> Acknowledged -> Resolved.
            var scan = await service.RunComplianceScanAsync(actor, new RunComplianceScanCommand(), ct);
            Assert.Equal(ComplianceOperationStatus.Success, scan.Status);
            var finding = scan.Value!.Findings[0];
            var acked = await service.AcknowledgeFindingAsync(
                actor,
                finding.Id,
                new AcknowledgeComplianceFindingCommand("Investigating", finding.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, acked.Status);
            var resolved = await service.ResolveFindingAsync(
                actor,
                finding.Id,
                new ResolveComplianceFindingCommand("Verified and closed", acked.Value!.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, resolved.Status);

            // Create seal.
            var seal = await service.SealAuditChainAsync(actor, new SealAuditChainCommand(Guid.NewGuid(), "Immutability seal"), ct);
            Assert.Equal(ComplianceOperationStatus.Success, seal.Status);

            // Create evidence pack.
            var pack = await service.GenerateEvidencePackAsync(
                actor,
                new GenerateAuditEvidencePackCommand(
                    CommandId: Guid.NewGuid(),
                    FromUtc: new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
                    ToUtc: new DateTime(2026, 7, 2, 0, 0, 0, DateTimeKind.Utc),
                    FiscalYearId: env.FiscalYearId),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, pack.Status);

            // Create attestation and revoke Active -> Revoked.
            var attestation = await service.RecordAttestationAsync(
                actor,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-IFRS",
                    ScopeDescription: "IFRS reporting review",
                    AuthorityReference: "IFRS-2026-01",
                    AttestedBy: "External Auditor",
                    AttestedOn: new DateOnly(2026, 7, 1),
                    ValidUntil: new DateOnly(2026, 12, 31),
                    IsExternalProfessionalSignOff: true),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, attestation.Status);
            var revoked = await service.RevokeAttestationAsync(
                actor,
                attestation.Value!.Id,
                new RevokeComplianceAttestationCommand("Replaced by updated review", attestation.Value.RowVersion),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, revoked.Status);

            // 51001: audit.AuditEvent remains strictly append-only.
            AssertSqlError(connectionString, "UPDATE [audit].[AuditEvent] SET [Reason] = N'tampered' WHERE [Id] = @Id;", auditEventId, 51001);
            AssertSqlError(connectionString, "DELETE FROM [audit].[AuditEvent] WHERE [Id] = @Id;", auditEventId, 51001);

            // 51042: audit.AuditChainSeal is strictly append-only.
            AssertSqlError(connectionString, "UPDATE [audit].[AuditChainSeal] SET [Notes] = N'tampered' WHERE [Id] = @Id;", seal.Value!.Id, 51042);
            AssertSqlError(connectionString, "DELETE FROM [audit].[AuditChainSeal] WHERE [Id] = @Id;", seal.Value.Id, 51042);

            // 51043: audit.AuditEvidencePack is strictly append-only.
            AssertSqlError(connectionString, "UPDATE [audit].[AuditEvidencePack] SET [Notes] = N'tampered' WHERE [Id] = @Id;", pack.Value!.Summary.Id, 51043);
            AssertSqlError(connectionString, "DELETE FROM [audit].[AuditEvidencePack] WHERE [Id] = @Id;", pack.Value.Summary.Id, 51043);

            // 51044: resolved acct.ComplianceFinding is immutable and undeletable.
            AssertSqlError(connectionString, "UPDATE [acct].[ComplianceFinding] SET [ResolutionNotes] = N'tampered' WHERE [Id] = @Id;", resolved.Value!.Id, 51044);
            AssertSqlError(connectionString, "DELETE FROM [acct].[ComplianceFinding] WHERE [Id] = @Id;", resolved.Value.Id, 51044);

            // 51045: revoked acct.ComplianceAttestation is immutable and undeletable.
            AssertSqlError(connectionString, "UPDATE [acct].[ComplianceAttestation] SET [RevocationReason] = N'tampered' WHERE [Id] = @Id;", revoked.Value!.Id, 51045);
            AssertSqlError(connectionString, "DELETE FROM [acct].[ComplianceAttestation] WHERE [Id] = @Id;", revoked.Value.Id, 51045);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PrintModelsAreDeterministicBilingualAndFreeOfPiiLeakage()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompPrint_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 8, 15, 14, 30, 0, TimeSpan.Zero));
            var complianceService = CreateComplianceService(connectionString, clock);
            var printService = new CompliancePrintModelService(
                new CompanySettingsService(new EfCompanySettingsStore(connectionString)),
                complianceService,
                clock);

            const string leakedSecret = "tok_print_leak_check_778899";
            const string leakedNationalId = "9900112299";

            await using (var ctx = CreateContext(connectionString))
            {
                ctx.AuditEvents.Add(NewAuditEvent(
                    env.CompanyId,
                    env.AdminUserId,
                    "WORKFLOW_EMERGENCY_OVERRIDE",
                    "WorkflowInstance",
                    901,
                    new DateTime(2026, 8, 15, 12, 0, 0, DateTimeKind.Utc),
                    JsonSerializer.Serialize(new { NationalOrCompanyNo = leakedNationalId, Token = leakedSecret }),
                    reason: $"Override with Bearer {leakedSecret}"));
                await ctx.SaveChangesAsync(ct);
            }

            var complianceActor = ComplianceActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            var scan = await complianceService.RunComplianceScanAsync(complianceActor, new RunComplianceScanCommand(), ct);
            Assert.Equal(ComplianceOperationStatus.Success, scan.Status);

            var seal = await complianceService.SealAuditChainAsync(complianceActor, new SealAuditChainCommand(Guid.NewGuid(), "Print test seal"), ct);
            Assert.Equal(ComplianceOperationStatus.Success, seal.Status);

            var attestation = await complianceService.RecordAttestationAsync(
                complianceActor,
                new RecordComplianceAttestationCommand(
                    CheckpointKey: "PR-TAX",
                    ScopeDescription: "Annual tax assurance",
                    AuthorityReference: "ISTD-2026-PRINT",
                    AttestedBy: "Licensed CPA",
                    AttestedOn: new DateOnly(2026, 8, 1),
                    ValidUntil: new DateOnly(2027, 7, 31),
                    IsExternalProfessionalSignOff: true),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, attestation.Status);

            var pack = await complianceService.GenerateEvidencePackAsync(
                complianceActor,
                new GenerateAuditEvidencePackCommand(
                    CommandId: Guid.NewGuid(),
                    FromUtc: new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc),
                    ToUtc: new DateTime(2026, 8, 31, 23, 59, 59, DateTimeKind.Utc),
                    FiscalYearId: env.FiscalYearId),
                ct);
            Assert.Equal(ComplianceOperationStatus.Success, pack.Status);

            var printActor = new CompliancePrintActor(
                env.CompanyId,
                env.AdminUserId,
                FullCompliancePermissions,
                Guid.NewGuid(),
                clock.GetUtcNow());

            // 1. Deterministic bilingual Executive Compliance Summary.
            var exec1 = await printService.ExecutiveSummaryAsync(printActor, ct);
            var exec2 = await printService.ExecutiveSummaryAsync(printActor, ct);
            Assert.Equal(CompliancePrintOperationStatus.Success, exec1.Status);
            Assert.Equal(CompliancePrintOperationStatus.Success, exec2.Status);
            Assert.NotNull(exec1.Value);
            Assert.Equal(CompliancePrintDocumentTypes.ExecutiveComplianceSummary, exec1.Value.Context.DocumentType);
            Assert.Equal("Executive Compliance Summary", exec1.Value.Context.TitleEn);
            Assert.Equal("ملخص الامتثال التنفيذي", exec1.Value.Context.TitleAr);
            Assert.Equal("JOD", exec1.Value.Context.BaseCurrencyCode);
            Assert.Equal(3, exec1.Value.Context.CurrencyScale);
            Assert.True(exec1.Value.Context.IsOfficial);
            Assert.NotEmpty(exec1.Value.OpenFindings);
            Assert.NotEmpty(exec1.Value.ActiveAttestations);

            var execJson1 = JsonSerializer.Serialize(exec1.Value);
            var execJson2 = JsonSerializer.Serialize(exec2.Value);
            Assert.Equal(execJson1, execJson2);
            Assert.DoesNotContain(leakedSecret, execJson1, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(leakedNationalId, execJson1, StringComparison.OrdinalIgnoreCase);

            // 2. Deterministic bilingual Audit Evidence Pack Summary.
            var packPrint1 = await printService.EvidencePackSummaryAsync(printActor, pack.Value!.Summary.Id, ct);
            var packPrint2 = await printService.EvidencePackSummaryAsync(printActor, pack.Value.Summary.Id, ct);
            Assert.Equal(CompliancePrintOperationStatus.Success, packPrint1.Status);
            Assert.Equal(CompliancePrintOperationStatus.Success, packPrint2.Status);
            Assert.NotNull(packPrint1.Value);
            Assert.Equal(CompliancePrintDocumentTypes.AuditEvidencePackSummary, packPrint1.Value.Context.DocumentType);
            Assert.Equal("Audit Evidence Pack Summary", packPrint1.Value.Context.TitleEn);
            Assert.Equal("ملخص حزمة أدلة التدقيق", packPrint1.Value.Context.TitleAr);
            Assert.True(packPrint1.Value.Context.IsOfficial);
            Assert.True(packPrint1.Value.Verification.IsManifestHashValid);

            var packPrintJson1 = JsonSerializer.Serialize(packPrint1.Value);
            var packPrintJson2 = JsonSerializer.Serialize(packPrint2.Value);
            Assert.Equal(packPrintJson1, packPrintJson2);
            Assert.DoesNotContain(leakedSecret, packPrintJson1, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(leakedNationalId, packPrintJson1, StringComparison.OrdinalIgnoreCase);

            // 3. Permission enforcement: without ReportsPrint, Print purpose is Forbidden.
            var noPrintActor = new CompliancePrintActor(
                env.CompanyId,
                env.AdminUserId,
                new HashSet<string>([PermissionKeys.ComplianceView, PermissionKeys.AuditView], StringComparer.Ordinal),
                Guid.NewGuid(),
                clock.GetUtcNow());
            var forbiddenExec = await printService.ExecutiveSummaryAsync(noPrintActor, ct, CompliancePrintOutputPurpose.Print);
            Assert.Equal(CompliancePrintOperationStatus.Forbidden, forbiddenExec.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnvironment(
        long CompanyId,
        long AdminUserId,
        long MakerUserId,
        long CheckerUserId,
        long FiscalYearId,
        AccountingPeriod[] Periods,
        long SalariesExpenseAccountId,
        PayrollJournalAccountMap AccountMap);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "COMPLIANCE")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        return await SeedCompanyEntitiesAsync(context, companyCode, ct);
    }

    private static async Task<SeededEnvironment> SeedAdditionalCompanyAsync(
        string connectionString,
        string companyCode,
        CancellationToken ct)
    {
        await using var context = CreateContext(connectionString);
        return await SeedCompanyEntitiesAsync(context, companyCode, ct);
    }

    private static async Task<SeededEnvironment> SeedCompanyEntitiesAsync(
        LedgerFlowDbContext context,
        string companyCode,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
            NameAr = "شركة اختبار الامتثال",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(ct);

        context.CompanySettings.Add(new CompanySettings
        {
            CompanyId = company.Id,
            DefaultFiscalStartMonth = 1,
            DefaultFiscalStartDay = 1,
            RetentionYears = 5,
            AllowSoftClose = true,
            RequireReversalReason = true,
            TimeZoneId = "Asia/Amman",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        var admin = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-admin",
            DisplayName = "Compliance Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var maker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-maker",
            DisplayName = "Compliance Maker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "Compliance Checker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.AddRange(admin, maker, checker);
        await context.SaveChangesAsync(ct);

        var fy = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = true,
            CreatedAtUtc = now
        };
        context.FiscalYears.Add(fy);
        await context.SaveChangesAsync(ct);

        var periods = Enumerable.Range(1, 12)
            .Select(month => new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy.Id,
                PeriodNo = (byte)month,
                Name = $"2026-{month:00}",
                StartDate = new DateOnly(2026, month, 1),
                EndDate = new DateOnly(2026, month, DateTime.DaysInMonth(2026, month)),
                Status = (byte)AccountingPeriodStatus.Open
            })
            .ToArray();
        context.AccountingPeriods.AddRange(periods);

        var salariesExpense = NewAccount(company.Id, "5100-SAL", "Salaries Expense", AccountClass.Expense, "D");
        var employerSscExpense = NewAccount(company.Id, "5110-SSC", "Employer SSC Expense", AccountClass.Expense, "D");
        var netPayrollPayable = NewAccount(company.Id, "2150-NET", "Net Payroll Payable", AccountClass.Liability, "C");
        var sscPayable = NewAccount(company.Id, "2160-SSC", "SSC Payable", AccountClass.Liability, "C");
        var incomeTaxPayable = NewAccount(company.Id, "2170-TAX", "Income Tax Payable", AccountClass.Liability, "C");
        var otherDeductionsPayable = NewAccount(company.Id, "2180-OTH", "Other Deductions Payable", AccountClass.Liability, "C");
        context.Accounts.AddRange(
            salariesExpense,
            employerSscExpense,
            netPayrollPayable,
            sscPayable,
            incomeTaxPayable,
            otherDeductionsPayable);
        await context.SaveChangesAsync(ct);

        var accountMap = new PayrollJournalAccountMap(
            EmployerSscExpenseAccountId: employerSscExpense.Id,
            NetPayrollPayableAccountId: netPayrollPayable.Id,
            SscPayableAccountId: sscPayable.Id,
            IncomeTaxPayableAccountId: incomeTaxPayable.Id,
            OtherDeductionsPayableAccountId: otherDeductionsPayable.Id);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            maker.Id,
            checker.Id,
            fy.Id,
            periods,
            salariesExpense.Id,
            accountMap);
    }

    private static AuditComplianceService CreateComplianceService(string connectionString, TimeProvider timeProvider) =>
        new(new EfAuditComplianceStore(connectionString), timeProvider);

    private static PayrollService CreatePayrollService(string connectionString) =>
        new(new EfPayrollStore(connectionString), new WorkflowApprovalGate(new EfWorkflowStore(connectionString)));

    private static ComplianceActor ComplianceActorFor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullCompliancePermissions, Guid.NewGuid(), occurredAtUtc, "integration-test-host");

    private static AuditEvent NewAuditEvent(
        long companyId,
        long userId,
        string eventType,
        string entityType,
        long entityId,
        DateTime occurredAtUtc,
        string afterJson,
        string? reason = null) =>
        new()
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = Guid.NewGuid(),
            Reason = reason,
            AfterJson = afterJson
        };

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        AccountClass accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsCashAccount = false,
            IsBankAccount = false,
            RequiresParty = false,
            ControlAccountType = (byte)ControlAccountType.None,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertSqlError(
        string connectionString,
        string sql,
        long id,
        int expectedErrorNumber)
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

    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _currentUtc = initialUtc;

        public override DateTimeOffset GetUtcNow() => _currentUtc;

        public void Advance(TimeSpan delta) => _currentUtc = _currentUtc.Add(delta);
    }
}
