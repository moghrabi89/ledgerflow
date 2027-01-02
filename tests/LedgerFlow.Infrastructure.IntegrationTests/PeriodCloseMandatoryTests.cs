using LedgerFlow.Application.Closing;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Closing;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PeriodCloseMandatoryTests
{
    private static readonly IReadOnlySet<string> FullClosingPermissions = new HashSet<string>(
        [
            PermissionKeys.ClosingView,
            PermissionKeys.ClosingManage,
            PermissionKeys.ClosingReopen,
            PermissionKeys.ClosingYearEnd,
            PermissionKeys.JournalView,
            PermissionKeys.JournalCreate,
            PermissionKeys.JournalEditDraft,
            PermissionKeys.JournalPost,
            PermissionKeys.ReportsView,
            PermissionKeys.WorkflowView,
            PermissionKeys.WorkflowSubmit,
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowManagePolicies,
            PermissionKeys.WorkflowApproveSupervisor
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task CrossModuleCloseBlockersPreventHardCloseUntilResolved()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseBlock_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            var closeService = CreateCloseService(connectionString);
            var actor = CloseActor(env.CompanyId, env.AdminUserId);
            var period1 = env.Year1Periods[0];

            // Seed a real cross-module blocker: an in-progress, unbalanced bank reconciliation in Period 1.
            long reconciliationId;
            await using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var treasuryAccount = new TreasuryAccountRecord
                {
                    CompanyId = env.CompanyId,
                    Code = "BANK-01",
                    Name = "Main Operating Bank",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = env.BankAccountId,
                    CurrencyCode = "JOD",
                    BankName = "Arab Bank",
                    AccountNumberOrIban = "JO94CBJO0010000000000131000302",
                    OverdraftLimit = 0m,
                    ImprestLimit = 0m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.TreasuryAccounts.Add(treasuryAccount);
                await context.SaveChangesAsync(ct);

                var statementImport = new BankStatementImportRecord
                {
                    CompanyId = env.CompanyId,
                    TreasuryAccountId = treasuryAccount.Id,
                    StatementReference = "STMT-2026-01",
                    FingerprintSha256 = new string('1', 64),
                    StatementStartDate = new DateOnly(2026, 1, 1),
                    StatementEndDate = new DateOnly(2026, 1, 31),
                    OpeningBalance = 0m,
                    ClosingBalance = 125.500m,
                    LineCount = 1,
                    ImportedAtUtc = now,
                    ImportedByUserId = env.AdminUserId
                };
                context.BankStatementImports.Add(statementImport);
                await context.SaveChangesAsync(ct);

                var reconciliation = new BankReconciliationRecord
                {
                    CompanyId = env.CompanyId,
                    TreasuryAccountId = treasuryAccount.Id,
                    BankStatementImportId = statementImport.Id,
                    StatementDate = new DateOnly(2026, 1, 31),
                    BookBalance = 0m,
                    StatementClosingBalance = 125.500m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 125.500m,
                    Status = (int)BankReconciliationStatus.InProgress,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(reconciliation);
                await context.SaveChangesAsync(ct);
                reconciliationId = reconciliation.Id;
            }

            // Evaluate checklist -> must be blocked by BANK_RECON.
            var blockedChecklist = await closeService.EvaluateChecklistAsync(
                actor,
                new EvaluatePeriodCloseChecklistQuery(period1.Id),
                ct);

            Assert.False(blockedChecklist.CanHardClose);
            Assert.True(blockedChecklist.BlockingCount >= 1);
            var bankCheck = Assert.Single(blockedChecklist.Items, i => i.Code == "BANK_RECON");
            Assert.Equal(CloseChecklistItemStatus.Blocked, bankCheck.Status);
            Assert.Equal(125.500m, bankCheck.VarianceAmount);
            Assert.Equal(1, bankCheck.OpenExceptionCount);

            // Hard close must throw checklist-blocked error.
            var blockedEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.HardClosePeriodAsync(
                    actor,
                    new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Attempt while blocked"),
                    ct));
            Assert.Equal(PeriodCloseRules.ChecklistBlockedErrorCode, blockedEx.ErrorCode);

            // Resolve the bank reconciliation blocker.
            await using (var context = CreateContext(connectionString))
            {
                var recon = await context.BankReconciliations.SingleAsync(r => r.Id == reconciliationId, ct);
                recon.BookBalance = 125.500m;
                recon.Difference = 0m;
                recon.Status = (int)BankReconciliationStatus.Finalized;
                recon.FinalizedAtUtc = DateTimeOffset.UtcNow;
                recon.FinalizedByUserId = env.AdminUserId;
                await context.SaveChangesAsync(ct);
            }

            // Re-evaluate checklist -> now passes.
            var cleanChecklist = await closeService.EvaluateChecklistAsync(
                actor,
                new EvaluatePeriodCloseChecklistQuery(period1.Id),
                ct);
            Assert.True(cleanChecklist.CanHardClose);
            Assert.Equal(0, cleanChecklist.BlockingCount);
            Assert.Equal(CloseChecklistItemStatus.Passed, Assert.Single(cleanChecklist.Items, i => i.Code == "BANK_RECON").Status);

            // Hard close now succeeds and persists run, checklist items, and SHA-256 audit evidence.
            var closeRun = await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Period 1 hard close complete"),
                ct);

            Assert.Equal(PeriodCloseMode.HardClose, closeRun.Mode);
            Assert.Equal(PeriodCloseRunStatus.Completed, closeRun.Status);
            Assert.Equal(0, closeRun.BlockingCount);
            Assert.NotEmpty(closeRun.Items);

            await using var verify = CreateContext(connectionString);
            var updatedPeriod = await verify.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == period1.Id, ct);
            Assert.Equal((byte)AccountingPeriodStatus.Locked, updatedPeriod.Status);

            var persistedItems = await verify.PeriodCloseChecklistItems
                .AsNoTracking()
                .Where(i => i.PeriodCloseRunId == closeRun.Id)
                .ToArrayAsync(ct);
            Assert.Equal(closeRun.Items.Count, persistedItems.Length);

            var evidence = await closeService.ListAuditEvidenceAsync(actor, closeRun.Id, null, ct);
            Assert.Contains(evidence, e => e.EvidenceType == CloseEvidenceType.ChecklistSummary && e.ContentSha256.Length == 64);
            Assert.Contains(evidence, e => e.EvidenceType == CloseEvidenceType.ReconciliationSnapshot && e.ContentSha256.Length == 64);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReopenAuthorizationRequiresWorkflowApprovalAndEnforcesLifo()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseReopen_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            var workflowStore = new EfWorkflowStore(connectionString);
            var workflowAdmin = new WorkflowAdministrationService(workflowStore);
            var workflowRuntime = new WorkflowService(workflowStore);
            var closeStore = new EfPeriodCloseStore(connectionString);
            var closeService = new PeriodCloseService(closeStore, new WorkflowApprovalGate(workflowStore));
            var fiscalPeriodStore = new EfFiscalPeriodStore(connectionString);

            var actor = CloseActor(env.CompanyId, env.AdminUserId);
            var now = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

            // Configure active period-close-reopen approval policy.
            var policyResult = await workflowAdmin.CreatePolicyAsync(
                new WorkflowActor(env.CompanyId, env.AdminUserId, FullClosingPermissions, Guid.NewGuid(), now),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        PeriodCloseService.PeriodReopenWorkflowPolicyKey,
                        PeriodCloseService.PeriodReopenWorkflowSubjectType,
                        RequireMakerCheckerSeparation: true,
                        [
                            new WorkflowThresholdRoute(
                                0m,
                                null,
                                [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
                        ]),
                    now.AddDays(-1),
                    null),
                ct);
            Assert.Equal(WorkflowAdministrationOperationStatus.Success, policyResult.Status);

            var period1 = env.Year1Periods[0];
            var period2 = env.Year1Periods[1];

            // Soft-close Period 1 (Open -> SoftClosed), then Hard-close Period 1 (SoftClosed -> Locked) and Period 2 (Open -> Locked).
            var softClose1 = await closeService.SoftClosePeriodAsync(
                actor,
                new SoftClosePeriodCommand(period1.Id, Guid.NewGuid(), "Period 1 soft close"),
                ct);
            Assert.Equal(PeriodCloseMode.SoftClose, softClose1.Mode);

            await using (var verify = CreateContext(connectionString))
            {
                var p1 = await verify.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == period1.Id, ct);
                Assert.Equal((byte)AccountingPeriodStatus.SoftClosed, p1.Status);
            }

            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Period 1 hard close"),
                ct);
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period2.Id, Guid.NewGuid(), "Period 2 hard close"),
                ct);

            // LIFO enforcement: reopening Period 1 while Period 2 is Locked must fail in both PeriodCloseService and EfFiscalPeriodStore.
            var lifoEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(period1.Id, Guid.NewGuid(), "Attempt out-of-order reopen"),
                    ct));
            Assert.Equal(PeriodCloseRules.LifoReopenViolationErrorCode, lifoEx.ErrorCode);

            var p1Snapshot = await fiscalPeriodStore.GetPeriodAsync(env.CompanyId, period1.Id, ct);
            Assert.NotNull(p1Snapshot);
            var storeLifoResult = await fiscalPeriodStore.SetPeriodLockStateAsync(
                env.CompanyId,
                period1.Id,
                env.AdminUserId,
                Guid.NewGuid(),
                now,
                locked: false,
                "Out of order reopen attempt",
                p1Snapshot!.RowVersion,
                ct);
            Assert.Equal(FiscalPeriodStoreStatus.Conflict, storeLifoResult.Status);
            Assert.Contains("later period", storeLifoResult.ConflictReason, StringComparison.OrdinalIgnoreCase);

            // Reopening Period 2 without workflow approval must fail.
            var noApprovalEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(period2.Id, Guid.NewGuid(), "Audit adjustment required for period 2"),
                    ct));
            Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, noApprovalEx.ErrorCode);

            // Reopening Period 2 with too-short reason must fail.
            var shortReasonEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(period2.Id, Guid.NewGuid(), "too short"),
                    ct));
            Assert.Equal(PeriodCloseRules.ReopenReasonRequiredErrorCode, shortReasonEx.ErrorCode);

            // Submit and approve the period-close-reopen workflow bound to Period 2's RowVersion.
            var reopenContext = await closeStore.GetPeriodReopenContextAsync(env.CompanyId, period2.Id, ct);
            Assert.NotNull(reopenContext);
            var binding = PeriodCloseService.BuildReopenWorkflowBinding(reopenContext!);

            var submitResult = await workflowRuntime.SubmitAsync(
                new WorkflowActor(
                    env.CompanyId,
                    env.MakerUserId,
                    new HashSet<string>([PermissionKeys.WorkflowSubmit, PermissionKeys.WorkflowView], StringComparer.Ordinal),
                    Guid.NewGuid(),
                    now.AddMinutes(1)),
                new SubmitWorkflowCommand(
                    PeriodCloseService.PeriodReopenWorkflowPolicyKey,
                    PeriodCloseService.PeriodReopenWorkflowSubjectType,
                    period2.Id,
                    0m,
                    binding.PayloadVersion,
                    binding.PayloadHash),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, submitResult.Status);
            var workflow = submitResult.Workflow!;

            var approveResult = await workflowRuntime.DecideAsync(
                new WorkflowActor(
                    env.CompanyId,
                    env.CheckerUserId,
                    new HashSet<string>([PermissionKeys.WorkflowDecide, PermissionKeys.WorkflowApproveSupervisor], StringComparer.Ordinal),
                    Guid.NewGuid(),
                    now.AddMinutes(2)),
                workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    workflow.PayloadVersion,
                    workflow.PayloadHash,
                    workflow.RowVersion,
                    "Approved for external audit adjustment"),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, approveResult.Status);
            Assert.Equal(WorkflowState.Approved, approveResult.Workflow?.State);

            // Reopen Period 2 now succeeds.
            var reopenedRun = await closeService.ReopenPeriodAsync(
                actor,
                new ReopenPeriodCommand(period2.Id, Guid.NewGuid(), "External audit adjustment approved"),
                ct);
            Assert.Equal(PeriodCloseRunStatus.Reopened, reopenedRun.Status);
            Assert.Equal(workflow.Id, reopenedRun.ReopenWorkflowRequestId);

            await using var verification = CreateContext(connectionString);
            var p2After = await verification.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == period2.Id, ct);
            Assert.Equal((byte)AccountingPeriodStatus.Open, p2After.Status);

            var evidence = await closeService.ListAuditEvidenceAsync(actor, reopenedRun.Id, null, ct);
            Assert.Contains(evidence, e => e.EvidenceType == CloseEvidenceType.ReopenAuthorization && e.ContentSha256.Length == 64);

            var auditEvent = await verification.AuditEvents
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    e => e.CompanyId == env.CompanyId &&
                         e.EventType == "PERIOD_REOPENED" &&
                         e.EntityType == "AccountingPeriod" &&
                         e.EntityId == period2.Id,
                    ct);
            Assert.NotNull(auditEvent);
            Assert.Equal("External audit adjustment approved", auditEvent!.Reason);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DuplicateClosingIsPreventedByIdempotencyAndUniqueConstraint()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseDup_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: false, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var actor = CloseActor(env.CompanyId, env.AdminUserId);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 15),
                "Revenue entry",
                [(env.CashAccountId, 2_500.000m, 0m), (env.RevenueAccountId, 0m, 2_500.000m)],
                ct);

            await LockAllPeriodsAsync(closeService, actor, env.Year1Periods, ct);

            var commandId1 = Guid.NewGuid();
            var firstRun = await closeService.ExecuteYearEndCloseAsync(
                actor,
                new ExecuteYearEndCloseCommand(env.Year1Id, env.RetainedEarningsAccountId, commandId1, "FY2026 close"),
                ct);
            Assert.Equal(YearEndCloseStatus.Completed, firstRun.Status);
            Assert.NotNull(firstRun.ClosingJournalEntryId);

            // Replay with the SAME CommandId -> idempotent return, zero duplicate journals or snapshots.
            var replayedRun = await closeService.ExecuteYearEndCloseAsync(
                actor,
                new ExecuteYearEndCloseCommand(env.Year1Id, env.RetainedEarningsAccountId, commandId1, "FY2026 close"),
                ct);
            Assert.Equal(firstRun.Id, replayedRun.Id);
            Assert.Equal(firstRun.ClosingJournalEntryId, replayedRun.ClosingJournalEntryId);
            Assert.Equal(firstRun.SnapshotSha256, replayedRun.SnapshotSha256);

            // Attempt a SECOND Year-End Close with a DIFFERENT CommandId -> rejected cleanly.
            var commandId2 = Guid.NewGuid();
            var dupEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ExecuteYearEndCloseAsync(
                    actor,
                    new ExecuteYearEndCloseCommand(env.Year1Id, env.RetainedEarningsAccountId, commandId2, "Duplicate close attempt"),
                    ct));
            Assert.True(
                dupEx.ErrorCode is PeriodCloseRules.FiscalYearClosedErrorCode or PeriodCloseRules.ActiveYearEndCloseErrorCode,
                $"Unexpected error code: {dupEx.ErrorCode}");

            await using var verify = CreateContext(connectionString);
            Assert.Equal(1, await verify.YearEndCloseRuns.CountAsync(r => r.CompanyId == env.CompanyId && r.FiscalYearId == env.Year1Id, ct));
            Assert.Equal(1, await verify.JournalEntries.CountAsync(j => j.CompanyId == env.CompanyId && j.JournalType == (byte)JournalType.YearEndClose, ct));
            var snapshotCount = await verify.FiscalYearOpeningBalanceSnapshots.CountAsync(s => s.CompanyId == env.CompanyId && s.YearEndCloseRunId == firstRun.Id, ct);
            Assert.Equal(firstRun.OpeningBalanceAccountCount, snapshotCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task RetainedEarningsClosesProfitLossBreakEvenAndZeroYearsAccurately()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseRE_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            // Scenario A: Profit Year (Revenue 10,000.000, Expense 6,250.500 -> NetIncome 3,749.500)
            var profitEnv = await SeedEnvironmentAsync(connectionString, allowSoftClose: false, ct, companyCode: "PROFIT");
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var profitActor = CloseActor(profitEnv.CompanyId, profitEnv.AdminUserId);

            await PostManualJournalAsync(
                journalService,
                profitEnv.CompanyId,
                profitEnv.AdminUserId,
                new DateOnly(2026, 1, 10),
                "Sales revenue",
                [(profitEnv.CashAccountId, 10_000.000m, 0m), (profitEnv.RevenueAccountId, 0m, 10_000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                profitEnv.CompanyId,
                profitEnv.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Operating expense",
                [(profitEnv.ExpenseAccountId, 6_250.500m, 0m), (profitEnv.CashAccountId, 0m, 6_250.500m)],
                ct);

            await LockAllPeriodsAsync(closeService, profitActor, profitEnv.Year1Periods, ct);

            var profitRun = await closeService.ExecuteYearEndCloseAsync(
                profitActor,
                new ExecuteYearEndCloseCommand(profitEnv.Year1Id, profitEnv.RetainedEarningsAccountId, Guid.NewGuid(), "Profit year close"),
                ct);

            Assert.Equal(YearEndCloseStatus.Completed, profitRun.Status);
            Assert.NotNull(profitRun.ClosingJournalEntryId);
            Assert.StartsWith("YEC-", profitRun.ClosingJournalNo, StringComparison.Ordinal);
            Assert.Equal(3_749.500m, profitRun.NetIncome);
            Assert.Equal(10_000.000m, profitRun.TotalDebit);
            Assert.Equal(10_000.000m, profitRun.TotalCredit);

            await using (var verify = CreateContext(connectionString))
            {
                var yecJournal = await verify.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(j => j.Id == profitRun.ClosingJournalEntryId!.Value, ct);
                Assert.Equal((byte)JournalType.YearEndClose, yecJournal.JournalType);
                Assert.Equal(10_000.000m, yecJournal.TotalDebit);
                Assert.Equal(10_000.000m, yecJournal.TotalCredit);

                var yecLines = await verify.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.JournalEntryId == yecJournal.Id)
                    .ToArrayAsync(ct);
                var reLine = Assert.Single(yecLines, l => l.AccountId == profitEnv.RetainedEarningsAccountId);
                Assert.Equal(0m, reLine.Debit);
                Assert.Equal(3_749.500m, reLine.Credit);

                // Verify P&L accounts net to 0.000 after YEC.
                var pnlNet = await (
                    from line in verify.JournalEntryLines.AsNoTracking()
                    join entry in verify.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
                    where line.CompanyId == profitEnv.CompanyId &&
                          entry.Status == (byte)JournalStatus.Posted &&
                          (line.AccountId == profitEnv.RevenueAccountId || line.AccountId == profitEnv.ExpenseAccountId)
                    group line by line.AccountId into g
                    select new { AccountId = g.Key, Net = g.Sum(x => x.Debit - x.Credit) })
                    .ToArrayAsync(ct);
                Assert.All(pnlNet, row => Assert.Equal(0m, row.Net));
            }

            // Direct reversal via generic JournalService.ReverseAsync MUST be blocked with YEAR_END_CLOSE_REVERSAL_REQUIRED.
            var genericReversal = await journalService.ReverseAsync(
                new JournalActor(profitEnv.CompanyId, profitEnv.AdminUserId, FullClosingPermissions, Guid.NewGuid(), DateTime.UtcNow),
                profitRun.ClosingJournalEntryId!.Value,
                new ReverseJournalCommand(Guid.NewGuid(), new DateOnly(2026, 12, 31), "Attempt direct YEC reversal"),
                ct);
            Assert.Equal(JournalOperationStatus.Conflict, genericReversal.Status);
            Assert.Contains(genericReversal.Issues, i => i.Code == JournalIssueCodes.YearEndCloseReversalRequired);

            // Governed ReverseYearEndCloseAsync succeeds.
            var reversedRun = await closeService.ReverseYearEndCloseAsync(
                profitActor,
                new ReverseYearEndCloseCommand(profitRun.Id, Guid.NewGuid(), "Post-audit adjusting entry required"),
                ct);
            Assert.Equal(YearEndCloseStatus.Reversed, reversedRun.Status);
            Assert.NotNull(reversedRun.ReversalJournalEntryId);
            Assert.StartsWith("RX-", reversedRun.ReversalJournalNo, StringComparison.Ordinal);

            await using (var verify = CreateContext(connectionString))
            {
                var fy = await verify.FiscalYears.AsNoTracking().SingleAsync(y => y.Id == profitEnv.Year1Id, ct);
                Assert.Null(fy.ClosedAtUtc);
                Assert.Equal((byte)FiscalYearStatus.Open, fy.Status);
            }

            // Scenario B: Break-Even Year (Revenue == Expense == 1,500.000 -> NetIncome 0.000, NO 0.000 Retained Earnings line)
            var breakEvenEnv = await SeedEnvironmentAsync(connectionString, allowSoftClose: false, ct, companyCode: "BRKEVN", migrate: false);
            var breakEvenActor = CloseActor(breakEvenEnv.CompanyId, breakEvenEnv.AdminUserId);

            await PostManualJournalAsync(
                journalService,
                breakEvenEnv.CompanyId,
                breakEvenEnv.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Break-even revenue",
                [(breakEvenEnv.CashAccountId, 1_500.000m, 0m), (breakEvenEnv.RevenueAccountId, 0m, 1_500.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                breakEvenEnv.CompanyId,
                breakEvenEnv.AdminUserId,
                new DateOnly(2026, 2, 15),
                "Break-even expense",
                [(breakEvenEnv.ExpenseAccountId, 1_500.000m, 0m), (breakEvenEnv.CashAccountId, 0m, 1_500.000m)],
                ct);

            await LockAllPeriodsAsync(closeService, breakEvenActor, breakEvenEnv.Year1Periods, ct);

            var breakEvenRun = await closeService.ExecuteYearEndCloseAsync(
                breakEvenActor,
                new ExecuteYearEndCloseCommand(breakEvenEnv.Year1Id, breakEvenEnv.RetainedEarningsAccountId, Guid.NewGuid(), "Break-even close"),
                ct);

            Assert.Equal(0m, breakEvenRun.NetIncome);
            Assert.NotNull(breakEvenRun.ClosingJournalEntryId);
            Assert.Equal(1_500.000m, breakEvenRun.TotalDebit);
            Assert.Equal(1_500.000m, breakEvenRun.TotalCredit);

            await using (var verify = CreateContext(connectionString))
            {
                var lines = await verify.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.JournalEntryId == breakEvenRun.ClosingJournalEntryId!.Value)
                    .ToArrayAsync(ct);
                Assert.DoesNotContain(lines, l => l.AccountId == breakEvenEnv.RetainedEarningsAccountId);
            }

            // Scenario C: Zero-P&L Year (Balance Sheet only -> ClosingJournalEntryId == null, NetIncome == 0.000)
            var zeroPnlEnv = await SeedEnvironmentAsync(connectionString, allowSoftClose: false, ct, companyCode: "ZEROPNL", migrate: false);
            var zeroPnlActor = CloseActor(zeroPnlEnv.CompanyId, zeroPnlEnv.AdminUserId);

            await PostManualJournalAsync(
                journalService,
                zeroPnlEnv.CompanyId,
                zeroPnlEnv.AdminUserId,
                new DateOnly(2026, 1, 20),
                "Initial capital injection",
                [(zeroPnlEnv.CashAccountId, 5_000.000m, 0m), (zeroPnlEnv.CapitalAccountId, 0m, 5_000.000m)],
                ct);

            await LockAllPeriodsAsync(closeService, zeroPnlActor, zeroPnlEnv.Year1Periods, ct);

            var zeroPnlRun = await closeService.ExecuteYearEndCloseAsync(
                zeroPnlActor,
                new ExecuteYearEndCloseCommand(zeroPnlEnv.Year1Id, zeroPnlEnv.RetainedEarningsAccountId, Guid.NewGuid(), "Zero P&L close"),
                ct);

            Assert.Null(zeroPnlRun.ClosingJournalEntryId);
            Assert.Null(zeroPnlRun.ClosingJournalNo);
            Assert.Equal(0m, zeroPnlRun.NetIncome);
            Assert.Equal(0m, zeroPnlRun.TotalDebit);
            Assert.Equal(0m, zeroPnlRun.TotalCredit);
            Assert.Equal(2, zeroPnlRun.OpeningBalanceAccountCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task YearRolloverProducesImmutableOpeningSnapshotWithoutDoubleCountingBalanceSheet()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseRoll_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: false, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var reportingService = new LedgerReportingService(new EfPostedJournalReadStore(connectionString));
            var actor = CloseActor(env.CompanyId, env.AdminUserId);

            // Year 1 postings:
            // Cash +20,000 / Share Capital +20,000
            // Cash +8,000  / Sales Revenue +8,000
            // Expense +3,000 / Cash -3,000
            // Post-YEC: Cash = 25,000 Dr, Share Capital = 20,000 Cr, Retained Earnings = 5,000 Cr, Revenue = 0, Expense = 0.
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 5),
                "Share capital",
                [(env.CashAccountId, 20_000.000m, 0m), (env.CapitalAccountId, 0m, 20_000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Sales revenue",
                [(env.CashAccountId, 8_000.000m, 0m), (env.RevenueAccountId, 0m, 8_000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 15),
                "Operating expense",
                [(env.ExpenseAccountId, 3_000.000m, 0m), (env.CashAccountId, 0m, 3_000.000m)],
                ct);

            await LockAllPeriodsAsync(closeService, actor, env.Year1Periods, ct);

            var yeRun = await closeService.ExecuteYearEndCloseAsync(
                actor,
                new ExecuteYearEndCloseCommand(env.Year1Id, env.RetainedEarningsAccountId, Guid.NewGuid(), "FY2026 rollover"),
                ct);

            var snapshot = await closeService.GetOpeningBalanceSnapshotAsync(actor, yeRun.Id, ct);
            Assert.Equal(25_000.000m, snapshot.TotalOpeningDebit);
            Assert.Equal(25_000.000m, snapshot.TotalOpeningCredit);
            Assert.Equal(3, snapshot.AccountCount);

            var cashSnap = Assert.Single(snapshot.Lines, l => l.AccountId == env.CashAccountId);
            Assert.Equal(25_000.000m, cashSnap.OpeningDebit);
            Assert.Equal(0m, cashSnap.OpeningCredit);

            var capSnap = Assert.Single(snapshot.Lines, l => l.AccountId == env.CapitalAccountId);
            Assert.Equal(0m, capSnap.OpeningDebit);
            Assert.Equal(20_000.000m, capSnap.OpeningCredit);

            var reSnap = Assert.Single(snapshot.Lines, l => l.AccountId == env.RetainedEarningsAccountId);
            Assert.Equal(0m, reSnap.OpeningDebit);
            Assert.Equal(5_000.000m, reSnap.OpeningCredit);

            // Recompute deterministic SnapshotSha256 and confirm exact match.
            var recomputed = PeriodCloseRules.BuildOpeningBalanceSnapshot(
                env.Year1Id,
                env.Year2Id,
                [
                    new BalanceSheetAccountBalance(env.CashAccountId, "1010-CASH", "Cash", AccountClass.Asset, 28_000.000m, 3_000.000m),
                    new BalanceSheetAccountBalance(env.CapitalAccountId, "3100-CAP", "Share Capital", AccountClass.Equity, 0m, 20_000.000m),
                    new BalanceSheetAccountBalance(env.RetainedEarningsAccountId, "3200-RE", "Retained Earnings", AccountClass.Equity, 0m, 5_000.000m)
                ],
                3);
            Assert.Equal(recomputed.ContentSha256, snapshot.SnapshotSha256);

            // Query TrialBalanceAsync for Year 2 -> continuous ledger must NOT double-count Balance Sheet and P&L opening must be 0.000.
            var tbResult = await reportingService.TrialBalanceAsync(
                new ReportActor(env.CompanyId, FullClosingPermissions),
                new TrialBalanceQuery(new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31)),
                ct);

            Assert.Equal(ReportOperationStatus.Success, tbResult.Status);
            var tb = tbResult.Value!;

            var cashTb = Assert.Single(tb.Rows, r => r.AccountId == env.CashAccountId);
            Assert.Equal(25_000.000m, cashTb.OpeningDebit);
            Assert.Equal(0m, cashTb.OpeningCredit);

            var capTb = Assert.Single(tb.Rows, r => r.AccountId == env.CapitalAccountId);
            Assert.Equal(0m, capTb.OpeningDebit);
            Assert.Equal(20_000.000m, capTb.OpeningCredit);

            var reTb = Assert.Single(tb.Rows, r => r.AccountId == env.RetainedEarningsAccountId);
            Assert.Equal(0m, reTb.OpeningDebit);
            Assert.Equal(5_000.000m, reTb.OpeningCredit);

            var revTb = tb.Rows.SingleOrDefault(r => r.AccountId == env.RevenueAccountId);
            if (revTb is not null)
            {
                Assert.Equal(0m, revTb.OpeningDebit);
                Assert.Equal(0m, revTb.OpeningCredit);
            }

            var expTb = tb.Rows.SingleOrDefault(r => r.AccountId == env.ExpenseAccountId);
            if (expTb is not null)
            {
                Assert.Equal(0m, expTb.OpeningDebit);
                Assert.Equal(0m, expTb.OpeningCredit);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task HistoricalImmutabilityBlocksPostingsAndDirectMutationsInClosedPeriodsAndYears()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseImm_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var actor = CloseActor(env.CompanyId, env.AdminUserId);
            var journalActor = new JournalActor(env.CompanyId, env.AdminUserId, FullClosingPermissions, Guid.NewGuid(), DateTime.UtcNow);

            // Post a journal in Period 1 while Open.
            var postedJournalId = await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Original open-period journal",
                [(env.CashAccountId, 1_000.000m, 0m), (env.RevenueAccountId, 0m, 1_000.000m)],
                ct);

            var period1 = env.Year1Periods[0];
            var period2 = env.Year1Periods[1];

            // Soft-close Period 1 -> posting into SoftClosed period must be rejected.
            await closeService.SoftClosePeriodAsync(
                actor,
                new SoftClosePeriodCommand(period1.Id, Guid.NewGuid(), "Soft close period 1"),
                ct);

            var softClosedDraft = await journalService.CreateDraftAsync(
                journalActor,
                new CreateJournalDraftCommand(
                    JournalType.General,
                    new DateOnly(2026, 1, 20),
                    new DateOnly(2026, 1, 20),
                    "REF-SOFT",
                    "Posting into soft-closed period",
                    [
                        new JournalLineCommand(1, env.CashAccountId, null, 100.000m, 0m, "Dr", null),
                        new JournalLineCommand(2, env.RevenueAccountId, null, 0m, 100.000m, "Cr", null)
                    ]),
                ct);
            Assert.Equal(JournalOperationStatus.Success, softClosedDraft.Status);

            var softClosedPost = await journalService.PostAsync(
                journalActor,
                softClosedDraft.Value!.Id,
                Guid.NewGuid(),
                softClosedDraft.Value.RowVersion,
                ct);
            Assert.Equal(JournalOperationStatus.PeriodLocked, softClosedPost.Status);

            // Hard-close Period 1 -> posting and reversing into Locked period must be rejected.
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Hard close period 1"),
                ct);

            var lockedDraft = await journalService.CreateDraftAsync(
                journalActor,
                new CreateJournalDraftCommand(
                    JournalType.General,
                    new DateOnly(2026, 1, 25),
                    new DateOnly(2026, 1, 25),
                    "REF-LOCKED",
                    "Posting into locked period",
                    [
                        new JournalLineCommand(1, env.CashAccountId, null, 100.000m, 0m, "Dr", null),
                        new JournalLineCommand(2, env.RevenueAccountId, null, 0m, 100.000m, "Cr", null)
                    ]),
                ct);
            Assert.Equal(JournalOperationStatus.Success, lockedDraft.Status);

            var lockedPost = await journalService.PostAsync(
                journalActor,
                lockedDraft.Value!.Id,
                Guid.NewGuid(),
                lockedDraft.Value.RowVersion,
                ct);
            Assert.Equal(JournalOperationStatus.PeriodLocked, lockedPost.Status);

            var lockedReversal = await journalService.ReverseAsync(
                journalActor,
                postedJournalId,
                new ReverseJournalCommand(Guid.NewGuid(), new DateOnly(2026, 1, 28), "Attempt reversal in locked period"),
                ct);
            Assert.Equal(JournalOperationStatus.PeriodLocked, lockedReversal.Status);

            // Lock remaining periods and execute Year-End Close.
            await LockAllPeriodsAsync(closeService, actor, env.Year1Periods.Skip(1).ToArray(), ct);

            var yeRun = await closeService.ExecuteYearEndCloseAsync(
                actor,
                new ExecuteYearEndCloseCommand(env.Year1Id, env.RetainedEarningsAccountId, Guid.NewGuid(), "Close FY2026"),
                ct);

            // Attempting to reopen the last period of a closed fiscal year must be rejected.
            var lastPeriod = env.Year1Periods[^1];
            var reopenClosedYearEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(lastPeriod.Id, Guid.NewGuid(), "Attempt reopen in closed fiscal year"),
                    ct));
            Assert.True(
                reopenClosedYearEx.ErrorCode is PeriodCloseRules.FiscalYearClosedErrorCode or PeriodCloseRules.ActiveYearEndCloseErrorCode,
                $"Unexpected error code: {reopenClosedYearEx.ErrorCode}");

            // SQL triggers 51020 and 51021 must block direct UPDATE/DELETE on finalized YearEndCloseRun and FiscalYearOpeningBalanceSnapshot.
            var snapshot = await closeService.GetOpeningBalanceSnapshotAsync(actor, yeRun.Id, ct);
            var snapshotRowId = snapshot.Lines[0].Id;

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[YearEndCloseRun] SET [NetIncome] = 9999.0000 WHERE [Id] = @Id;",
                yeRun.Id,
                51020);
            AssertSqlErrorIn(
                connectionString,
                "DELETE FROM [acct].[YearEndCloseRun] WHERE [Id] = @Id;",
                yeRun.Id,
                [51020, 547]);
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FiscalYearOpeningBalanceSnapshot] SET [OpeningDebit] = 1.0000 WHERE [Id] = @Id;",
                snapshotRowId,
                51021);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FiscalYearOpeningBalanceSnapshot] WHERE [Id] = @Id;",
                snapshotRowId,
                51021);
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
        long Year1Id,
        long Year2Id,
        AccountingPeriod[] Year1Periods,
        long CashAccountId,
        long BankAccountId,
        long CapitalAccountId,
        long RetainedEarningsAccountId,
        long RevenueAccountId,
        long ExpenseAccountId);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        bool allowSoftClose,
        CancellationToken ct,
        string companyCode = "CLOSE",
        bool migrate = true)
    {
        await using var context = CreateContext(connectionString);
        if (migrate)
        {
            await context.Database.MigrateAsync(ct);
        }

        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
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
            AllowSoftClose = allowSoftClose,
            RequireReversalReason = true,
            TimeZoneId = "Asia/Amman",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        var admin = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-admin",
            DisplayName = "Closing Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var maker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-maker",
            DisplayName = "Closing Maker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "Closing Checker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.AddRange(admin, maker, checker);
        await context.SaveChangesAsync(ct);

        var fy1 = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = true,
            CreatedAtUtc = now
        };
        var fy2 = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2027",
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = false,
            CreatedAtUtc = now
        };
        context.FiscalYears.AddRange(fy1, fy2);
        await context.SaveChangesAsync(ct);

        var fy1Periods = new[]
        {
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 1,
                Name = "2026-01",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 1, 31),
                Status = (byte)AccountingPeriodStatus.Open
            },
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 2,
                Name = "2026-02",
                StartDate = new DateOnly(2026, 2, 1),
                EndDate = new DateOnly(2026, 2, 28),
                Status = (byte)AccountingPeriodStatus.Open
            },
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 3,
                Name = "2026-Q2-Q4",
                StartDate = new DateOnly(2026, 3, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = (byte)AccountingPeriodStatus.Open
            }
        };
        var fy2Period = new AccountingPeriod
        {
            CompanyId = company.Id,
            FiscalYearId = fy2.Id,
            PeriodNo = 1,
            Name = "2027-FY",
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = (byte)AccountingPeriodStatus.Open
        };
        context.AccountingPeriods.AddRange(fy1Periods);
        context.AccountingPeriods.Add(fy2Period);

        var cash = NewAccount(company.Id, "1010-CASH", "Cash", AccountClass.Asset, "D");
        var bank = NewAccount(company.Id, "1020-BANK", "Bank", AccountClass.Asset, "D");
        var capital = NewAccount(company.Id, "3100-CAP", "Share Capital", AccountClass.Equity, "C");
        var retainedEarnings = NewAccount(company.Id, "3200-RE", "Retained Earnings", AccountClass.Equity, "C");
        var revenue = NewAccount(company.Id, "4100-REV", "Sales Revenue", AccountClass.Revenue, "C");
        var expense = NewAccount(company.Id, "5100-EXP", "Operating Expense", AccountClass.Expense, "D");
        context.Accounts.AddRange(cash, bank, capital, retainedEarnings, revenue, expense);

        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            maker.Id,
            checker.Id,
            fy1.Id,
            fy2.Id,
            fy1Periods,
            cash.Id,
            bank.Id,
            capital.Id,
            retainedEarnings.Id,
            revenue.Id,
            expense.Id);
    }

    [Fact]
    public async Task HistoricalPeriodOneHardCloseReconcilesInventoryAndFixedAssetsDespitePeriodTwoMovements()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseHistSubledger_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            var closeService = CreateCloseService(connectionString);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);

            long invAssetId;
            long cogsId;
            long varianceId;
            long grniId;
            long faCostId;
            long faAccumDeprId;
            long faDeprExpId;
            long faGainId;
            long faLossId;
            long faImpairId;

            await using (var ctx = CreateContext(connectionString))
            {
                var invAsset = NewAccount(env.CompanyId, "1300-INV", "Inventory Asset", AccountClass.Asset, "D");
                var cogs = NewAccount(env.CompanyId, "5010-COGS", "Cost of Goods Sold", AccountClass.Expense, "D");
                var variance = NewAccount(env.CompanyId, "5020-VAR", "Inventory Variance", AccountClass.Expense, "D");
                var grni = NewAccount(env.CompanyId, "2150-GRNI", "GRNI Clearing", AccountClass.Liability, "C");
                var faCost = NewAccount(env.CompanyId, "1500-FA", "Equipment Cost", AccountClass.Asset, "D");
                var faAccumDepr = NewAccount(env.CompanyId, "1510-FAAD", "Accumulated Depreciation", AccountClass.Asset, "C");
                var faDeprExp = NewAccount(env.CompanyId, "5200-FADE", "Depreciation Expense", AccountClass.Expense, "D");
                var faGain = NewAccount(env.CompanyId, "4900-FAG", "Disposal Gain", AccountClass.Revenue, "C");
                var faLoss = NewAccount(env.CompanyId, "5900-FAL", "Disposal Loss", AccountClass.Expense, "D");
                var faImpair = NewAccount(env.CompanyId, "5910-FAI", "Impairment Loss", AccountClass.Expense, "D");
                ctx.Accounts.AddRange(invAsset, cogs, variance, grni, faCost, faAccumDepr, faDeprExp, faGain, faLoss, faImpair);
                await ctx.SaveChangesAsync(ct);

                invAssetId = invAsset.Id;
                cogsId = cogs.Id;
                varianceId = variance.Id;
                grniId = grni.Id;
                faCostId = faCost.Id;
                faAccumDeprId = faAccumDepr.Id;
                faDeprExpId = faDeprExp.Id;
                faGainId = faGain.Id;
                faLossId = faLoss.Id;
                faImpairId = faImpair.Id;
            }

            var invService = new LedgerFlow.Application.Inventory.InventoryService(
                new LedgerFlow.Infrastructure.Inventory.EfInventoryStore(connectionString));
            var invActor = new LedgerFlow.Application.Inventory.InventoryActor(
                env.AdminUserId,
                env.CompanyId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.InventoryView,
                    PermissionKeys.InventoryManage,
                    PermissionKeys.InventoryTransact,
                    PermissionKeys.InventoryAdjust
                },
                "integration-test-host");

            await invService.SetValuationPolicyAsync(
                invActor,
                new LedgerFlow.Application.Inventory.SetValuationPolicyCommand(
                    new DateOnly(2026, 1, 1),
                    LedgerFlow.Domain.Inventory.InventoryValuationMethod.WeightedAverage,
                    false,
                    "WA policy"),
                ct);
            var wh = await invService.CreateWarehouseAsync(
                invActor,
                new LedgerFlow.Application.Inventory.CreateWarehouseCommand("WH-01", "Main WH", null, null),
                ct);
            var item = await invService.CreateItemAsync(
                invActor,
                new LedgerFlow.Application.Inventory.CreateInventoryItemCommand(
                    "SKU-01",
                    "Widget",
                    "GEN",
                    "EA",
                    true,
                    LedgerFlow.Domain.Inventory.InventoryItemTrackingMode.None,
                    invAssetId,
                    cogsId,
                    varianceId,
                    grniId,
                    1m,
                    10m,
                    90,
                    180),
                ct);

            var faService = new LedgerFlow.Application.FixedAssets.FixedAssetsService(
                new LedgerFlow.Infrastructure.FixedAssets.EfFixedAssetsStore(connectionString));
            var faActor = new LedgerFlow.Application.FixedAssets.FixedAssetActor(
                env.AdminUserId,
                env.CompanyId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.FixedAssetsView,
                    PermissionKeys.FixedAssetsManage,
                    PermissionKeys.FixedAssetsDepreciate,
                    PermissionKeys.FixedAssetsDispose
                },
                "integration-test-host");

            var cat = await faService.CreateCategoryAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.CreateAssetCategoryCommand(
                    "EQUIP",
                    "Equipment",
                    12,
                    LedgerFlow.Domain.FixedAssets.DepreciationMethod.StraightLine,
                    null,
                    faCostId,
                    faAccumDeprId,
                    faDeprExpId,
                    faGainId,
                    faLossId,
                    faImpairId),
                ct);

            // Period 1 (Jan 2026): Inventory receipt (10 x 100 = 1000) + FA capitalize (12,000) + Period 1 depreciation.
            await invService.PostReceiptAsync(
                invActor,
                new LedgerFlow.Application.Inventory.PostStockReceiptCommand(
                    Guid.NewGuid(),
                    wh.Id,
                    item.Id,
                    new DateOnly(2026, 1, 10),
                    10m,
                    "EA",
                    100.000m,
                    "JOD",
                    1m,
                    0m,
                    env.CashAccountId,
                    null,
                    null,
                    null,
                    null,
                    "Period 1 receipt"),
                ct);

            await faService.CapitalizeAssetAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.CapitalizeFixedAssetCommand(
                    Guid.NewGuid(),
                    "FA-01",
                    "Server",
                    cat.Id,
                    null,
                    "SN-01",
                    "HQ",
                    "IT",
                    null,
                    null,
                    null,
                    null,
                    null,
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 1, 1),
                    "JOD",
                    12000.000m,
                    1m,
                    0m,
                    12,
                    LedgerFlow.Domain.FixedAssets.DepreciationMethod.StraightLine,
                    null,
                    env.CashAccountId,
                    "Capitalize server"),
                ct);

            await faService.RunPeriodDepreciationAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.RunPeriodDepreciationCommand(
                    Guid.NewGuid(),
                    env.Year1Periods[0].Id,
                    new DateOnly(2026, 1, 31),
                    "Period 1 depreciation"),
                ct);

            // Period 2 (Feb 2026): Future inventory receipt & issue + Period 2 fixed-asset depreciation!
            await invService.PostReceiptAsync(
                invActor,
                new LedgerFlow.Application.Inventory.PostStockReceiptCommand(
                    Guid.NewGuid(),
                    wh.Id,
                    item.Id,
                    new DateOnly(2026, 2, 5),
                    5m,
                    "EA",
                    120.000m,
                    "JOD",
                    1m,
                    0m,
                    env.CashAccountId,
                    null,
                    null,
                    null,
                    null,
                    "Period 2 receipt"),
                ct);

            await invService.PostIssueAsync(
                invActor,
                new LedgerFlow.Application.Inventory.PostStockIssueCommand(
                    Guid.NewGuid(),
                    wh.Id,
                    item.Id,
                    new DateOnly(2026, 2, 12),
                    3m,
                    "EA",
                    null,
                    null,
                    "Period 2 issue"),
                ct);

            await faService.RunPeriodDepreciationAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.RunPeriodDepreciationCommand(
                    Guid.NewGuid(),
                    env.Year1Periods[1].Id,
                    new DateOnly(2026, 2, 28),
                    "Period 2 depreciation"),
                ct);

            // Period 1 Hard Close MUST succeed despite Period 2 inventory and fixed-asset movements!
            var p1Run = await closeService.HardClosePeriodAsync(
                closeActor,
                new HardClosePeriodCommand(env.Year1Periods[0].Id, Guid.NewGuid(), "Hard close Period 1 after Period 2 activity"),
                ct);
            Assert.Equal(PeriodCloseRunStatus.Completed, p1Run.Status);
            Assert.Equal(0, p1Run.BlockingCount);

            var checklist = await closeService.EvaluateChecklistAsync(
                closeActor,
                new EvaluatePeriodCloseChecklistQuery(env.Year1Periods[0].Id),
                ct);
            var invItem = Assert.Single(checklist.Items, i => i.Code == "INVENTORY_RECON");
            var faItem = Assert.Single(checklist.Items, i => i.Code == "FIXED_ASSETS_RECON");
            Assert.Equal(0m, invItem.VarianceAmount);
            Assert.Equal(0m, faItem.VarianceAmount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReopenPeriodRejectsStaleApprovedWorkflowReplay()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseReplay_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            var workflowStore = new EfWorkflowStore(connectionString);
            var workflowAdmin = new WorkflowAdministrationService(workflowStore);
            var workflowRuntime = new WorkflowService(workflowStore);
            var closeStore = new EfPeriodCloseStore(connectionString);
            var closeService = new PeriodCloseService(closeStore, new WorkflowApprovalGate(workflowStore));
            var actor = CloseActor(env.CompanyId, env.AdminUserId);
            var now = DateTime.UtcNow;

            await workflowAdmin.CreatePolicyAsync(
                new WorkflowActor(env.CompanyId, env.AdminUserId, FullClosingPermissions, Guid.NewGuid(), now),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        PeriodCloseService.PeriodReopenWorkflowPolicyKey,
                        PeriodCloseService.PeriodReopenWorkflowSubjectType,
                        RequireMakerCheckerSeparation: true,
                        [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])]),
                    now.AddDays(-1),
                    null),
                ct);

            var period1 = env.Year1Periods[0];
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Initial hard close"),
                ct);

            var reopenCtx = await closeStore.GetPeriodReopenContextAsync(env.CompanyId, period1.Id, ct);
            Assert.NotNull(reopenCtx);
            var binding = PeriodCloseService.BuildReopenWorkflowBinding(reopenCtx!);

            var submit = await workflowRuntime.SubmitAsync(
                new WorkflowActor(env.CompanyId, env.MakerUserId, FullClosingPermissions, Guid.NewGuid(), now.AddMinutes(1)),
                new SubmitWorkflowCommand(
                    PeriodCloseService.PeriodReopenWorkflowPolicyKey,
                    PeriodCloseService.PeriodReopenWorkflowSubjectType,
                    period1.Id,
                    0m,
                    binding.PayloadVersion,
                    binding.PayloadHash),
                ct);
            var wf = submit.Workflow!;

            await workflowRuntime.DecideAsync(
                new WorkflowActor(env.CompanyId, env.CheckerUserId, FullClosingPermissions, Guid.NewGuid(), now.AddMinutes(2)),
                wf.Id,
                new DecideWorkflowCommand(WorkflowDecisionKind.Approve, wf.PayloadVersion, wf.PayloadHash, wf.RowVersion, "Approved"),
                ct);

            // First reopen succeeds using the approved workflow.
            var reopened = await closeService.ReopenPeriodAsync(
                actor,
                new ReopenPeriodCommand(period1.Id, Guid.NewGuid(), "Legitimate audit adjustment"),
                ct);
            Assert.Equal(PeriodCloseRunStatus.Reopened, reopened.Status);

            // Re-close Period 1 (advances RowVersion).
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Re-close period 1"),
                ct);

            // Attempting to replay the old approved WorkflowApprovalRequestId MUST fail!
            var replayEx = await Assert.ThrowsAsync<PeriodCloseDomainException>(() =>
                closeService.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(period1.Id, Guid.NewGuid(), "Attempt replay of prior workflow", wf.Id),
                    ct));
            Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, replayEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task OpeningBalanceJournalsOnArAndApControlAccountsReconcileWithZeroVarianceAndBlockDirectReopen()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCloseObArAp_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, allowSoftClose: true, ct);
            long arAccountId;
            long apAccountId;
            long customerPartyId;
            long supplierPartyId;

            await using (var context = CreateContext(connectionString))
            {
                var arAccount = NewAccount(env.CompanyId, "1120", "Accounts Receivable", AccountClass.Asset, "D");
                arAccount.IsControlAccount = true;
                arAccount.RequiresParty = true;
                arAccount.ControlAccountType = (byte)ControlAccountType.AccountsReceivable;
                arAccount.PartyRoleRequirement = (byte)PartyRoleRequirement.CustomerOrBoth;

                var apAccount = NewAccount(env.CompanyId, "2110", "Accounts Payable", AccountClass.Liability, "C");
                apAccount.IsControlAccount = true;
                apAccount.RequiresParty = true;
                apAccount.ControlAccountType = (byte)ControlAccountType.AccountsPayable;
                apAccount.PartyRoleRequirement = (byte)PartyRoleRequirement.SupplierOrBoth;

                context.Accounts.AddRange(arAccount, apAccount);

                var customer = new Party
                {
                    CompanyId = env.CompanyId,
                    PartyType = 1,
                    PartyCode = "CUST-OB-01",
                    NameEn = "Opening Customer",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var supplier = new Party
                {
                    CompanyId = env.CompanyId,
                    PartyType = 2,
                    PartyCode = "SUPP-OB-01",
                    NameEn = "Opening Supplier",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Parties.AddRange(customer, supplier);
                await context.SaveChangesAsync(ct);

                arAccountId = arAccount.Id;
                apAccountId = apAccount.Id;
                customerPartyId = customer.Id;
                supplierPartyId = supplier.Id;
            }

            var period1 = env.Year1Periods[0];
            await using (var obContext = CreateContext(connectionString))
            {
                var obJournal = new JournalEntry
                {
                    CompanyId = env.CompanyId,
                    JournalNo = "OB-2026-000001",
                    JournalType = (byte)JournalType.OpeningBalance,
                    DocumentDate = new DateOnly(2026, 1, 1),
                    PostingDate = new DateOnly(2026, 1, 1),
                    FiscalYearId = period1.FiscalYearId,
                    AccountingPeriodId = period1.Id,
                    ReferenceNo = "OB-2026",
                    Description = "Opening AR/AP balances",
                    Status = (byte)JournalStatus.Draft,
                    TotalDebit = 500.000m,
                    TotalCredit = 500.000m,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                obContext.JournalEntries.Add(obJournal);
                await obContext.SaveChangesAsync(ct);

                obContext.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = env.CompanyId,
                        JournalEntryId = obJournal.Id,
                        LineNo = 1,
                        AccountId = arAccountId,
                        PartyId = customerPartyId,
                        Debit = 500.000m,
                        Credit = 0m,
                        Description = "Opening AR"
                    },
                    new JournalEntryLine
                    {
                        CompanyId = env.CompanyId,
                        JournalEntryId = obJournal.Id,
                        LineNo = 2,
                        AccountId = apAccountId,
                        PartyId = supplierPartyId,
                        Debit = 0m,
                        Credit = 300.000m,
                        Description = "Opening AP"
                    },
                    new JournalEntryLine
                    {
                        CompanyId = env.CompanyId,
                        JournalEntryId = obJournal.Id,
                        LineNo = 3,
                        AccountId = env.RetainedEarningsAccountId,
                        PartyId = null,
                        Debit = 0m,
                        Credit = 200.000m,
                        Description = "Opening Equity"
                    });
                await obContext.SaveChangesAsync(ct);

                obJournal.Status = (byte)JournalStatus.Posted;
                obJournal.PostedByUserId = env.AdminUserId;
                obJournal.PostedAtUtc = DateTime.UtcNow;
                await obContext.SaveChangesAsync(ct);
            }

            var closeService = CreateCloseService(connectionString);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);

            var checklist = await closeService.EvaluateChecklistAsync(
                closeActor,
                new EvaluatePeriodCloseChecklistQuery(period1.Id),
                ct);
            var arItem = Assert.Single(checklist.Items, i => i.Code == "AR_RECON");
            var apItem = Assert.Single(checklist.Items, i => i.Code == "AP_RECON");
            Assert.Equal(0m, arItem.VarianceAmount);
            Assert.Equal(0, arItem.OpenExceptionCount);
            Assert.Equal(0m, apItem.VarianceAmount);
            Assert.Equal(0, apItem.OpenExceptionCount);

            var closeRun = await closeService.HardClosePeriodAsync(
                closeActor,
                new HardClosePeriodCommand(period1.Id, Guid.NewGuid(), "Hard close Period 1 with AR/AP opening balances"),
                ct);
            Assert.Equal(PeriodCloseRunStatus.Completed, closeRun.Status);
            Assert.Equal(0, closeRun.BlockingCount);

            // Direct reopen via FiscalPeriodService MUST be rejected for a formally closed period.
            var fiscalPeriodStore = new EfFiscalPeriodStore(connectionString);
            var fiscalPeriodService = new FiscalPeriodService(fiscalPeriodStore);
            var lockedSnapshot = await fiscalPeriodStore.GetPeriodAsync(env.CompanyId, period1.Id, ct);
            Assert.NotNull(lockedSnapshot);

            var directReopen = await fiscalPeriodService.ReopenPeriodAsync(
                new FiscalPeriodActor(
                    env.CompanyId,
                    env.AdminUserId,
                    new HashSet<string>([PermissionKeys.PeriodsReopen], StringComparer.Ordinal),
                    Guid.NewGuid(),
                    DateTime.UtcNow),
                period1.Id,
                lockedSnapshot!.RowVersion,
                "Direct reopen bypass attempt",
                ct);
            Assert.Equal(FiscalPeriodOperationStatus.Conflict, directReopen.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<long> PostManualJournalAsync(
        JournalService journalService,
        long companyId,
        long userId,
        DateOnly postingDate,
        string description,
        IReadOnlyList<(long AccountId, decimal Debit, decimal Credit)> lines,
        CancellationToken ct)
    {
        var actor = new JournalActor(companyId, userId, FullClosingPermissions, Guid.NewGuid(), DateTime.UtcNow);
        var draft = await journalService.CreateDraftAsync(
            actor,
            new CreateJournalDraftCommand(
                JournalType.General,
                postingDate,
                postingDate,
                null,
                description,
                lines.Select((l, idx) => new JournalLineCommand(idx + 1, l.AccountId, null, l.Debit, l.Credit, description, null)).ToArray()),
            ct);
        Assert.Equal(JournalOperationStatus.Success, draft.Status);

        var posted = await journalService.PostAsync(
            actor,
            draft.Value!.Id,
            Guid.NewGuid(),
            draft.Value.RowVersion,
            ct);
        Assert.Equal(JournalOperationStatus.Success, posted.Status);
        return draft.Value.Id;
    }

    private static async Task LockAllPeriodsAsync(
        PeriodCloseService closeService,
        PeriodCloseActor actor,
        IEnumerable<AccountingPeriod> periods,
        CancellationToken ct)
    {
        foreach (var period in periods.OrderBy(p => p.PeriodNo))
        {
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period.Id, Guid.NewGuid(), $"Hard close period {period.PeriodNo}"),
                ct);
        }
    }

    private static PeriodCloseService CreateCloseService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new PeriodCloseService(
            new EfPeriodCloseStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
    }

    private static JournalService CreateJournalService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new JournalService(
            new EfJournalStore(connectionString),
            new EfAccountStore(connectionString),
            new EfPartyStore(connectionString),
            new FiscalPeriodService(new EfFiscalPeriodStore(connectionString)),
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore));
    }

    private static PeriodCloseActor CloseActor(long companyId, long userId) =>
        new(userId, companyId, FullClosingPermissions, "integration-test-host");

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
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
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
        AssertSqlErrorIn(connectionString, sql, id, [expectedErrorNumber]);
    }

    private static void AssertSqlErrorIn(
        string connectionString,
        string sql,
        long id,
        int[] expectedErrorNumbers)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);

        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Contains(exception.Number, expectedErrorNumbers);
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
