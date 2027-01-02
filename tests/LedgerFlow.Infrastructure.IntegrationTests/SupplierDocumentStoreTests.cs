using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Purchasing;
using LedgerFlow.Infrastructure.Taxes;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SupplierDocumentStoreTests
{
    private static readonly DateOnly InvoiceDate = new(2026, 12, 5);
    private static readonly DateOnly PostingDate = new(2026, 12, 10);
    private static readonly byte[] StaleRowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

    [Fact]
    public async Task MatchedSupplierInvoicePostsThroughTheSharedTaxPathAndIsIdempotentAndReversible()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierDocument_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var overInvoiced = await service.CreateDraftAsync(actor, MatchedInvoice(seed, "INV-900", 7.0000m), cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, overInvoiced.Status);
            Assert.Contains(overInvoiced.Issues, issue => issue.Code == SupplierDocumentIssueCodes.MatchFailed);

            var priceVariance = await service.CreateDraftAsync(
                actor,
                MatchedInvoice(seed, "INV-901", 6.0000m, unitPrice: 12.800000m),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, priceVariance.Status);
            Assert.Contains(priceVariance.Issues, issue => issue.Code == SupplierDocumentIssueCodes.MatchFailed);

            var draft = await service.CreateDraftAsync(actor, MatchedInvoice(seed, "INV-001", 6.0000m), cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, draft.Status);
            var invoice = draft.Value!;
            Assert.Equal(SupplierDocumentStatus.Draft, invoice.Status);
            Assert.Equal(87.000m, invoice.GrossAmount);
            Assert.Equal(new DateOnly(2027, 1, 4), invoice.DueDate);

            var duplicate = await service.CreateDraftAsync(actor, MatchedInvoice(seed, "inv 001", 1.0000m), cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Duplicate, duplicate.Status);
            Assert.Equal(SupplierDocumentIssueCodes.DuplicateSupplierInvoice, Assert.Single(duplicate.Issues).Code);

            var postCommand = new PostSupplierDocumentCommand(
                Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0001"),
                PostingDate,
                invoice.RowVersion);
            var posted = await service.PostAsync(actor, invoice.Id, postCommand, cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, posted.Status);
            var outcome = posted.Value!;
            Assert.StartsWith("TX-2026-", outcome.JournalNo, StringComparison.Ordinal);
            Assert.Equal(87.000m, outcome.GrossAmount);

            await using (var context = CreateContext(connectionString))
            {
                var stored = await context.SupplierDocuments.AsNoTracking().SingleAsync(item => item.Id == invoice.Id, cancellationToken);
                Assert.Equal((byte)SupplierDocumentStatus.Posted, stored.Status);
                Assert.Equal(outcome.JournalEntryId, stored.JournalEntryId);

                var lines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == outcome.JournalEntryId).ToArrayAsync(cancellationToken);
                Assert.Equal(3, lines.Length);
                var payable = lines.Single(item => item.AccountId == seed.PayableAccountId);
                Assert.Equal(87.000m, payable.Credit);
                Assert.Equal(seed.SupplierPartyId, payable.PartyId);
                Assert.Equal(75.000m, lines.Single(item => item.AccountId == seed.ExpenseAccountId).Debit);
                Assert.Equal(12.000m, lines.Single(item => item.AccountId == seed.InputTaxAccountId).Debit);

                var lineIds = lines.Select(item => item.Id).ToArray();
                Assert.Equal(1, await context.JournalLineTaxFacts.CountAsync(item => lineIds.Contains(item.JournalEntryLineId), cancellationToken));
                Assert.Equal(6.0000m, (await context.PurchaseOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSupplierDocumentStore.PostedEventType, cancellationToken));
                Assert.Equal(1, await context.CommandExecutions.CountAsync(item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.PostSupplierDocument, cancellationToken));
            }

            var replay = await service.PostAsync(actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(5) }, invoice.Id, postCommand, cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, replay.Status);
            Assert.Equal(outcome.JournalEntryId, replay.Value!.JournalEntryId);

            var secondPost = await service.PostAsync(
                actor,
                invoice.Id,
                postCommand with { CommandId = Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0002") },
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.LifecycleConflict, secondPost.Status);
            Assert.Contains(secondPost.Issues, issue => issue.Code == SupplierDocumentIssueCodes.LifecycleConflict);
            Assert.Equal(1, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));

            var postedInvoice = (await new EfSupplierDocumentStore(connectionString).GetAsync(seed.CompanyId, invoice.Id, cancellationToken))!;
            var creditDraft = await service.CreateDraftAsync(
                actor,
                MatchedInvoice(seed, "CN-001", 2.0000m) with
                {
                    Kind = SupplierDocumentKind.CreditNote,
                    OriginalSupplierDocumentId = invoice.Id,
                    InvoiceDate = new DateOnly(2026, 12, 8)
                },
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, creditDraft.Status);
            var creditNote = creditDraft.Value!;
            var creditPosted = await service.PostAsync(
                actor,
                creditNote.Id,
                new PostSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0003"), PostingDate, creditNote.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, creditPosted.Status);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal(4.0000m, (await context.PurchaseOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                var creditLines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == creditPosted.Value!.JournalEntryId).ToArrayAsync(cancellationToken);
                Assert.Equal(29.000m, creditLines.Single(item => item.AccountId == seed.PayableAccountId).Debit);
            }

            var blockedReversal = await service.ReverseAsync(
                actor,
                invoice.Id,
                new ReverseSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0004"), new DateOnly(2026, 12, 20), "Wrong supplier", postedInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.LifecycleConflict, blockedReversal.Status);
            Assert.Contains(blockedReversal.Issues, issue => issue.Code == SupplierDocumentIssueCodes.AdjustmentsOutstanding);

            var postedCredit = (await new EfSupplierDocumentStore(connectionString).GetAsync(seed.CompanyId, creditNote.Id, cancellationToken))!;
            var creditReversal = await service.ReverseAsync(
                actor,
                creditNote.Id,
                new ReverseSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0005"), new DateOnly(2026, 12, 20), "Credit issued in error", postedCredit.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, creditReversal.Status);
            Assert.StartsWith("RX-", creditReversal.Value!.ReversalJournalNo, StringComparison.Ordinal);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal((byte)SupplierDocumentStatus.Reversed, (await context.SupplierDocuments.AsNoTracking().SingleAsync(item => item.Id == creditNote.Id, cancellationToken)).Status);
                Assert.Equal(6.0000m, (await context.PurchaseOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSupplierDocumentStore.ReversedEventType, cancellationToken));
            }

            var invoiceReversal = await service.ReverseAsync(
                actor,
                invoice.Id,
                new ReverseSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0006"), new DateOnly(2026, 12, 20), "Wrong supplier", postedInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, invoiceReversal.Status);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal(0m, (await context.PurchaseOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                var payableNet = await context.JournalEntryLines
                    .Where(item => item.CompanyId == seed.CompanyId && item.AccountId == seed.PayableAccountId)
                    .SumAsync(item => item.Credit - item.Debit, cancellationToken);
                Assert.Equal(0m, payableNet);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task OversizedCreditNoteIsRejectedAndReversedInvoiceNumberCanBeReused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierCreditCap_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            // Post a 116.000 JOD supplier invoice (100 net + 16% VAT)
            var invoiceDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "INV-CAP-001", PurchaseSettlementTerms.Credit, seed.PayableAccountId),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, invoiceDraft.Status);
            Assert.Equal(116.000m, invoiceDraft.Value!.GrossAmount);

            var postedInvoice = await service.PostAsync(
                actor,
                invoiceDraft.Value.Id,
                new PostSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0301"), PostingDate, invoiceDraft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, postedInvoice.Status);

            // Oversized credit note (5,000 net -> 5,800 gross on a 116 invoice) must be REJECTED
            var oversizedCredit = await service.CreateDraftAsync(
                actor,
                new CreateSupplierDocumentCommand(
                    seed.SupplierPartyId,
                    SupplierDocumentKind.CreditNote,
                    PurchaseSettlementTerms.Credit,
                    "SCN-CAP-OVERSIZED",
                    InvoiceDate,
                    invoiceDraft.Value.Id,
                    null,
                    seed.PayableAccountId,
                    TaxPricingBasis.Exclusive,
                    [new SupplierDocumentLineCommand(1, null, seed.ExpenseAccountId, seed.InputTaxCodeId, null, null, 5000.000m, "Oversized credit")]),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, oversizedCredit.Status);
            Assert.Contains(oversizedCredit.Issues, issue => issue.Code == SupplierDocumentIssueCodes.AmountMismatch);

            // Reverse the original invoice and verify the same document number can be reused (#15)
            var latestInvoice = await service.GetAsync(seed.CompanyId, invoiceDraft.Value.Id, cancellationToken);
            Assert.NotNull(latestInvoice);
            var reversed = await service.ReverseAsync(
                actor,
                latestInvoice.Id,
                new ReverseSupplierDocumentCommand(
                    Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0302"),
                    PostingDate,
                    "Re-entering supplier invoice after correction",
                    latestInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, reversed.Status);

            var reusedDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "INV-CAP-001", PurchaseSettlementTerms.Credit, seed.PayableAccountId),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, reusedDraft.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CashPurchasePostsToCashWithoutPayablePartyAndCreditTermsRequireAProfile()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierCash_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken, createProfile: false);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var creditWithoutTerms = await service.CreateDraftAsync(actor, DirectInvoice(seed, "INV-500", PurchaseSettlementTerms.Credit, seed.PayableAccountId), cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.ValidationFailed, creditWithoutTerms.Status);
            Assert.Equal(SupplierDocumentIssueCodes.PurchasingTermsRequired, Assert.Single(creditWithoutTerms.Issues).Code);

            var cashDraft = await service.CreateDraftAsync(actor, DirectInvoice(seed, "CASH-500", PurchaseSettlementTerms.Cash, seed.CashAccountId), cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, cashDraft.Status);
            var cashDocument = cashDraft.Value!;
            Assert.Equal(InvoiceDate, cashDocument.DueDate);

            var stale = await service.PostAsync(
                actor,
                cashDocument.Id,
                new PostSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0101"), PostingDate, StaleRowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.LifecycleConflict, stale.Status);
            Assert.Equal(0, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));

            var posted = await service.PostAsync(
                actor,
                cashDocument.Id,
                new PostSupplierDocumentCommand(Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0102"), PostingDate, cashDocument.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, posted.Status);

            await using var context = CreateContext(connectionString);
            var cashLine = await context.JournalEntryLines.AsNoTracking().SingleAsync(item => item.JournalEntryId == posted.Value!.JournalEntryId && item.AccountId == seed.CashAccountId, cancellationToken);
            Assert.Equal(116.000m, cashLine.Credit);
            Assert.Null(cashLine.PartyId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DirectTaxDocumentReversalOfSupplierDocumentIsRejectedAndLeavesDocumentIntact()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierTaxBypass_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var draft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "INV-BYPASS-001", PurchaseSettlementTerms.Credit, seed.PayableAccountId),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, draft.Status);
            var invoice = draft.Value!;

            var posted = await service.PostAsync(
                actor,
                invoice.Id,
                new PostSupplierDocumentCommand(
                    Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0201"),
                    PostingDate,
                    invoice.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.Success, posted.Status);
            var journalEntryId = posted.Value!.JournalEntryId;

            var taxStore = new EfTaxDocumentStore(connectionString);
            var directReversal = await taxStore.ReverseAsync(
                new TaxDocumentActor(actor.CompanyId, actor.UserId, actor.CorrelationId, actor.OccurredAtUtc.AddMinutes(1)),
                journalEntryId,
                new ReverseTaxDocumentCommand(
                    Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b0202"),
                    new DateOnly(2026, 12, 15),
                    "Attempted direct tax reversal bypass"),
                cancellationToken);

            Assert.Equal(TaxDocumentOperationStatus.LifecycleConflict, directReversal.Status);
            Assert.Contains(directReversal.Issues, issue => issue.Code == TaxDocumentIssueCodes.OwnedBySupplierDocument);

            await using var context = CreateContext(connectionString);
            var storedDocument = await context.SupplierDocuments
                .AsNoTracking()
                .SingleAsync(item => item.Id == invoice.Id, cancellationToken);
            Assert.Equal((byte)SupplierDocumentStatus.Posted, storedDocument.Status);
            Assert.Equal(journalEntryId, storedDocument.JournalEntryId);

            var storedJournal = await context.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.Id == journalEntryId, cancellationToken);
            Assert.Equal((byte)JournalStatus.Posted, storedJournal.Status);
            Assert.Equal(0, await context.JournalEntries.CountAsync(
                item => item.CompanyId == seed.CompanyId && item.ReversalOfJournalEntryId == journalEntryId,
                cancellationToken));
            Assert.Equal(0, await context.CommandExecutions.CountAsync(
                item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.ReverseTaxDocument,
                cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    internal static SupplierDocumentService Service(string connectionString) =>
        new(
            new EfSupplierDocumentStore(connectionString),
            new WorkflowSupplierDocumentApprovalGate(new WorkflowApprovalGate(new EfWorkflowStore(connectionString))));

    private static async Task<int> TaxJournalCountAsync(string connectionString, long companyId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        return await context.JournalEntries.CountAsync(item => item.CompanyId == companyId && item.JournalType == (byte)JournalType.TaxDocument && item.ReversalOfJournalEntryId == null, cancellationToken);
    }

    internal static PurchasingActor Actor(SeedState seed) =>
        new(
            seed.CompanyId,
            seed.UserId,
            Guid.Parse("7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2bffff"),
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc));

    private static CreateSupplierDocumentCommand MatchedInvoice(SeedState seed, string number, decimal quantity, decimal unitPrice = 12.500000m) =>
        new(
            seed.SupplierPartyId,
            SupplierDocumentKind.Invoice,
            PurchaseSettlementTerms.Credit,
            number,
            InvoiceDate,
            null,
            seed.OrderId,
            seed.PayableAccountId,
            TaxPricingBasis.Exclusive,
            [
                new SupplierDocumentLineCommand(
                    1,
                    seed.OrderLineId,
                    seed.ExpenseAccountId,
                    seed.InputTaxCodeId,
                    quantity,
                    unitPrice,
                    decimal.Round(quantity * unitPrice, 3, MidpointRounding.ToEven),
                    "Printer toner")
            ]);

    internal static CreateSupplierDocumentCommand DirectInvoice(SeedState seed, string number, PurchaseSettlementTerms settlement, long settlementAccountId) =>
        new(
            seed.SupplierPartyId,
            SupplierDocumentKind.Invoice,
            settlement,
            number,
            InvoiceDate,
            null,
            null,
            settlementAccountId,
            TaxPricingBasis.Exclusive,
            [new SupplierDocumentLineCommand(1, null, seed.ExpenseAccountId, seed.InputTaxCodeId, null, null, 100.000m, "Courier service")]);

    internal static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken,
        bool createProfile = true)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "PURDOC",
            NameEn = "Supplier Document Test",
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
            Username = "purchasing-user",
            DisplayName = "Purchasing User",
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

        var payable = Account(company.Id, user.Id, "2100", AccountClass.Liability, "C", true, PartyRoleRequirement.SupplierOrBoth, ControlAccountType.AccountsPayable);
        var expense = Account(company.Id, user.Id, "6100", AccountClass.Expense, "D");
        var inputTax = Account(company.Id, user.Id, "1460", AccountClass.Asset, "D");
        var cash = Account(company.Id, user.Id, "1010", AccountClass.Asset, "D");
        cash.IsCashAccount = true;
        context.Accounts.AddRange(payable, expense, inputTax, cash);
        await context.SaveChangesAsync(cancellationToken);

        var supplier = new Party
        {
            CompanyId = company.Id,
            PartyCode = "S-001",
            PartyType = (byte)PartyType.Supplier,
            NameEn = "Supplier One",
            DefaultPayableAccountId = payable.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Parties.Add(supplier);
        var inputCode = new TaxCodeRecord
        {
            CompanyId = company.Id,
            Code = "IN-STD",
            NameEn = "Standard input",
            Direction = (byte)TaxFlowDirection.Input,
            Treatment = (byte)TaxTreatment.Standard,
            SupplyLocation = (byte)TaxSupplyLocation.Domestic,
            TaxAccountId = inputTax.Id,
            IsActive = true
        };
        context.TaxCodes.Add(inputCode);
        await context.SaveChangesAsync(cancellationToken);

        context.TaxRateVersions.Add(new TaxRateVersionRecord
        {
            CompanyId = company.Id,
            TaxCodeId = inputCode.Id,
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            RatePercent = 16.0000m,
            RecoverablePercent = 100.0000m,
            Status = (byte)TaxRuleVersionStatus.Active,
            Source = "Synthetic tax authority",
            SourceReference = "TEST-ONLY"
        });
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
        if (createProfile)
        {
            context.SupplierPurchasingProfiles.Add(new SupplierPurchasingProfileRecord
            {
                CompanyId = company.Id,
                PartyId = supplier.Id,
                Origin = (byte)SupplierOrigin.Local,
                DefaultCurrencyCode = "JOD",
                PaymentTermsNetDays = 30,
                DefaultMatchingMode = (byte)PurchaseMatchingMode.ThreeWay,
                OverReceiptPercent = 5.0000m,
                UnderReceiptPercent = 10.0000m,
                PriceVariancePercent = 2.0000m,
                IsActive = true
            });
        }

        var order = new PurchaseOrderRecord
        {
            CompanyId = company.Id,
            OrderNo = "PO-0001",
            SupplierPartyId = supplier.Id,
            OrderDate = new DateOnly(2026, 12, 1),
            CurrencyCode = "JOD",
            Status = (byte)PurchaseOrderStatus.PartiallyReceived,
            MatchingMode = (byte)PurchaseMatchingMode.ThreeWay,
            OverReceiptPercent = 5.0000m,
            UnderReceiptPercent = 10.0000m,
            PriceVariancePercent = 2.0000m,
            CreatedByUserId = user.Id
        };
        context.PurchaseOrders.Add(order);
        await context.SaveChangesAsync(cancellationToken);

        var orderLine = new PurchaseOrderLineRecord
        {
            CompanyId = company.Id,
            PurchaseOrderId = order.Id,
            LineNo = 1,
            Description = "Printer toner",
            AccountId = expense.Id,
            TaxCodeId = inputCode.Id,
            Quantity = 10.0000m,
            UnitPrice = 12.500000m,
            ReceivedQuantity = 6.0000m,
            InvoicedQuantity = 0m
        };
        context.PurchaseOrderLines.Add(orderLine);
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            payable.Id,
            expense.Id,
            inputTax.Id,
            cash.Id,
            supplier.Id,
            inputCode.Id,
            order.Id,
            orderLine.Id);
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

    internal static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    internal static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for supplier document integration tests.")
            : value;
    }

    internal static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    internal static void DropDatabase(string masterConnectionString, string databaseName)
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

    internal sealed record SeedState(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long PayableAccountId,
        long ExpenseAccountId,
        long InputTaxAccountId,
        long CashAccountId,
        long SupplierPartyId,
        long InputTaxCodeId,
        long OrderId,
        long OrderLineId);
}
