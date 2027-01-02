using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Taxes;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class TaxDocumentStoreTests
{
    [Fact]
    public async Task OutputTaxDocumentPostsBalancedJournalWithTaxEvidenceAndIsIdempotent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxDocument_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var actor = Actor(seed);
            var command = OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40001"));

            var posted = await service.PostAsync(actor, command, cancellationToken);

            Assert.Equal(TaxDocumentOperationStatus.Success, posted.Status);
            var outcome = Assert.IsType<TaxDocumentPostOutcomeSnapshot>(posted.Value);
            Assert.StartsWith("TX-2026-", outcome.JournalNo, StringComparison.Ordinal);
            Assert.Equal(127.600m, outcome.TotalDebit);
            Assert.Equal(127.600m, outcome.TotalCredit);
            Assert.Equal(17.600m, outcome.TaxAmount);
            Assert.Equal(2, outcome.TaxFactCount);

            await using (var context = CreateContext(connectionString))
            {
                var journal = await context.JournalEntries.AsNoTracking().SingleAsync(item => item.Id == outcome.JournalEntryId, cancellationToken);
                Assert.Equal((byte)JournalType.TaxDocument, journal.JournalType);
                Assert.Equal((byte)JournalStatus.Posted, journal.Status);

                var lines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == journal.Id).ToArrayAsync(cancellationToken);
                Assert.Equal(5, lines.Length);
                Assert.Equal(lines.Sum(item => item.Debit), lines.Sum(item => item.Credit));
                Assert.Equal(127.600m, lines.Single(item => item.AccountId == seed.ReceivableAccountId).Debit);
                Assert.Equal(seed.CustomerPartyId, lines.Single(item => item.AccountId == seed.ReceivableAccountId).PartyId);

                var lineIds = lines.Select(item => item.Id).ToArray();
                var facts = await context.JournalLineTaxFacts.AsNoTracking().Where(item => lineIds.Contains(item.JournalEntryLineId)).ToArrayAsync(cancellationToken);
                Assert.Equal(2, facts.Length);
                Assert.All(facts, fact => Assert.Equal(seed.OutputVersionId, fact.TaxRateVersionId));
                Assert.Equal(
                    facts.Sum(item => item.TaxAmount),
                    lines.Where(item => item.AccountId == seed.OutputTaxAccountId).Sum(item => item.Credit - item.Debit));
                Assert.All(
                    facts,
                    fact => Assert.Equal(seed.RevenueAccountId, lines.Single(item => item.Id == fact.JournalEntryLineId).AccountId));

                Assert.Equal(1, await context.DocumentSequences.CountAsync(item => item.CompanyId == seed.CompanyId && item.DocumentType == (byte)FinancialDocumentType.TaxDocument, cancellationToken));
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == "TAX_DOCUMENT_POSTED", cancellationToken));
                Assert.Equal(1, await context.CommandExecutions.CountAsync(item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.PostTaxDocument, cancellationToken));
            }

            var replay = await service.PostAsync(actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(5) }, command, cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, replay.Status);
            Assert.Equal(outcome.JournalEntryId, replay.Value!.JournalEntryId);
            Assert.Equal(outcome.JournalNo, replay.Value.JournalNo);

            var changed = await service.PostAsync(
                actor,
                command with { Lines = [command.Lines[0] with { Amount = 101.000m }, command.Lines[1]] },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.CommandConflict, changed.Status);
            Assert.Contains(changed.Issues, issue => issue.Code == TaxDocumentIssueCodes.CommandIdReuseMismatch);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal(1, await context.JournalEntries.CountAsync(item => item.CompanyId == seed.CompanyId && item.JournalType == (byte)JournalType.TaxDocument, cancellationToken));
            }

            var genericReverse = await new EfJournalStore(connectionString).ReversePostedAsync(
                seed.CompanyId,
                outcome.JournalEntryId,
                seed.UserId,
                Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40002"),
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(10),
                new DateOnly(2026, 12, 20),
                seed.FiscalYearId,
                seed.PeriodId,
                "Wrong reversal path",
                cancellationToken);
            Assert.Equal(JournalReverseStoreStatus.LifecycleConflict, genericReverse.Status);
            Assert.Contains(genericReverse.Issues, issue => issue.Code == JournalIssueCodes.JournalReversalSourceInvalid);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task InputCreditDocumentPostsAndConfigurationAccountPeriodAndDimensionRulesFailClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxDocumentRules_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var actor = Actor(seed);

            var credit = await service.PostAsync(
                actor,
                new PostTaxDocumentCommand(
                    Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40101"),
                    TaxFlowDirection.Input,
                    TaxAdjustmentKind.Credit,
                    TaxPricingBasis.Inclusive,
                    new DateOnly(2026, 12, 15),
                    new DateOnly(2026, 12, 15),
                    new DateOnly(2026, 12, 15),
                    new DateOnly(2026, 12, 1),
                    seed.PayableAccountId,
                    seed.SupplierPartyId,
                    "SCN-77",
                    "Supplier credit note",
                    [new TaxDocumentLineCommand(1, seed.ExpenseAccountId, seed.InputTaxCodeId, 116.000m, "Returned goods")]),
                cancellationToken);

            Assert.Equal(TaxDocumentOperationStatus.Success, credit.Status);
            await using (var context = CreateContext(connectionString))
            {
                var lines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == credit.Value!.JournalEntryId).ToArrayAsync(cancellationToken);
                Assert.Equal(116.000m, lines.Single(item => item.AccountId == seed.PayableAccountId).Debit);
                Assert.Equal(100.000m, lines.Single(item => item.AccountId == seed.ExpenseAccountId).Credit);
                Assert.Equal(16.000m, lines.Single(item => item.AccountId == seed.InputTaxAccountId).Credit);
                var fact = await context.JournalLineTaxFacts.AsNoTracking().SingleAsync(item => item.CompanyId == seed.CompanyId && item.TaxCodeId == seed.InputTaxCodeId, cancellationToken);
                Assert.Equal((byte)TaxAdjustmentKind.Credit, fact.AdjustmentKind);
                Assert.Equal(new DateOnly(2026, 12, 1), fact.RateDate);
                Assert.Equal(16.000000m, fact.RecoverableTaxAmount);
            }

            var withoutParty = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40102")) with { CounterpartyPartyId = null },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, withoutParty.Status);
            Assert.Contains(withoutParty.Issues, issue => issue.Code == TaxDocumentIssueCodes.AccountInvalid);

            var wrongBaseAccount = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40103")) with
                {
                    Lines = [new TaxDocumentLineCommand(1, seed.ReceivableAccountId, seed.OutputTaxCodeId, 10.000m, null)]
                },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, wrongBaseAccount.Status);
            Assert.Contains(wrongBaseAccount.Issues, issue => issue.Code == TaxDocumentIssueCodes.AccountInvalid && issue.LineNo == 1);

            var unconfigured = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40104")) with
                {
                    Lines = [new TaxDocumentLineCommand(1, seed.RevenueAccountId, seed.UnconfiguredTaxCodeId, 10.000m, null)]
                },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, unconfigured.Status);
            Assert.Contains(unconfigured.Issues, issue => issue.Message.Contains("no configured tax posting account", StringComparison.Ordinal));

            await using (var context = CreateContext(connectionString))
            {
                var code = await context.TaxCodes.SingleAsync(item => item.Id == seed.UnconfiguredTaxCodeId, cancellationToken);
                code.IsActive = false;
                await context.SaveChangesAsync(cancellationToken);
            }

            var inactive = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40105")) with
                {
                    Lines = [new TaxDocumentLineCommand(1, seed.RevenueAccountId, seed.UnconfiguredTaxCodeId, 10.000m, null)]
                },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, inactive.Status);
            Assert.Contains(inactive.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxConfigurationInvalid);

            await using (var context = CreateContext(connectionString))
            {
                context.DimensionPolicies.Add(new DimensionPolicy
                {
                    CompanyId = seed.CompanyId,
                    TargetType = 2,
                    DocumentType = (byte)FinancialDocumentType.TaxDocument,
                    DimensionType = 1,
                    Requirement = 2,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                });
                await context.SaveChangesAsync(cancellationToken);
            }

            var dimensionRequired = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40106")),
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, dimensionRequired.Status);
            Assert.Contains(dimensionRequired.Issues, issue => issue.Code == TaxDocumentIssueCodes.DimensionRequired);

            await using (var context = CreateContext(connectionString))
            {
                var policy = await context.DimensionPolicies.SingleAsync(item => item.CompanyId == seed.CompanyId, cancellationToken);
                policy.IsActive = false;
                var period = await context.AccountingPeriods.SingleAsync(item => item.Id == seed.PeriodId, cancellationToken);
                period.Status = 2;
                period.LockedByUserId = seed.UserId;
                period.LockedAtUtc = DateTime.UtcNow;
                period.LockReason = "Tax period close";
                await context.SaveChangesAsync(cancellationToken);
            }

            var locked = await service.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40107")),
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.PeriodLocked, locked.Status);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal(1, await context.JournalEntries.CountAsync(item => item.CompanyId == seed.CompanyId && item.JournalType == (byte)JournalType.TaxDocument, cancellationToken));
                Assert.Equal(1, await context.JournalLineTaxFacts.CountAsync(item => item.CompanyId == seed.CompanyId, cancellationToken));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ActivationGateAndTaxPeriodLifecycleFailClosedAndAreAudited()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxCompliance_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken, configureTaxControls: false);
            var documents = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var compliance = new TaxComplianceService(new EfTaxComplianceStore(connectionString));
            var actor = Actor(seed);

            var notActivated = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40201")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, notActivated.Status);
            Assert.Contains(notActivated.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxActivationRequired);

            var activationCommand = new SetTaxActivationCommand(
                true,
                "ISTD-SYNTHETIC-2026",
                new DateOnly(2026, 1, 1),
                "PR-TAX-SYNTHETIC",
                new DateOnly(2026, 12, 9),
                null,
                "Initial synthetic activation");
            var activation = await compliance.SetActivationAsync(actor, activationCommand, cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, activation.Status);

            var expired = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40202")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, expired.Status);
            Assert.Contains(expired.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxActivationRequired && issue.Message.Contains("expired", StringComparison.Ordinal));

            var missingRowVersion = await compliance.SetActivationAsync(
                actor,
                activationCommand with { ReviewValidUntil = new DateOnly(2026, 12, 31) },
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.ConcurrencyConflict, missingRowVersion.Status);

            var tooLong = await compliance.SetActivationAsync(
                actor,
                activationCommand with { ReviewValidUntil = new DateOnly(2027, 6, 1), ExpectedRowVersion = activation.Value!.RowVersion },
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, tooLong.Status);

            var renewed = await compliance.SetActivationAsync(
                actor,
                activationCommand with { ReviewValidUntil = new DateOnly(2026, 12, 31), ExpectedRowVersion = activation.Value.RowVersion },
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, renewed.Status);
            Assert.False(activation.Value.RowVersion.SequenceEqual(renewed.Value!.RowVersion));

            var noPeriod = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40203")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.ValidationFailed, noPeriod.Status);
            Assert.Contains(noPeriod.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxPeriodNotOpen);

            var december = await compliance.CreatePeriodAsync(
                actor,
                new CreateTaxPeriodCommand(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, december.Status);
            Assert.Equal(TaxPeriodStatus.Open, december.Value!.Status);

            var overlap = await compliance.CreatePeriodAsync(
                actor,
                new CreateTaxPeriodCommand(new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 14)),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, overlap.Status);
            Assert.Contains(overlap.Issues, issue => issue.Code == TaxComplianceIssueCodes.TaxPeriodOverlap);

            var closed = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Closed, december.Value.RowVersion, "Return prepared"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, closed.Status);

            var lockedPost = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40204")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.PeriodLocked, lockedPost.Status);
            Assert.Contains(lockedPost.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxPeriodNotOpen);

            var stale = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Open, december.Value.RowVersion, "Stale reopen"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.ConcurrencyConflict, stale.Status);

            var reopened = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Open, closed.Value!.RowVersion, "Correction required"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, reopened.Status);

            var posted = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40205")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, posted.Status);

            var closedAgain = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Closed, reopened.Value!.RowVersion, "Return final"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, closedAgain.Status);
            var filed = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Filed, closedAgain.Value!.RowVersion, "Return filed"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, filed.Status);

            var reopenFiled = await compliance.ChangePeriodStatusAsync(
                actor,
                december.Value.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Open, filed.Value!.RowVersion, "Not allowed"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.LifecycleConflict, reopenFiled.Status);
            Assert.Contains(reopenFiled.Issues, issue => issue.Code == TaxComplianceIssueCodes.TaxPeriodTransitionInvalid);

            var periods = await compliance.ListPeriodsAsync(seed.CompanyId, cancellationToken);
            Assert.Equal(TaxPeriodStatus.Filed, Assert.Single(periods).Status);
            Assert.True((await compliance.GetActivationAsync(seed.CompanyId, cancellationToken))!.IsActive);

            await using var context = CreateContext(connectionString);
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == "TAX_PERIOD_CREATED", cancellationToken));
            Assert.Equal(4, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == "TAX_PERIOD_STATUS_CHANGED", cancellationToken));
            Assert.Equal(2, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == "TAX_ACTIVATION_CHANGED", cancellationToken));
            Assert.Equal(1, await context.JournalEntries.CountAsync(item => item.CompanyId == seed.CompanyId && item.JournalType == (byte)JournalType.TaxDocument, cancellationToken));

            await Assert.ThrowsAsync<SqlException>(() => context.Database.ExecuteSqlAsync(
                $"UPDATE [acct].[TaxRegimeActivation] SET [ReviewValidUntil] = '2027-12-31' WHERE [CompanyId] = {seed.CompanyId};",
                cancellationToken));
            await Assert.ThrowsAsync<SqlException>(() => context.Database.ExecuteSqlAsync(
                $"UPDATE [acct].[TaxPeriod] SET [Status] = 4 WHERE [CompanyId] = {seed.CompanyId};",
                cancellationToken));

            await using var duplicateContext = CreateContext(connectionString);
            duplicateContext.TaxRegimeActivations.Add(new TaxRegimeActivationRecord
            {
                CompanyId = seed.CompanyId,
                IsActive = true,
                AuthorityReference = "ISTD-DUPLICATE",
                AuthorityVerifiedOn = new DateOnly(2026, 1, 1),
                ProfessionalReviewReference = "PR-TAX-DUPLICATE",
                ReviewValidUntil = new DateOnly(2026, 12, 31),
                UpdatedByUserId = seed.UserId,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicateContext.SaveChangesAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task TaxDocumentReversalIsGovernedAndTheSubledgerNetsTheReversedEffect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxReversal_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var documents = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var compliance = new TaxComplianceService(new EfTaxComplianceStore(connectionString));
            var actor = Actor(seed);

            var output = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40301")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, output.Status);
            var input = await documents.PostAsync(
                actor,
                new PostTaxDocumentCommand(
                    Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40302"),
                    TaxFlowDirection.Input,
                    TaxAdjustmentKind.Original,
                    TaxPricingBasis.Exclusive,
                    new DateOnly(2026, 12, 12),
                    new DateOnly(2026, 12, 12),
                    new DateOnly(2026, 12, 12),
                    null,
                    seed.PayableAccountId,
                    seed.SupplierPartyId,
                    "BILL-55",
                    "Taxable purchase",
                    [new TaxDocumentLineCommand(1, seed.ExpenseAccountId, seed.InputTaxCodeId, 50.000m, "Supplies")]),
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, input.Status);

            var before = await compliance.GetSubledgerAsync(seed.CompanyId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, before.Status);
            Assert.Equal(3, before.Value!.Lines.Count);
            Assert.Equal(17.600m, before.Value.OutputTax);
            Assert.Equal(8.000m, before.Value.RecoverableInputTax);
            Assert.Equal(9.600m, before.Value.NetTaxPayable);
            Assert.Equal("JOD", before.Value.CurrencyCode);

            var reverseCommand = new ReverseTaxDocumentCommand(
                Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40303"),
                new DateOnly(2026, 12, 20),
                "Invoice issued in error");
            var originalJournalId = output.Value!.JournalEntryId;
            var reversed = await documents.ReverseAsync(actor, originalJournalId, reverseCommand, cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, reversed.Status);
            var reversal = Assert.IsType<TaxDocumentReversalOutcomeSnapshot>(reversed.Value);
            Assert.StartsWith("RX-2026-", reversal.ReversalJournalNo, StringComparison.Ordinal);
            Assert.Equal(output.Value.JournalNo, reversal.OriginalJournalNo);
            Assert.Equal(127.600m, reversal.TotalDebit);
            Assert.Equal(127.600m, reversal.TotalCredit);
            Assert.Equal(2, reversal.TaxFactCount);

            await using (var context = CreateContext(connectionString))
            {
                var journal = await context.JournalEntries.AsNoTracking().SingleAsync(item => item.Id == reversal.ReversalJournalEntryId, cancellationToken);
                Assert.Equal((byte)JournalType.Reversal, journal.JournalType);
                Assert.Equal(originalJournalId, journal.ReversalOfJournalEntryId);

                var originalLineIds = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == originalJournalId).Select(item => item.Id).ToArrayAsync(cancellationToken);
                var originalFactIds = await context.JournalLineTaxFacts.AsNoTracking().Where(item => originalLineIds.Contains(item.JournalEntryLineId)).Select(item => item.Id).ToArrayAsync(cancellationToken);
                var reversalLines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == journal.Id).ToArrayAsync(cancellationToken);
                var reversalLineIds = reversalLines.Select(item => item.Id).ToArray();
                var reversalFacts = await context.JournalLineTaxFacts.AsNoTracking().Where(item => reversalLineIds.Contains(item.JournalEntryLineId)).ToArrayAsync(cancellationToken);
                Assert.Equal(2, reversalFacts.Length);
                Assert.Equal(originalFactIds.Order().ToArray(), reversalFacts.Select(item => item.ReversalOfTaxFactId!.Value).Order().ToArray());
                Assert.Equal(17.600m, reversalLines.Where(item => item.AccountId == seed.OutputTaxAccountId).Sum(item => item.Debit - item.Credit));
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == "TAX_DOCUMENT_REVERSED", cancellationToken));
                Assert.Equal(1, await context.CommandExecutions.CountAsync(item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.ReverseTaxDocument, cancellationToken));
            }

            var replay = await documents.ReverseAsync(actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(5) }, originalJournalId, reverseCommand, cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, replay.Status);
            Assert.Equal(reversal.ReversalJournalEntryId, replay.Value!.ReversalJournalEntryId);

            var mismatch = await documents.ReverseAsync(actor, originalJournalId, reverseCommand with { Reason = "Different reason" }, cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.CommandConflict, mismatch.Status);
            Assert.Contains(mismatch.Issues, issue => issue.Code == TaxDocumentIssueCodes.CommandIdReuseMismatch);

            var again = await documents.ReverseAsync(
                actor,
                originalJournalId,
                reverseCommand with { CommandId = Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40304") },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.LifecycleConflict, again.Status);
            Assert.Contains(again.Issues, issue => issue.Code == JournalIssueCodes.JournalAlreadyReversed);

            var reversalOfReversal = await documents.ReverseAsync(
                actor,
                reversal.ReversalJournalEntryId,
                reverseCommand with { CommandId = Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40305") },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.LifecycleConflict, reversalOfReversal.Status);
            Assert.Contains(reversalOfReversal.Issues, issue => issue.Code == TaxDocumentIssueCodes.ReversalSourceInvalid);

            var missing = await documents.ReverseAsync(
                actor,
                999_999,
                reverseCommand with { CommandId = Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40306") },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.NotFound, missing.Status);

            var after = await compliance.GetSubledgerAsync(seed.CompanyId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), cancellationToken);
            Assert.Equal(5, after.Value!.Lines.Count);
            Assert.Equal(0m, after.Value.OutputTax);
            Assert.Equal(8.000m, after.Value.RecoverableInputTax);
            Assert.Equal(-8.000m, after.Value.NetTaxPayable);
            var outputTotal = Assert.Single(after.Value.CodeTotals, total => total.TaxCode == "OUT-STD");
            Assert.Equal(4, outputTotal.EntryCount);
            Assert.Equal(0m, outputTotal.NetAmount);
            Assert.Equal(0m, outputTotal.TaxAmount);
            Assert.Equal(2, after.Value.Lines.Count(line => line.Entry.IsReversal && line.EffectSign == -1));

            var invalidRange = await compliance.GetSubledgerAsync(seed.CompanyId, new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1), cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, invalidRange.Status);

            var period = Assert.Single(await compliance.ListPeriodsAsync(seed.CompanyId, cancellationToken));
            var closed = await compliance.ChangePeriodStatusAsync(
                actor,
                period.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Closed, period.RowVersion, "Return prepared"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, closed.Status);

            var lockedReversal = await documents.ReverseAsync(
                actor,
                input.Value!.JournalEntryId,
                reverseCommand with { CommandId = Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40307") },
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.PeriodLocked, lockedReversal.Status);
            Assert.Contains(lockedReversal.Issues, issue => issue.Code == TaxDocumentIssueCodes.TaxPeriodNotOpen);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task TaxPeriodFilingRequiresTheSubledgerToReconcileToTheLedger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxReconciliation_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var documents = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var compliance = new TaxComplianceService(new EfTaxComplianceStore(connectionString));
            var journals = CreateJournalService(connectionString);
            var actor = Actor(seed);
            var from = new DateOnly(2026, 12, 1);
            var to = new DateOnly(2026, 12, 31);

            var output = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40401")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, output.Status);
            var reversed = await documents.ReverseAsync(
                actor,
                output.Value!.JournalEntryId,
                new ReverseTaxDocumentCommand(Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40402"), new DateOnly(2026, 12, 20), "Issued in error"),
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, reversed.Status);
            var reposted = await documents.PostAsync(actor, OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40403")), cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, reposted.Status);

            var balanced = await compliance.GetReconciliationAsync(seed.CompanyId, from, to, cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, balanced.Status);
            Assert.True(balanced.Value!.IsBalanced);
            var outputAccount = Assert.Single(balanced.Value.Accounts, account => account.AccountId == seed.OutputTaxAccountId);
            Assert.Equal(-17.600m, outputAccount.ExpectedNetDebit);
            Assert.Equal(-17.600m, outputAccount.LedgerNetDebit);
            Assert.Contains(balanced.Value.Accounts, account => account.AccountId == seed.InputTaxAccountId && account.IsBalanced);
            Assert.False(string.IsNullOrEmpty(outputAccount.AccountCode));

            await PostManualJournalAsync(journals, seed, seed.OutputTaxAccountId, seed.RevenueAccountId, 5.000m, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40404"), cancellationToken);

            var unbalanced = await compliance.GetReconciliationAsync(seed.CompanyId, from, to, cancellationToken);
            Assert.False(unbalanced.Value!.IsBalanced);
            var differing = Assert.Single(unbalanced.Value.Accounts, account => !account.IsBalanced);
            Assert.Equal(seed.OutputTaxAccountId, differing.AccountId);
            Assert.Equal(5.000m, differing.Difference);

            var period = Assert.Single(await compliance.ListPeriodsAsync(seed.CompanyId, cancellationToken));
            var closed = await compliance.ChangePeriodStatusAsync(
                actor,
                period.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Closed, period.RowVersion, "Return prepared"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, closed.Status);

            var blockedFiling = await compliance.ChangePeriodStatusAsync(
                actor,
                period.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Filed, closed.Value!.RowVersion, "Return filed"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.LifecycleConflict, blockedFiling.Status);
            Assert.Contains(blockedFiling.Issues, issue => issue.Code == TaxComplianceIssueCodes.TaxReconciliationUnbalanced);
            Assert.Equal(TaxPeriodStatus.Closed, Assert.Single(await compliance.ListPeriodsAsync(seed.CompanyId, cancellationToken)).Status);

            await PostManualJournalAsync(journals, seed, seed.RevenueAccountId, seed.OutputTaxAccountId, 5.000m, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40405"), cancellationToken);
            Assert.True((await compliance.GetReconciliationAsync(seed.CompanyId, from, to, cancellationToken)).Value!.IsBalanced);

            var filed = await compliance.ChangePeriodStatusAsync(
                actor,
                period.Id,
                new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Filed, closed.Value.RowVersion, "Return filed"),
                cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, filed.Status);
            Assert.Equal(TaxPeriodStatus.Filed, filed.Value!.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task TaxPaymentVoucherToIstdKeepsTaxReconciliationBalanced()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTaxPaymentIstd_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var documents = new TaxDocumentService(new EfTaxDocumentStore(connectionString));
            var compliance = new TaxComplianceService(new EfTaxComplianceStore(connectionString));
            var actor = Actor(seed);
            var from = new DateOnly(2026, 12, 1);
            var to = new DateOnly(2026, 12, 31);

            var output = await documents.PostAsync(
                actor,
                OutputCommand(seed, Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a40501")),
                cancellationToken);
            Assert.Equal(TaxDocumentOperationStatus.Success, output.Status);

            // Simulate paying 17.600 JOD VAT Payable to ISTD via a Payment Voucher (JournalType.Payment, no tax fact).
            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods
                    .AsNoTracking()
                    .SingleAsync(p => p.CompanyId == seed.CompanyId, cancellationToken);
                var paymentJournal = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "PV-2026-000001",
                    JournalType = (byte)JournalType.Payment,
                    DocumentDate = new DateOnly(2026, 12, 20),
                    PostingDate = new DateOnly(2026, 12, 20),
                    FiscalYearId = period.FiscalYearId,
                    AccountingPeriodId = period.Id,
                    ReferenceNo = "ISTD-PAY-001",
                    Description = "VAT settlement payment to ISTD",
                    Status = (byte)JournalStatus.Draft,
                    TotalDebit = 17.600m,
                    TotalCredit = 17.600m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc)
                };
                context.JournalEntries.Add(paymentJournal);
                await context.SaveChangesAsync(cancellationToken);

                context.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = seed.CompanyId,
                        JournalEntryId = paymentJournal.Id,
                        LineNo = 1,
                        AccountId = seed.OutputTaxAccountId,
                        Debit = 17.600m,
                        Credit = 0m,
                        Description = "ISTD VAT remittance",
                        CreatedAtUtc = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc)
                    },
                    new JournalEntryLine
                    {
                        CompanyId = seed.CompanyId,
                        JournalEntryId = paymentJournal.Id,
                        LineNo = 2,
                        AccountId = seed.RevenueAccountId,
                        Debit = 0m,
                        Credit = 17.600m,
                        Description = "Cash/Bank settlement offset",
                        CreatedAtUtc = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc)
                    });
                await context.SaveChangesAsync(cancellationToken);

                paymentJournal.Status = (byte)JournalStatus.Posted;
                paymentJournal.PostedByUserId = seed.UserId;
                paymentJournal.PostedAtUtc = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
                await context.SaveChangesAsync(cancellationToken);
            }

            var report = await compliance.GetReconciliationAsync(seed.CompanyId, from, to, cancellationToken);
            Assert.Equal(TaxComplianceOperationStatus.Success, report.Status);
            Assert.True(report.Value!.IsBalanced);
            var outputAccount = Assert.Single(report.Value.Accounts, account => account.AccountId == seed.OutputTaxAccountId);
            Assert.Equal(-17.600m, outputAccount.ExpectedNetDebit);
            Assert.Equal(-17.600m, outputAccount.LedgerNetDebit);
            Assert.Equal(0.000m, outputAccount.Difference);
            Assert.True(outputAccount.IsBalanced);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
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

    private static async Task PostManualJournalAsync(
        JournalService journals,
        SeedState seed,
        long debitAccountId,
        long creditAccountId,
        decimal amount,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var actor = new JournalActor(
            seed.CompanyId,
            seed.UserId,
            new HashSet<string>(
                [
                    PermissionKeys.JournalView,
                    PermissionKeys.JournalCreate,
                    PermissionKeys.JournalEditDraft,
                    PermissionKeys.JournalPost
                ],
                StringComparer.Ordinal),
            Guid.Parse("30bdb2a1-0145-4655-977b-322592ee28f6"),
            new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc));
        var draft = await journals.CreateDraftAsync(
            actor,
            new CreateJournalDraftCommand(
                JournalType.General,
                new DateOnly(2026, 12, 15),
                new DateOnly(2026, 12, 15),
                "ADJ-TAX",
                "Manual adjustment on a tax-control account",
                [
                    new JournalLineCommand(1, debitAccountId, null, amount, 0m, "Manual debit", null),
                    new JournalLineCommand(2, creditAccountId, null, 0m, amount, "Manual credit", null)
                ]),
            cancellationToken);
        Assert.True(draft.Status == JournalOperationStatus.Success, string.Join(" ", draft.Issues.Select(issue => issue.Message)));
        var posted = await journals.PostAsync(actor, draft.Value!.Id, commandId, draft.Value.RowVersion, cancellationToken);
        Assert.True(posted.Status == JournalOperationStatus.Success, string.Join(" ", posted.Issues.Select(issue => issue.Message)));
    }

    private static TaxDocumentActor Actor(SeedState seed) =>
        new(
            seed.CompanyId,
            seed.UserId,
            Guid.Parse("4f3c1a52-8d71-4bd5-9a7e-1d2f30a4ffff"),
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc));

    private static PostTaxDocumentCommand OutputCommand(SeedState seed, Guid commandId) =>
        new(
            commandId,
            TaxFlowDirection.Output,
            TaxAdjustmentKind.Original,
            TaxPricingBasis.Exclusive,
            new DateOnly(2026, 12, 10),
            new DateOnly(2026, 12, 10),
            new DateOnly(2026, 12, 10),
            null,
            seed.ReceivableAccountId,
            seed.CustomerPartyId,
            "INV-1001",
            "Taxable supply",
            [
                new TaxDocumentLineCommand(1, seed.RevenueAccountId, seed.OutputTaxCodeId, 100.000m, "Consulting"),
                new TaxDocumentLineCommand(2, seed.RevenueAccountId, seed.OutputTaxCodeId, 10.000m, "Expenses recharged")
            ]);

    private static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken,
        bool configureTaxControls = true)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "TAXDOC",
            NameEn = "Tax Document Test",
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
            Username = "tax-user",
            DisplayName = "Tax User",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        context.CurrencyMasters.Add(new CurrencyMaster { CompanyId = company.Id, Code = "JOD", Scale = 3, IsActive = true });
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

        var receivable = Account(company.Id, user.Id, "1120", AccountClass.Asset, "D", true, PartyRoleRequirement.CustomerOrBoth, ControlAccountType.AccountsReceivable);
        var payable = Account(company.Id, user.Id, "2100", AccountClass.Liability, "C", true, PartyRoleRequirement.SupplierOrBoth, ControlAccountType.AccountsPayable);
        var revenue = Account(company.Id, user.Id, "4100", AccountClass.Revenue, "C");
        var expense = Account(company.Id, user.Id, "6100", AccountClass.Expense, "D");
        var outputTax = Account(company.Id, user.Id, "2310", AccountClass.Liability, "C");
        var inputTax = Account(company.Id, user.Id, "1460", AccountClass.Asset, "D");
        context.Accounts.AddRange(receivable, payable, revenue, expense, outputTax, inputTax);
        await context.SaveChangesAsync(cancellationToken);

        var customer = Party(company.Id, user.Id, "C-001", PartyType.Customer);
        var supplier = Party(company.Id, user.Id, "S-001", PartyType.Supplier);
        context.Parties.AddRange(customer, supplier);

        var outputCode = TaxCode(company.Id, "OUT-STD", TaxFlowDirection.Output, outputTax.Id);
        var inputCode = TaxCode(company.Id, "IN-STD", TaxFlowDirection.Input, inputTax.Id);
        var unconfiguredCode = TaxCode(company.Id, "OUT-NOACC", TaxFlowDirection.Output, null);
        context.TaxCodes.AddRange(outputCode, inputCode, unconfiguredCode);
        await context.SaveChangesAsync(cancellationToken);

        var outputVersion = RateVersion(company.Id, outputCode.Id, 0m);
        context.TaxRateVersions.AddRange(
            outputVersion,
            RateVersion(company.Id, inputCode.Id, 100m),
            RateVersion(company.Id, unconfiguredCode.Id, 0m));
        await context.SaveChangesAsync(cancellationToken);

        if (configureTaxControls)
        {
            context.TaxRegimeActivations.Add(new TaxRegimeActivationRecord
            {
                CompanyId = company.Id,
                IsActive = true,
                AuthorityReference = "ISTD-SYNTHETIC-2026",
                AuthorityVerifiedOn = new DateOnly(2026, 1, 1),
                ProfessionalReviewReference = "PR-TAX-SYNTHETIC",
                ReviewValidUntil = new DateOnly(2026, 12, 31),
                UpdatedByUserId = user.Id,
                UpdatedAtUtc = DateTime.UtcNow
            });
            context.TaxPeriods.Add(new TaxPeriodRecord
            {
                CompanyId = company.Id,
                StartDate = new DateOnly(2026, 12, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = (byte)TaxPeriodStatus.Open,
                CreatedByUserId = user.Id,
                CreatedAtUtc = DateTime.UtcNow
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            receivable.Id,
            payable.Id,
            revenue.Id,
            expense.Id,
            outputTax.Id,
            inputTax.Id,
            customer.Id,
            supplier.Id,
            outputCode.Id,
            inputCode.Id,
            unconfiguredCode.Id,
            outputVersion.Id);
    }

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

    private static Party Party(long companyId, long userId, string code, PartyType partyType) =>
        new()
        {
            CompanyId = companyId,
            PartyCode = code,
            PartyType = (byte)partyType,
            NameEn = code,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static TaxCodeRecord TaxCode(long companyId, string code, TaxFlowDirection direction, long? taxAccountId) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            Direction = (byte)direction,
            Treatment = (byte)TaxTreatment.Standard,
            SupplyLocation = (byte)TaxSupplyLocation.Domestic,
            TaxAccountId = taxAccountId,
            IsActive = true
        };

    private static TaxRateVersionRecord RateVersion(long companyId, long taxCodeId, decimal recoverable) =>
        new()
        {
            CompanyId = companyId,
            TaxCodeId = taxCodeId,
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            RatePercent = 16.0000m,
            RecoverablePercent = recoverable,
            Status = (byte)TaxRuleVersionStatus.Active,
            Source = "Synthetic tax authority",
            SourceReference = "TEST-ONLY"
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
                "LEDGERFLOW_TEST_CONNECTION is required for tax document integration tests.")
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
        long PayableAccountId,
        long RevenueAccountId,
        long ExpenseAccountId,
        long OutputTaxAccountId,
        long InputTaxAccountId,
        long CustomerPartyId,
        long SupplierPartyId,
        long OutputTaxCodeId,
        long InputTaxCodeId,
        long UnconfiguredTaxCodeId,
        long OutputVersionId);
}
