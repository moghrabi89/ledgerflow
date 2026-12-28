using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Currencies;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FxRevaluationStoreTests
{
    [Fact]
    public async Task RevaluationPostsCanonicalFxJournalAndRunKeyRetryCannotDuplicateFinancialEffect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxRevaluation_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed);
            var command = PostCommand(
                seed,
                Guid.Parse("743e38e7-f8d8-4998-ac13-a76cb2ed6001"),
                "FY2026-USD-AR",
                0.720m);

            var first = await service.PostAsync(actor, command, cancellationToken);
            var retry = await service.PostAsync(
                actor with { CorrelationId = Guid.Parse("30f2ee59-ded8-484d-a579-bd48278a8a92") },
                command with
                {
                    CommandId = Guid.Parse("743e38e7-f8d8-4998-ac13-a76cb2ed6002")
                },
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, first.Status);
            Assert.Equal(FxRevaluationOperationStatus.Success, retry.Status);
            var firstOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(first.Value);
            var retryOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(retry.Value);
            Assert.Equal(FxRevaluationRunStatus.Posted, firstOutcome.Status);
            Assert.Equal(firstOutcome.RunId, retryOutcome.RunId);
            Assert.Equal(firstOutcome.JournalEntryId, retryOutcome.JournalEntryId);
            Assert.Equal(firstOutcome.JournalNo, retryOutcome.JournalNo);
            Assert.StartsWith("FXR-2026-", firstOutcome.JournalNo, StringComparison.Ordinal);
            Assert.Equal(2.000m, firstOutcome.TotalDebit);
            Assert.Equal(2.000m, firstOutcome.TotalCredit);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(1, await verification.FxRevaluationRuns.CountAsync(cancellationToken));
            Assert.Equal(1, await verification.JournalEntries.CountAsync(
                item =>
                    item.CompanyId == seed.CompanyId &&
                    item.JournalType == (byte)JournalType.FxRevaluation,
                cancellationToken));
            Assert.Equal(2, await verification.CommandExecutions.CountAsync(
                item =>
                    item.CompanyId == seed.CompanyId &&
                    item.CommandType == FinancialCommandTypes.PostFxRevaluation,
                cancellationToken));

            var journalId = Assert.IsType<long>(firstOutcome.JournalEntryId);
            var lines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(item => item.CompanyId == seed.CompanyId && item.JournalEntryId == journalId)
                .OrderBy(item => item.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, lines.Length);
            Assert.Equal(seed.ReceivableAccountId, lines[0].AccountId);
            Assert.Equal(seed.CustomerPartyId, lines[0].PartyId);
            Assert.Equal(2.000m, lines[0].Debit);
            Assert.Equal(0m, lines[0].Credit);
            Assert.Equal(seed.GainAccountId, lines[1].AccountId);
            Assert.Equal(0m, lines[1].Debit);
            Assert.Equal(2.000m, lines[1].Credit);

            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == (byte)FinancialDocumentType.FxRevaluation,
                    cancellationToken);
            Assert.Equal("FXR-2026-", sequence.Prefix);
            Assert.Equal(2, sequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ActiveFxRevaluationReconcilesSourceCarryingValueToPostedGlAndReversalReturnsNetZero()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxReconcile_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed);
            var posted = await service.PostAsync(
                actor,
                PostCommand(
                    seed,
                    Guid.Parse("d7f06713-3a0e-49cc-9175-21d9e5637101"),
                    "FY2026-USD-AR-RECON",
                    0.720m),
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, posted.Status);
            var postedOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(posted.Value);
            var revaluationJournalId = Assert.IsType<long>(postedOutcome.JournalEntryId);

            await using (var verification = CreateContext(connectionString))
            {
                var fact = await verification.JournalLineCurrencyFacts
                    .AsNoTracking()
                    .SingleAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.Id == seed.CurrencyFactId,
                        cancellationToken);
                var sourceLine = await verification.JournalEntryLines
                    .AsNoTracking()
                    .SingleAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.Id == fact.JournalEntryLineId,
                        cancellationToken);
                var activeLine = await verification.FxRevaluationLines
                    .AsNoTracking()
                    .SingleAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.SourceJournalLineCurrencyFactId == seed.CurrencyFactId &&
                            item.IsActiveEffect,
                        cancellationToken);

                var sourceBaseCarrying = sourceLine.Debit - sourceLine.Credit;
                var fxControlAccountEffect = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item =>
                        item.CompanyId == seed.CompanyId &&
                        item.JournalEntryId == revaluationJournalId &&
                        item.AccountId == seed.ReceivableAccountId)
                    .SumAsync(item => item.Debit - item.Credit, cancellationToken);
                var fxGainAccountEffect = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item =>
                        item.CompanyId == seed.CompanyId &&
                        item.JournalEntryId == revaluationJournalId &&
                        item.AccountId == seed.GainAccountId)
                    .SumAsync(item => item.Credit - item.Debit, cancellationToken);

                Assert.Equal(70.000m, sourceBaseCarrying);
                Assert.Equal(70.000m, activeLine.PriorBaseCarryingAmount);
                Assert.Equal(72.000m, activeLine.RevaluedBaseAmount);
                Assert.Equal(2.000m, activeLine.SignedGainLossAmount);
                Assert.Equal(activeLine.SignedGainLossAmount, fxControlAccountEffect);
                Assert.Equal(activeLine.SignedGainLossAmount, fxGainAccountEffect);
                Assert.Equal(activeLine.RevaluedBaseAmount, sourceBaseCarrying + fxControlAccountEffect);
            }

            var reversed = await service.ReverseAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(1) },
                postedOutcome.RunId,
                new ReverseFxRevaluationCommand(
                    Guid.Parse("d7f06713-3a0e-49cc-9175-21d9e5637102"),
                    new DateOnly(2026, 12, 31),
                    "Close FX reconciliation cycle",
                    postedOutcome.RowVersion),
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, reversed.Status);
            var reversal = Assert.IsType<FxRevaluationReversalOutcomeSnapshot>(reversed.Value);

            await using (var verification = CreateContext(connectionString))
            {
                var netFxControlEffect = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item =>
                        item.CompanyId == seed.CompanyId &&
                        (item.JournalEntryId == revaluationJournalId ||
                         item.JournalEntryId == reversal.ReversalJournalEntryId) &&
                        item.AccountId == seed.ReceivableAccountId)
                    .SumAsync(item => item.Debit - item.Credit, cancellationToken);
                var netFxGainEffect = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item =>
                        item.CompanyId == seed.CompanyId &&
                        (item.JournalEntryId == revaluationJournalId ||
                         item.JournalEntryId == reversal.ReversalJournalEntryId) &&
                        item.AccountId == seed.GainAccountId)
                    .SumAsync(item => item.Credit - item.Debit, cancellationToken);
                var activeCount = await verification.FxRevaluationLines.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.SourceJournalLineCurrencyFactId == seed.CurrencyFactId &&
                        item.IsActiveEffect,
                    cancellationToken);

                Assert.Equal(0m, netFxControlEffect);
                Assert.Equal(0m, netFxGainEffect);
                Assert.Equal(0, activeCount);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SameRunKeyWithDifferentMaterialIsRejectedWithoutSecondEffect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxRunConflict_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed);

            var first = await service.PostAsync(
                actor,
                PostCommand(
                    seed,
                    Guid.Parse("49d77617-c013-46ca-b559-512ad11af101"),
                    "FY2026-USD-AR",
                    0.720m),
                cancellationToken);
            var conflict = await service.PostAsync(
                actor,
                PostCommand(
                    seed,
                    Guid.Parse("49d77617-c013-46ca-b559-512ad11af102"),
                    "FY2026-USD-AR",
                    0.730m),
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, first.Status);
            Assert.Equal(FxRevaluationOperationStatus.RunConflict, conflict.Status);
            Assert.Contains(
                conflict.Issues,
                issue => issue.Code == FxRevaluationIssueCodes.RunKeyReuseMismatch);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(1, await verification.FxRevaluationRuns.CountAsync(cancellationToken));
            Assert.Equal(1, await verification.JournalEntries.CountAsync(
                item => item.CompanyId == seed.CompanyId &&
                        item.JournalType == (byte)JournalType.FxRevaluation,
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task FxWorkflowReversalCreatesExactRxAndReleasesExposureForLaterRevaluation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxReversal_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed);
            var posted = await service.PostAsync(
                actor,
                PostCommand(
                    seed,
                    Guid.Parse("6ef2edac-c90c-441a-98fe-44535661c201"),
                    "FY2026-USD-AR",
                    0.720m),
                cancellationToken);
            var postedOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(posted.Value);
            var journalId = Assert.IsType<long>(postedOutcome.JournalEntryId);

            var directReverse = await new EfJournalStore(connectionString).ReversePostedAsync(
                seed.CompanyId,
                journalId,
                seed.UserId,
                Guid.Parse("6ef2edac-c90c-441a-98fe-44535661c202"),
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(1),
                new DateOnly(2026, 12, 31),
                seed.FiscalYearId,
                seed.PeriodId,
                "Wrong reversal path",
                cancellationToken);

            Assert.Equal(JournalReverseStoreStatus.LifecycleConflict, directReverse.Status);
            Assert.Contains(
                directReverse.Issues,
                issue => issue.Code == JournalIssueCodes.JournalReversalSourceInvalid);

            var reverseCommand = new ReverseFxRevaluationCommand(
                Guid.Parse("6ef2edac-c90c-441a-98fe-44535661c203"),
                new DateOnly(2026, 12, 31),
                "Period-end automatic reversal",
                postedOutcome.RowVersion);
            var reversed = await service.ReverseAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(2) },
                postedOutcome.RunId,
                reverseCommand,
                cancellationToken);
            var retry = await service.ReverseAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(3) },
                postedOutcome.RunId,
                reverseCommand,
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, reversed.Status);
            Assert.Equal(FxRevaluationOperationStatus.Success, retry.Status);
            var reversal = Assert.IsType<FxRevaluationReversalOutcomeSnapshot>(reversed.Value);
            var retryOutcome = Assert.IsType<FxRevaluationReversalOutcomeSnapshot>(retry.Value);
            Assert.Equal(reversal.ReversalJournalEntryId, retryOutcome.ReversalJournalEntryId);
            Assert.StartsWith("RX-2026-", reversal.ReversalJournalNo, StringComparison.Ordinal);
            Assert.Equal(2.000m, reversal.TotalDebit);
            Assert.Equal(2.000m, reversal.TotalCredit);

            await using (var verification = CreateContext(connectionString))
            {
                var run = await verification.FxRevaluationRuns
                    .AsNoTracking()
                    .SingleAsync(item => item.Id == postedOutcome.RunId, cancellationToken);
                Assert.Equal((byte)FxRevaluationRunStatus.Reversed, run.Status);
                Assert.Equal(reversal.ReversalJournalEntryId, run.ReversalJournalEntryId);

                var activeCount = await verification.FxRevaluationLines.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.SourceJournalLineCurrencyFactId == seed.CurrencyFactId &&
                        item.IsActiveEffect,
                    cancellationToken);
                Assert.Equal(0, activeCount);

                var originalLines = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item => item.JournalEntryId == journalId)
                    .OrderBy(item => item.LineNo)
                    .ToArrayAsync(cancellationToken);
                var reversalLines = await verification.JournalEntryLines
                    .AsNoTracking()
                    .Where(item => item.JournalEntryId == reversal.ReversalJournalEntryId)
                    .OrderBy(item => item.LineNo)
                    .ToArrayAsync(cancellationToken);
                Assert.Equal(originalLines.Length, reversalLines.Length);
                for (var index = 0; index < originalLines.Length; index++)
                {
                    Assert.Equal(originalLines[index].Debit, reversalLines[index].Credit);
                    Assert.Equal(originalLines[index].Credit, reversalLines[index].Debit);
                }
            }

            var next = await service.PostAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(4) },
                PostCommand(
                    seed,
                    Guid.Parse("6ef2edac-c90c-441a-98fe-44535661c204"),
                    "FY2026-USD-AR-AFTER-RX",
                    0.710m),
                cancellationToken);
            Assert.Equal(FxRevaluationOperationStatus.Success, next.Status);
            Assert.Equal(FxRevaluationRunStatus.Posted, next.Value!.Status);
            Assert.NotEqual(postedOutcome.RunId, next.Value.RunId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task LockedPeriodRejectsRevaluationWithoutPartialState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxLocked_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods.SingleAsync(
                    item => item.Id == seed.PeriodId,
                    cancellationToken);
                period.Status = 2;
                period.LockedAtUtc = DateTime.UtcNow;
                period.LockedByUserId = seed.UserId;
                period.LockReason = "Period close";
                await context.SaveChangesAsync(cancellationToken);
            }

            var result = await CreateService(connectionString).PostAsync(
                Actor(seed),
                PostCommand(
                    seed,
                    Guid.Parse("95e84076-2402-431f-8aec-d2e75f12d301"),
                    "FY2026-USD-LOCKED",
                    0.720m),
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.PeriodLocked, result.Status);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(0, await verification.FxRevaluationRuns.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.CommandExecutions.CountAsync(
                item => item.CommandType == FinancialCommandTypes.PostFxRevaluation,
                cancellationToken));
            Assert.Equal(0, await verification.JournalEntries.CountAsync(
                item => item.JournalType == (byte)JournalType.FxRevaluation,
                cancellationToken));
            Assert.Equal(0, await verification.DocumentSequences.CountAsync(
                item => item.DocumentType == (byte)FinancialDocumentType.FxRevaluation,
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task NoEffectRunIsDurableAndIdempotentWithoutZeroJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxNoEffect_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed);
            var command = PostCommand(
                seed,
                Guid.Parse("27bd2036-c668-4ff7-9ef4-536e85c5f401"),
                "FY2026-USD-NO-EFFECT",
                0.700m);

            var first = await service.PostAsync(actor, command, cancellationToken);
            var retry = await service.PostAsync(
                actor,
                command with
                {
                    CommandId = Guid.Parse("27bd2036-c668-4ff7-9ef4-536e85c5f402")
                },
                cancellationToken);

            Assert.Equal(FxRevaluationOperationStatus.Success, first.Status);
            Assert.Equal(FxRevaluationOperationStatus.Success, retry.Status);
            Assert.Equal(FxRevaluationRunStatus.NoEffect, first.Value!.Status);
            Assert.Null(first.Value.JournalEntryId);
            Assert.Null(first.Value.JournalNo);
            Assert.Equal(first.Value.RunId, retry.Value!.RunId);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(1, await verification.FxRevaluationRuns.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.JournalEntries.CountAsync(
                item => item.JournalType == (byte)JournalType.FxRevaluation,
                cancellationToken));
            Assert.Equal(0, await verification.DocumentSequences.CountAsync(
                item => item.DocumentType == (byte)FinancialDocumentType.FxRevaluation,
                cancellationToken));
            Assert.Equal(1, await verification.AuditEvents.CountAsync(
                item => item.EventType == "FX_REVALUATION_NO_EFFECT",
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ConcurrentSameRunKeyWithDistinctCommandIdsCommitsOneFinancialEffect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxConcurrent_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var actor = Actor(seed);
            var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstCommand = PostCommand(
                seed,
                Guid.Parse("c1696fc6-ee3a-4e78-ac5c-d8989f855001"),
                "FY2026-USD-CONCURRENT",
                0.720m);
            var secondCommand = firstCommand with
            {
                CommandId = Guid.Parse("c1696fc6-ee3a-4e78-ac5c-d8989f855002")
            };

            var firstTask = PostAfterGateAsync(
                connectionString,
                actor,
                firstCommand,
                start.Task,
                cancellationToken);
            var secondTask = PostAfterGateAsync(
                connectionString,
                actor with { CorrelationId = Guid.Parse("cb2d1434-cfb7-4ea5-bf30-624a9a8b986e") },
                secondCommand,
                start.Task,
                cancellationToken);
            start.SetResult(true);

            var results = await Task.WhenAll(firstTask, secondTask);
            Assert.All(
                results,
                result => Assert.Equal(FxRevaluationOperationStatus.Success, result.Status));
            var firstOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(results[0].Value);
            var secondOutcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(results[1].Value);
            Assert.Equal(firstOutcome.RunId, secondOutcome.RunId);
            Assert.Equal(firstOutcome.JournalEntryId, secondOutcome.JournalEntryId);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(1, await verification.FxRevaluationRuns.CountAsync(cancellationToken));
            Assert.Equal(1, await verification.JournalEntries.CountAsync(
                item => item.JournalType == (byte)JournalType.FxRevaluation,
                cancellationToken));
            Assert.Equal(2, await verification.CommandExecutions.CountAsync(
                item => item.CommandType == FinancialCommandTypes.PostFxRevaluation,
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAfterGateAsync(
        string connectionString,
        FxRevaluationActor actor,
        PostFxRevaluationCommand command,
        Task start,
        CancellationToken cancellationToken)
    {
        await start.WaitAsync(cancellationToken);
        return await CreateService(connectionString).PostAsync(actor, command, cancellationToken);
    }

    private static FxRevaluationService CreateService(string connectionString) =>
        new(new EfFxRevaluationStore(connectionString));

    private static FxRevaluationActor Actor(SeedState seed) =>
        new(
            seed.CompanyId,
            seed.UserId,
            Guid.Parse("a8790c2a-b944-46f1-80c2-88e2257aab44"),
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc));

    private static PostFxRevaluationCommand PostCommand(
        SeedState seed,
        Guid commandId,
        string runKey,
        decimal rate) =>
        new(
            commandId,
            runKey,
            new DateOnly(2026, 12, 31),
            new DateOnly(2026, 12, 31),
            new ExchangeRateQuote(
                "USD",
                "JOD",
                rate,
                new DateOnly(2026, 12, 31),
                "CBJ-DAILY",
                "CBJ-2026-12-31"),
            null,
            seed.GainAccountId,
            seed.LossAccountId,
            [
                new FxRevaluationExposureCommand(
                    seed.CurrencyFactId,
                    FxExposureKind.Receivable,
                    new CurrencyAmount("USD", 100.00m),
                    new CurrencyAmount("JOD", 70.000m))
            ]);

    [Fact]
    public async Task RevaluationSucceedsForForeignCurrencyBankAccountWithMonetaryCashOrBankExposure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFxBankReval_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            long usdBankAccountId;
            long bankCurrencyFactId;

            await using (var context = CreateContext(connectionString))
            {
                var usdBank = new Account
                {
                    CompanyId = seed.CompanyId,
                    Code = "1113",
                    NameEn = "USD Operating Bank",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    IsBankAccount = true,
                    IsControlAccount = false,
                    RequiresParty = false,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var fundingEquity = new Account
                {
                    CompanyId = seed.CompanyId,
                    Code = "3101",
                    NameEn = "USD Funding Equity",
                    AccountClass = (byte)AccountClass.Equity,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(usdBank, fundingEquity);
                await context.SaveChangesAsync(cancellationToken);
                usdBankAccountId = usdBank.Id;

                var bankJournalNow = DateTime.UtcNow;
                var bankJournal = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "JV-2026-BANK01",
                    JournalType = (byte)JournalType.General,
                    DocumentDate = new DateOnly(2026, 12, 11),
                    PostingDate = new DateOnly(2026, 12, 11),
                    FiscalYearId = seed.FiscalYearId,
                    AccountingPeriodId = seed.PeriodId,
                    Description = "USD bank funding",
                    Status = (byte)JournalStatus.Draft,
                    TotalDebit = 0m,
                    TotalCredit = 0m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = bankJournalNow
                };
                context.JournalEntries.Add(bankJournal);
                await context.SaveChangesAsync(cancellationToken);

                var bankDebitLine = new JournalEntryLine
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryId = bankJournal.Id,
                    LineNo = 1,
                    AccountId = usdBankAccountId,
                    PartyId = null,
                    Debit = 70.000m,
                    Credit = 0m,
                    Description = "USD bank balance",
                    CreatedAtUtc = bankJournalNow
                };
                var equityCreditLine = new JournalEntryLine
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryId = bankJournal.Id,
                    LineNo = 2,
                    AccountId = fundingEquity.Id,
                    PartyId = null,
                    Debit = 0m,
                    Credit = 70.000m,
                    Description = "USD funding",
                    CreatedAtUtc = bankJournalNow
                };
                context.JournalEntryLines.AddRange(bankDebitLine, equityCreditLine);
                await context.SaveChangesAsync(cancellationToken);

                bankJournal.Status = (byte)JournalStatus.Posted;
                bankJournal.TotalDebit = 70.000m;
                bankJournal.TotalCredit = 70.000m;
                bankJournal.PostedByUserId = seed.UserId;
                bankJournal.PostedAtUtc = bankJournalNow;
                await context.SaveChangesAsync(cancellationToken);

                var bankFact = new JournalLineCurrencyFact
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryLineId = bankDebitLine.Id,
                    TransactionCurrencyCode = "USD",
                    TransactionAmount = 100.000000m,
                    BaseCurrencyCode = "JOD",
                    Rate = 0.700000000000m,
                    RateEffectiveDate = new DateOnly(2026, 12, 11),
                    RateSource = "CBJ-DAILY",
                    RateSourceReference = "CBJ-2026-12-11"
                };
                context.JournalLineCurrencyFacts.Add(bankFact);
                await context.SaveChangesAsync(cancellationToken);
                bankCurrencyFactId = bankFact.Id;
            }

            var service = CreateService(connectionString);
            var actor = Actor(seed);
            var command = new PostFxRevaluationCommand(
                Guid.NewGuid(),
                "FY2026-USD-BANK",
                new DateOnly(2026, 12, 31),
                new DateOnly(2026, 12, 31),
                new ExchangeRateQuote(
                    "USD",
                    "JOD",
                    0.720m,
                    new DateOnly(2026, 12, 31),
                    "CBJ-DAILY",
                    "CBJ-2026-12-31"),
                null,
                seed.GainAccountId,
                seed.LossAccountId,
                [
                    new FxRevaluationExposureCommand(
                        bankCurrencyFactId,
                        FxExposureKind.MonetaryCashOrBank,
                        new CurrencyAmount("USD", 100.00m),
                        new CurrencyAmount("JOD", 70.000m))
                ]);

            var result = await service.PostAsync(actor, command, cancellationToken);
            Assert.Equal(FxRevaluationOperationStatus.Success, result.Status);
            var outcome = Assert.IsType<FxRevaluationPostOutcomeSnapshot>(result.Value);
            Assert.Equal(FxRevaluationRunStatus.Posted, outcome.Status);
            Assert.Equal(2.000m, outcome.TotalDebit);
            Assert.Equal(2.000m, outcome.TotalCredit);

            await using var verification = CreateContext(connectionString);
            var lines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(l => l.CompanyId == seed.CompanyId && l.JournalEntryId == outcome.JournalEntryId)
                .OrderBy(l => l.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, lines.Length);
            Assert.Equal(usdBankAccountId, lines[0].AccountId);
            Assert.Null(lines[0].PartyId);
            Assert.Equal(2.000m, lines[0].Debit);
            Assert.Equal(seed.GainAccountId, lines[1].AccountId);
            Assert.Equal(2.000m, lines[1].Credit);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "FXREVAL",
            NameEn = "FX Revaluation Test",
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
            Username = "fx-user",
            DisplayName = "FX User",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        context.CurrencyMasters.AddRange(
            NewCurrency(company.Id, "JOD", 3),
            NewCurrency(company.Id, "USD", 2));
        await context.SaveChangesAsync(cancellationToken);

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
        context.FiscalYears.Add(fiscalYear);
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

        var receivable = Account(
            company.Id,
            user.Id,
            "11201",
            AccountClass.Asset,
            "D",
            true,
            PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsReceivable);
        var sourceRevenue = Account(
            company.Id,
            user.Id,
            "4100",
            AccountClass.Revenue,
            "C");
        var gain = Account(
            company.Id,
            user.Id,
            "4790",
            AccountClass.Revenue,
            "C");
        var loss = Account(
            company.Id,
            user.Id,
            "6790",
            AccountClass.Expense,
            "D");
        context.Accounts.AddRange(receivable, sourceRevenue, gain, loss);
        await context.SaveChangesAsync(cancellationToken);

        var customer = new Party
        {
            CompanyId = company.Id,
            PartyCode = "C-001",
            PartyType = (byte)PartyType.Customer,
            NameEn = "FX Customer",
            DefaultReceivableAccountId = receivable.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Parties.Add(customer);
        await context.SaveChangesAsync(cancellationToken);

        var sourceJournalNow = DateTime.UtcNow;
        var sourceJournal = new JournalEntry
        {
            CompanyId = company.Id,
            JournalNo = "JV-2026-FX-SOURCE",
            JournalType = (byte)JournalType.General,
            DocumentDate = new DateOnly(2026, 12, 11),
            PostingDate = new DateOnly(2026, 12, 11),
            FiscalYearId = fiscalYear.Id,
            AccountingPeriodId = period.Id,
            Description = "USD receivable recognition",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = user.Id,
            CreatedAtUtc = sourceJournalNow
        };
        context.JournalEntries.Add(sourceJournal);
        await context.SaveChangesAsync(cancellationToken);

        var receivableLine = new JournalEntryLine
        {
            CompanyId = company.Id,
            JournalEntryId = sourceJournal.Id,
            LineNo = 1,
            AccountId = receivable.Id,
            PartyId = customer.Id,
            Debit = 70.000m,
            Credit = 0m,
            Description = "USD receivable",
            CreatedAtUtc = sourceJournalNow
        };
        var revenueLine = new JournalEntryLine
        {
            CompanyId = company.Id,
            JournalEntryId = sourceJournal.Id,
            LineNo = 2,
            AccountId = sourceRevenue.Id,
            Debit = 0m,
            Credit = 70.000m,
            Description = "Revenue",
            CreatedAtUtc = sourceJournalNow
        };
        context.JournalEntryLines.AddRange(receivableLine, revenueLine);
        await context.SaveChangesAsync(cancellationToken);

        sourceJournal.Status = (byte)JournalStatus.Posted;
        sourceJournal.TotalDebit = 70.000m;
        sourceJournal.TotalCredit = 70.000m;
        sourceJournal.PostedByUserId = user.Id;
        sourceJournal.PostedAtUtc = sourceJournalNow;
        await context.SaveChangesAsync(cancellationToken);

        var fact = new JournalLineCurrencyFact
        {
            CompanyId = company.Id,
            JournalEntryLineId = receivableLine.Id,
            TransactionCurrencyCode = "USD",
            TransactionAmount = 100.000000m,
            BaseCurrencyCode = "JOD",
            Rate = 0.700000000000m,
            RateEffectiveDate = new DateOnly(2026, 12, 11),
            RateSource = "CBJ-DAILY",
            RateSourceReference = "CBJ-2026-12-11"
        };
        context.JournalLineCurrencyFacts.Add(fact);
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            receivable.Id,
            customer.Id,
            gain.Id,
            loss.Id,
            fact.Id);
    }

    private static CurrencyMaster NewCurrency(long companyId, string code, byte scale) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            Scale = scale,
            IsActive = true
        };

    private static Account Account(
        long companyId,
        long userId,
        string code,
        AccountClass accountClass,
        string normalBalance,
        bool requiresParty = false,
        PartyRoleRequirement partyRole = PartyRoleRequirement.None,
        ControlAccountType controlType = ControlAccountType.None) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = requiresParty,
            PartyRoleRequirement = (byte)partyRole,
            IsControlAccount = controlType != ControlAccountType.None,
            ControlAccountType = (byte)controlType,
            CreatedByUserId = userId,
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
                "LEDGERFLOW_TEST_CONNECTION is required for FX revaluation integration tests.")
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

    private sealed record SeedState(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long ReceivableAccountId,
        long CustomerPartyId,
        long GainAccountId,
        long LossAccountId,
        long CurrencyFactId);
}
