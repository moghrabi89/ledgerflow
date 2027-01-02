using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Sales;
using LedgerFlow.Infrastructure.Taxes;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class CustomerDocumentStoreTests
{
    private static readonly DateOnly DocumentDate = new(2026, 12, 5);
    private static readonly DateOnly PostingDate = new(2026, 12, 10);
    private static readonly byte[] StaleRowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

    [Fact]
    public async Task CreditInvoiceAndSalesReturnPostThroughSharedTaxPathUpdateOrderProgressAndReverseCleanly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerDocument_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var overInvoiced = await service.CreateDraftAsync(actor, OrderLinkedInvoice(seed, "SI-900", 11.0000m), cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, overInvoiced.Status);
            Assert.Contains(overInvoiced.Issues, issue => issue.Code == CustomerDocumentIssueCodes.QuantityExceeded);

            var draft = await service.CreateDraftAsync(actor, OrderLinkedInvoice(seed, "SI-001", 6.0000m), cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, draft.Status);
            var invoice = draft.Value!;
            Assert.Equal(CustomerDocumentStatus.Draft, invoice.Status);
            Assert.Equal(87.000m, invoice.GrossAmount);
            Assert.Equal(new DateOnly(2027, 1, 4), invoice.DueDate);

            var duplicate = await service.CreateDraftAsync(actor, OrderLinkedInvoice(seed, "si-001", 1.0000m), cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Duplicate, duplicate.Status);
            Assert.Equal(CustomerDocumentIssueCodes.DuplicateCustomerDocument, Assert.Single(duplicate.Issues).Code);

            var postCommand = new PostCustomerDocumentCommand(
                Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0001"),
                PostingDate,
                invoice.RowVersion);
            var posted = await service.PostAsync(actor, invoice.Id, postCommand, cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, posted.Status);
            var outcome = posted.Value!;
            Assert.StartsWith("TX-2026-", outcome.JournalNo, StringComparison.Ordinal);
            Assert.Equal(87.000m, outcome.GrossAmount);

            await using (var context = CreateContext(connectionString))
            {
                var stored = await context.CustomerDocuments.AsNoTracking().SingleAsync(item => item.Id == invoice.Id, cancellationToken);
                Assert.Equal((byte)CustomerDocumentStatus.Posted, stored.Status);
                Assert.Equal(outcome.JournalEntryId, stored.JournalEntryId);
                Assert.Null(stored.ReversalJournalEntryId);

                var lines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == outcome.JournalEntryId).ToArrayAsync(cancellationToken);
                Assert.Equal(3, lines.Length);
                var receivable = lines.Single(item => item.AccountId == seed.ReceivableAccountId);
                Assert.Equal(87.000m, receivable.Debit);
                Assert.Equal(seed.CustomerPartyId, receivable.PartyId);
                Assert.Equal(75.000m, lines.Single(item => item.AccountId == seed.RevenueAccountId).Credit);
                Assert.Equal(12.000m, lines.Single(item => item.AccountId == seed.OutputTaxAccountId).Credit);

                var lineIds = lines.Select(item => item.Id).ToArray();
                Assert.Equal(1, await context.JournalLineTaxFacts.CountAsync(item => lineIds.Contains(item.JournalEntryLineId), cancellationToken));
                Assert.Equal(6.0000m, (await context.SalesOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                Assert.Equal((byte)SalesOrderStatus.PartiallyInvoiced, (await context.SalesOrders.AsNoTracking().SingleAsync(item => item.Id == seed.OrderId, cancellationToken)).Status);
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfCustomerDocumentStore.PostedEventType, cancellationToken));
                Assert.Equal(1, await context.CommandExecutions.CountAsync(item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.PostCustomerDocument, cancellationToken));
            }

            // Idempotent CommandId replay
            var replay = await service.PostAsync(actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(5) }, invoice.Id, postCommand, cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, replay.Status);
            Assert.Equal(outcome.JournalEntryId, replay.Value!.JournalEntryId);

            // CommandId reuse mismatch
            var mismatch = await service.PostAsync(
                actor,
                invoice.Id,
                postCommand with { PostingDate = new DateOnly(2026, 12, 11) },
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.CommandConflict, mismatch.Status);
            Assert.Contains(mismatch.Issues, issue => issue.Code == TaxDocumentIssueCodes.CommandIdReuseMismatch);

            // Second post with new CommandId rejected as LifecycleConflict
            var secondPost = await service.PostAsync(
                actor,
                invoice.Id,
                postCommand with { CommandId = Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0002") },
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, secondPost.Status);
            Assert.Contains(secondPost.Issues, issue => issue.Code == CustomerDocumentIssueCodes.LifecycleConflict);
            Assert.Equal(1, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));

            // Sales return reducing SalesOrderLine.InvoicedQuantity
            var postedInvoice = (await service.GetByIdAsync(seed.CompanyId, invoice.Id, cancellationToken))!;
            var returnDraft = await service.CreateDraftAsync(
                actor,
                OrderLinkedInvoice(seed, "SR-001", 2.0000m) with
                {
                    Kind = CustomerDocumentKind.SalesReturn,
                    OriginalCustomerDocumentId = invoice.Id,
                    DocumentDate = new DateOnly(2026, 12, 8)
                },
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, returnDraft.Status);
            var salesReturn = returnDraft.Value!;
            var returnPosted = await service.PostAsync(
                actor,
                salesReturn.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0003"), PostingDate, salesReturn.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, returnPosted.Status);

            await using (var context = CreateContext(connectionString))
            {
                Assert.Equal(4.0000m, (await context.SalesOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                var returnLines = await context.JournalEntryLines.AsNoTracking().Where(item => item.JournalEntryId == returnPosted.Value!.JournalEntryId).ToArrayAsync(cancellationToken);
                Assert.Equal(29.000m, returnLines.Single(item => item.AccountId == seed.ReceivableAccountId).Credit);
            }

            // Reversing original invoice while sales return is posted is blocked
            var blockedReversal = await service.ReverseAsync(
                actor,
                invoice.Id,
                new ReverseCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0004"), new DateOnly(2026, 12, 20), "Wrong customer", postedInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, blockedReversal.Status);
            Assert.Contains(blockedReversal.Issues, issue => issue.Code == CustomerDocumentIssueCodes.AdjustmentsOutstanding);

            // Reverse sales return first
            var postedReturn = (await service.GetByIdAsync(seed.CompanyId, salesReturn.Id, cancellationToken))!;
            var returnReversal = await service.ReverseAsync(
                actor,
                salesReturn.Id,
                new ReverseCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0005"), new DateOnly(2026, 12, 20), "Return entered in error", postedReturn.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, returnReversal.Status);
            Assert.StartsWith("RX-", returnReversal.Value!.ReversalJournalNo, StringComparison.Ordinal);

            await using (var context = CreateContext(connectionString))
            {
                var reversedReturn = await context.CustomerDocuments.AsNoTracking().SingleAsync(item => item.Id == salesReturn.Id, cancellationToken);
                Assert.Equal((byte)CustomerDocumentStatus.Reversed, reversedReturn.Status);
                Assert.Equal(returnReversal.Value.ReversalJournalEntryId, reversedReturn.ReversalJournalEntryId);
                Assert.Equal(6.0000m, (await context.SalesOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfCustomerDocumentStore.ReversedEventType, cancellationToken));
            }

            // Now reverse original invoice
            var invoiceReversal = await service.ReverseAsync(
                actor,
                invoice.Id,
                new ReverseCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0006"), new DateOnly(2026, 12, 20), "Wrong customer", postedInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, invoiceReversal.Status);

            await using (var context = CreateContext(connectionString))
            {
                var reversedInvoice = await context.CustomerDocuments.AsNoTracking().SingleAsync(item => item.Id == invoice.Id, cancellationToken);
                Assert.Equal((byte)CustomerDocumentStatus.Reversed, reversedInvoice.Status);
                Assert.Equal(invoiceReversal.Value!.ReversalJournalEntryId, reversedInvoice.ReversalJournalEntryId);
                Assert.Equal(0m, (await context.SalesOrderLines.AsNoTracking().SingleAsync(item => item.Id == seed.OrderLineId, cancellationToken)).InvoicedQuantity);
                Assert.Equal((byte)SalesOrderStatus.Issued, (await context.SalesOrders.AsNoTracking().SingleAsync(item => item.Id == seed.OrderId, cancellationToken)).Status);
                var receivableNet = await context.JournalEntryLines
                    .Where(item => item.CompanyId == seed.CompanyId && item.AccountId == seed.ReceivableAccountId)
                    .SumAsync(item => item.Debit - item.Credit, cancellationToken);
                Assert.Equal(0m, receivableNet);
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
        var databaseName = $"LedgerFlowCustomerCreditCap_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            // Post a 116.000 JOD invoice (100 net + 16% VAT)
            var invoiceDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-CAP-001", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, invoiceDraft.Status);
            Assert.Equal(116.000m, invoiceDraft.Value!.GrossAmount);

            var postedInvoice = await service.PostAsync(
                actor,
                invoiceDraft.Value.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0301"), PostingDate, invoiceDraft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, postedInvoice.Status);

            // Oversized credit note (5,000 net -> 5,800 gross on a 116 invoice) must be REJECTED
            var oversizedCredit = await service.CreateDraftAsync(
                actor,
                new CreateCustomerDocumentCommand(
                    seed.CustomerPartyId,
                    CustomerDocumentKind.CreditNote,
                    CustomerDocumentSettlement.Credit,
                    "CN-CAP-OVERSIZED",
                    DocumentDate,
                    invoiceDraft.Value.Id,
                    null,
                    seed.ReceivableAccountId,
                    TaxPricingBasis.Exclusive,
                    [new CustomerDocumentLineCommand(1, null, seed.RevenueAccountId, seed.OutputTaxCodeId, null, null, 5000.000m, "Oversized credit")]),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, oversizedCredit.Status);
            Assert.Contains(oversizedCredit.Issues, issue => issue.Code == CustomerDocumentIssueCodes.AmountMismatch);

            // Reverse the original invoice and verify the same document number can be reused (#15)
            var latestInvoice = await service.GetByIdAsync(seed.CompanyId, invoiceDraft.Value.Id, cancellationToken);
            Assert.NotNull(latestInvoice);
            var reversed = await service.ReverseAsync(
                actor,
                latestInvoice.Id,
                new ReverseCustomerDocumentCommand(
                    Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0302"),
                    PostingDate,
                    "Re-issuing invoice after correction",
                    latestInvoice.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, reversed.Status);

            var reusedDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-CAP-001", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, reusedDraft.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CashSalePostsToCashWithoutReceivablePartyAndCreditTermsRequireProfile()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerCash_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken, createProfile: false);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var creditWithoutTerms = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-500", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.ValidationFailed, creditWithoutTerms.Status);
            Assert.Equal(CustomerDocumentIssueCodes.SalesTermsRequired, Assert.Single(creditWithoutTerms.Issues).Code);

            var cashDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "CASH-500", CustomerDocumentSettlement.Cash, seed.CashAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, cashDraft.Status);
            var cashDocument = cashDraft.Value!;
            Assert.Equal(DocumentDate, cashDocument.DueDate);

            var stale = await service.PostAsync(
                actor,
                cashDocument.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0101"), PostingDate, StaleRowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, stale.Status);
            Assert.Equal(0, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));

            var posted = await service.PostAsync(
                actor,
                cashDocument.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0102"), PostingDate, cashDocument.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, posted.Status);

            await using var context = CreateContext(connectionString);
            var cashLine = await context.JournalEntryLines
                .AsNoTracking()
                .SingleAsync(item => item.JournalEntryId == posted.Value!.JournalEntryId && item.AccountId == seed.CashAccountId, cancellationToken);
            Assert.Equal(116.000m, cashLine.Debit);
            Assert.Null(cashLine.PartyId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CreditLimitAllowsExactBoundaryAndBlocksOneFilsOverUnderEnforceBlock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerCreditLimit_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            // Limit = 116.000 JOD (exact gross of a 100.000 net + 16% output tax invoice)
            var seed = await SeedAsync(
                connectionString,
                cancellationToken,
                creditLimit: 116.000m,
                creditPolicy: CustomerCreditPolicy.EnforceBlock);
            var service = Service(connectionString);
            var actor = Actor(seed);

            // Exact boundary == 116.000 is allowed
            var exactDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-LIM-001", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, exactDraft.Status);
            Assert.Equal(116.000m, exactDraft.Value!.GrossAmount);

            var exactPosted = await service.PostAsync(
                actor,
                exactDraft.Value.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0201"), PostingDate, exactDraft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, exactPosted.Status);

            // Adding +0.001 JOD gross (projected exposure = 116.001 > 116.000) is blocked!
            var overDraft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-LIM-002", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 0.001m, useZeroTax: true),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, overDraft.Status);
            Assert.Equal(0.001m, overDraft.Value!.GrossAmount);

            var blocked = await service.PostAsync(
                actor,
                overDraft.Value.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0202"), PostingDate, overDraft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, blocked.Status);
            Assert.Contains(blocked.Issues, issue => issue.Code == CustomerDocumentIssueCodes.CreditLimitExceeded);

            await using var context = CreateContext(connectionString);
            var stillDraft = await context.CustomerDocuments.AsNoTracking().SingleAsync(item => item.Id == overDraft.Value.Id, cancellationToken);
            Assert.Equal((byte)CustomerDocumentStatus.Draft, stillDraft.Status);
            Assert.Null(stillDraft.JournalEntryId);
            Assert.Equal(1, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task LockedAndSoftClosedPeriodsFailClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerPeriod_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var draft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-PER-001", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, draft.Status);

            await using (var context = CreateContext(connectionString))
            {
                await context.AccountingPeriods
                    .Where(item => item.Id == seed.PeriodId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, (byte)AccountingPeriodStatus.SoftClosed), cancellationToken);
            }

            var softClosed = await service.PostAsync(
                actor,
                draft.Value!.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0301"), PostingDate, draft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.PeriodLocked, softClosed.Status);
            Assert.Contains(softClosed.Issues, issue => issue.Code == TaxDocumentIssueCodes.PeriodLocked);

            await using (var context = CreateContext(connectionString))
            {
                await context.AccountingPeriods
                    .Where(item => item.Id == seed.PeriodId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, (byte)AccountingPeriodStatus.Locked), cancellationToken);
            }

            var locked = await service.PostAsync(
                actor,
                draft.Value.Id,
                new PostCustomerDocumentCommand(Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0302"), PostingDate, draft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.PeriodLocked, locked.Status);
            Assert.Contains(locked.Issues, issue => issue.Code == TaxDocumentIssueCodes.PeriodLocked);
            Assert.Equal(0, await TaxJournalCountAsync(connectionString, seed.CompanyId, cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DirectTaxDocumentReversalOfCustomerDocumentIsRejectedAndLeavesDocumentIntact()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerTaxBypass_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = Service(connectionString);
            var actor = Actor(seed);

            var draft = await service.CreateDraftAsync(
                actor,
                DirectInvoice(seed, "SI-BYPASS-001", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, draft.Status);
            var invoice = draft.Value!;

            var posted = await service.PostAsync(
                actor,
                invoice.Id,
                new PostCustomerDocumentCommand(
                    Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0401"),
                    PostingDate,
                    invoice.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, posted.Status);
            var journalEntryId = posted.Value!.JournalEntryId;

            var taxStore = new EfTaxDocumentStore(connectionString);
            var directReversal = await taxStore.ReverseAsync(
                new TaxDocumentActor(actor.CompanyId, actor.UserId, actor.CorrelationId, actor.OccurredAtUtc.AddMinutes(1)),
                journalEntryId,
                new ReverseTaxDocumentCommand(
                    Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c0402"),
                    new DateOnly(2026, 12, 15),
                    "Attempted direct tax reversal bypass"),
                cancellationToken);

            Assert.Equal(TaxDocumentOperationStatus.LifecycleConflict, directReversal.Status);
            Assert.Contains(directReversal.Issues, issue => issue.Code == TaxDocumentIssueCodes.OwnedByCustomerDocument);

            await using var context = CreateContext(connectionString);
            var storedDocument = await context.CustomerDocuments
                .AsNoTracking()
                .SingleAsync(item => item.Id == invoice.Id, cancellationToken);
            Assert.Equal((byte)CustomerDocumentStatus.Posted, storedDocument.Status);
            Assert.Equal(journalEntryId, storedDocument.JournalEntryId);
            Assert.Null(storedDocument.ReversalJournalEntryId);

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

    internal static CustomerDocumentService Service(string connectionString) =>
        new(
            new EfCustomerDocumentStore(connectionString),
            new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(new EfWorkflowStore(connectionString))));

    private static async Task<int> TaxJournalCountAsync(string connectionString, long companyId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        return await context.JournalEntries.CountAsync(
            item => item.CompanyId == companyId &&
                item.JournalType == (byte)JournalType.TaxDocument &&
                item.ReversalOfJournalEntryId == null,
            cancellationToken);
    }

    internal static SalesActor Actor(SeedState seed) =>
        new(
            seed.CompanyId,
            seed.UserId,
            Guid.Parse("8b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2cffff"),
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc));

    private static CreateCustomerDocumentCommand OrderLinkedInvoice(
        SeedState seed,
        string number,
        decimal quantity,
        decimal unitPrice = 12.500000m) =>
        new(
            seed.CustomerPartyId,
            CustomerDocumentKind.Invoice,
            CustomerDocumentSettlement.Credit,
            number,
            DocumentDate,
            null,
            seed.OrderId,
            seed.ReceivableAccountId,
            TaxPricingBasis.Exclusive,
            [
                new CustomerDocumentLineCommand(
                    1,
                    seed.OrderLineId,
                    seed.RevenueAccountId,
                    seed.OutputTaxCodeId,
                    quantity,
                    unitPrice,
                    decimal.Round(quantity * unitPrice, 3, MidpointRounding.ToEven),
                    "Software license")
            ]);

    internal static CreateCustomerDocumentCommand DirectInvoice(
        SeedState seed,
        string number,
        CustomerDocumentSettlement settlement,
        long settlementAccountId,
        decimal netAmount,
        bool useZeroTax = false) =>
        new(
            seed.CustomerPartyId,
            CustomerDocumentKind.Invoice,
            settlement,
            number,
            DocumentDate,
            null,
            null,
            settlementAccountId,
            TaxPricingBasis.Exclusive,
            [
                new CustomerDocumentLineCommand(
                    1,
                    null,
                    seed.RevenueAccountId,
                    useZeroTax ? seed.ZeroOutputTaxCodeId : seed.OutputTaxCodeId,
                    null,
                    null,
                    netAmount,
                    "Advisory service")
            ]);

    internal static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken,
        bool createProfile = true,
        decimal? creditLimit = null,
        CustomerCreditPolicy creditPolicy = CustomerCreditPolicy.Advisory)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "SLSDOC",
            NameEn = "Customer Document Test",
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
            Username = "sales-user",
            DisplayName = "Sales User",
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

        var receivable = Account(company.Id, user.Id, "1200", AccountClass.Asset, "D", true, PartyRoleRequirement.CustomerOrBoth, ControlAccountType.AccountsReceivable);
        var revenue = Account(company.Id, user.Id, "4100", AccountClass.Revenue, "C");
        var outputTax = Account(company.Id, user.Id, "2460", AccountClass.Liability, "C");
        var cash = Account(company.Id, user.Id, "1010", AccountClass.Asset, "D");
        cash.IsCashAccount = true;
        context.Accounts.AddRange(receivable, revenue, outputTax, cash);
        await context.SaveChangesAsync(cancellationToken);

        var customer = new Party
        {
            CompanyId = company.Id,
            PartyCode = "C-001",
            PartyType = (byte)PartyType.Customer,
            NameEn = "Customer One",
            DefaultReceivableAccountId = receivable.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Parties.Add(customer);

        var outputCode = new TaxCodeRecord
        {
            CompanyId = company.Id,
            Code = "OUT-STD",
            NameEn = "Standard output",
            Direction = (byte)TaxFlowDirection.Output,
            Treatment = (byte)TaxTreatment.Standard,
            SupplyLocation = (byte)TaxSupplyLocation.Domestic,
            TaxAccountId = outputTax.Id,
            IsActive = true
        };
        var zeroOutputCode = new TaxCodeRecord
        {
            CompanyId = company.Id,
            Code = "OUT-ZERO",
            NameEn = "Zero-rated output",
            Direction = (byte)TaxFlowDirection.Output,
            Treatment = (byte)TaxTreatment.ZeroRated,
            SupplyLocation = (byte)TaxSupplyLocation.Domestic,
            TaxAccountId = null,
            IsActive = true
        };
        context.TaxCodes.AddRange(outputCode, zeroOutputCode);
        await context.SaveChangesAsync(cancellationToken);

        context.TaxRateVersions.AddRange(
            new TaxRateVersionRecord
            {
                CompanyId = company.Id,
                TaxCodeId = outputCode.Id,
                Version = 1,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RatePercent = 16.0000m,
                RecoverablePercent = 0.0000m,
                Status = (byte)TaxRuleVersionStatus.Active,
                Source = "Synthetic tax authority",
                SourceReference = "TEST-ONLY"
            },
            new TaxRateVersionRecord
            {
                CompanyId = company.Id,
                TaxCodeId = zeroOutputCode.Id,
                Version = 1,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                RatePercent = 0.0000m,
                RecoverablePercent = 0.0000m,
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
            context.CustomerSalesProfiles.Add(new CustomerSalesProfileRecord
            {
                CompanyId = company.Id,
                PartyId = customer.Id,
                Origin = (byte)CustomerOrigin.Local,
                DefaultCurrencyCode = "JOD",
                PaymentTermsNetDays = 30,
                CreditLimit = creditLimit,
                CreditPolicy = (byte)creditPolicy,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        var order = new SalesOrder
        {
            CompanyId = company.Id,
            OrderNo = "SO-0001",
            CustomerPartyId = customer.Id,
            OrderDate = new DateOnly(2026, 12, 1),
            CurrencyCode = "JOD",
            Status = (byte)SalesOrderStatus.Issued,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.SalesOrders.Add(order);
        await context.SaveChangesAsync(cancellationToken);

        var orderLine = new SalesOrderLine
        {
            CompanyId = company.Id,
            SalesOrderId = order.Id,
            LineNo = 1,
            Description = "Software license",
            RevenueAccountId = revenue.Id,
            TaxCodeId = outputCode.Id,
            Quantity = 10.0000m,
            UnitPrice = 12.500000m,
            InvoicedQuantity = 0m
        };
        context.SalesOrderLines.Add(orderLine);
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            receivable.Id,
            revenue.Id,
            outputTax.Id,
            cash.Id,
            customer.Id,
            outputCode.Id,
            zeroOutputCode.Id,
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
                "LEDGERFLOW_TEST_CONNECTION is required for customer document integration tests.")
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
        long ReceivableAccountId,
        long RevenueAccountId,
        long OutputTaxAccountId,
        long CashAccountId,
        long CustomerPartyId,
        long OutputTaxCodeId,
        long ZeroOutputTaxCodeId,
        long OrderId,
        long OrderLineId);
}
