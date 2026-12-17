using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Sales;
using LedgerFlow.Infrastructure.Vouchers;
using Microsoft.EntityFrameworkCore;
using Seeds = LedgerFlow.Infrastructure.IntegrationTests.CustomerDocumentStoreTests;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class CustomerSettlementStoreTests
{
    private static readonly DateOnly AdvanceDate = new(2026, 12, 3);
    private static readonly DateOnly PostingDate = new(2026, 12, 10);
    private static readonly DateOnly ReceiptDate = new(2026, 12, 12);
    private static readonly DateOnly ReleaseDate = new(2026, 12, 15);
    private static readonly DateOnly AgingDate = new(2026, 12, 20);
    private static readonly byte[] StaleRowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

    [Fact]
    public async Task ReceiptsAdvancesCreditNotesAndSalesReturnsSettleOpenItemsAndAgingReconcilesToTheReceivableLedger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerSettlement_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            var documents = Seeds.Service(connectionString);
            var settlement = new CustomerSettlementService(new EfCustomerSettlementStore(connectionString));
            var vouchers = new EfVoucherDraftStore(connectionString);
            var actor = Seeds.Actor(seed);

            // Customer advance received before invoices are posted (25.000 JOD)
            var advanceVoucher = await PostReceiptAsync(
                vouchers,
                seed,
                actor,
                AdvanceDate,
                "ADV-001",
                25.000m,
                Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000001"),
                cancellationToken);

            var advanceOnlyAging = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(new DateOnly(2026, 12, 4), null), cancellationToken);
            var advanceOnlyRow = Assert.Single(advanceOnlyAging.Rows);
            Assert.Equal(0m, advanceOnlyRow.OpenDocuments.Total);
            Assert.Equal(25.000m, advanceOnlyRow.UnappliedReceipts);
            Assert.Equal(-25.000m, advanceOnlyRow.NetOpenItems);
            Assert.Equal(-25.000m, advanceOnlyRow.LedgerBalance);
            Assert.Equal(0m, advanceOnlyRow.Difference);
            Assert.True(advanceOnlyAging.IsReconciled);

            // Two credit invoices: 100 net + 16% tax = 116.000 gross each -> 232.000 total
            var invoiceA = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "CI-A", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m), 1, cancellationToken);
            var invoiceB = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "CI-B", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m), 2, cancellationToken);

            // Credit note against invoiceA: 25 net + 16% tax = 29.000 gross
            var creditNote = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "CN-A", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 25.000m) with
                {
                    Kind = CustomerDocumentKind.CreditNote,
                    OriginalCustomerDocumentId = invoiceA.Id
                },
                3,
                cancellationToken);

            // Sales return against invoiceB: 25 net + 16% tax = 29.000 gross
            var salesReturn = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "SR-B", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 25.000m) with
                {
                    Kind = CustomerDocumentKind.SalesReturn,
                    OriginalCustomerDocumentId = invoiceB.Id
                },
                4,
                cancellationToken);

            // Cash sale (must NOT be a valid settlement target and must NOT appear in AR aging)
            var cashSale = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "CASH-A", CustomerDocumentSettlement.Cash, seed.CashAccountId, 50.000m), 5, cancellationToken);

            // Receipt voucher for 100.000 JOD
            var receipt = await PostReceiptAsync(
                vouchers,
                seed,
                actor,
                ReceiptDate,
                "RCP-001",
                100.000m,
                Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000002"),
                cancellationToken);

            // As-of aging BEFORE settlement:
            // Open invoices = 232.000, Unapplied receipts (advance 25 + receipt 100) = 125.000,
            // Unapplied credits (CN 29 + SR 29) = 58.000 -> Net = 49.000 == LedgerBalance 49.000
            var before = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(AgingDate, null), cancellationToken);
            var beforeRow = Assert.Single(before.Rows);
            Assert.Equal(232.000m, beforeRow.OpenDocuments.NotDue);
            Assert.Equal(125.000m, beforeRow.UnappliedReceipts);
            Assert.Equal(58.000m, beforeRow.UnappliedCredits);
            Assert.Equal(49.000m, beforeRow.NetOpenItems);
            Assert.Equal(49.000m, beforeRow.LedgerBalance);
            Assert.Equal(0m, beforeRow.Difference);
            Assert.True(before.IsReconciled);

            // Cash sale cannot be settled
            var cashTarget = await settlement.AllocateAsync(actor, Allocation(cashSale.Id, CustomerSettlementSourceKind.ReceiptVoucher, receipt.VoucherId, 10m), cancellationToken);
            Assert.Equal(CustomerSettlementIssueCodes.TargetInvalid, Assert.Single(cashTarget.Issues).Code);

            // Partial receipt allocation: 80.000 of 100.000 to invoiceA (leaves 36.000 on invoiceA, 20.000 on receipt)
            var partialReceiptAllocation = await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, CustomerSettlementSourceKind.ReceiptVoucher, receipt.VoucherId, 80.000m), cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, partialReceiptAllocation.Status);

            var afterPartial = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(AgingDate, seed.CustomerPartyId), cancellationToken);
            var afterPartialRow = Assert.Single(afterPartial.Rows);
            Assert.Equal(152.000m, afterPartialRow.OpenDocuments.Total);
            Assert.Equal(45.000m, afterPartialRow.UnappliedReceipts);
            Assert.Equal(0m, afterPartialRow.Difference);
            Assert.True(afterPartial.IsReconciled);

            // Over-allocation of credit note rejected (invoiceA only has 36.000 open, but credit note is 29.000; try 30.000 > 29.000)
            var overCredit = await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, CustomerSettlementSourceKind.CreditNote, creditNote.Id, 30.000m), cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, overCredit.Status);
            Assert.Contains(overCredit.Issues, issue => issue.Code == CustomerSettlementIssueCodes.AllocationRejected);

            // Allocate full Credit Note (29.000) to invoiceA (leaves 7.000 on invoiceA)
            Assert.Equal(
                CustomerSettlementOperationStatus.Success,
                (await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, CustomerSettlementSourceKind.CreditNote, creditNote.Id, 29.000m), cancellationToken)).Status);

            // Allocate remaining 7.000 from receipt to invoiceA (invoiceA now fully settled; 13.000 left on receipt)
            var remainingReceiptToA = await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, CustomerSettlementSourceKind.ReceiptVoucher, receipt.VoucherId, 7.000m), cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, remainingReceiptToA.Status);

            // Allocate Customer Advance (25.000) to invoiceB (leaves 91.000 on invoiceB)
            var advanceAllocation = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, CustomerSettlementSourceKind.CustomerAdvance, advanceVoucher.VoucherId, 25.000m), cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, advanceAllocation.Status);

            // Allocate Sales Return (29.000) to invoiceB (leaves 62.000 on invoiceB)
            Assert.Equal(
                CustomerSettlementOperationStatus.Success,
                (await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, CustomerSettlementSourceKind.SalesReturn, salesReturn.Id, 29.000m), cancellationToken)).Status);

            // Allocate remaining 13.000 from receipt to invoiceB (leaves 49.000 on invoiceB; receipt exhausted)
            var receiptToB = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, CustomerSettlementSourceKind.ReceiptVoucher, receipt.VoucherId, 13.000m), cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, receiptToB.Status);

            // Exhausted receipt cannot allocate more
            var exhaustedReceipt = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, CustomerSettlementSourceKind.ReceiptVoucher, receipt.VoucherId, 1.000m), cancellationToken);
            Assert.Contains(exhaustedReceipt.Issues, issue => issue.Code == CustomerSettlementIssueCodes.AllocationRejected);

            // Settled aging: only invoiceB open for 49.000, zero unapplied receipts/credits, reconciled
            var settled = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(AgingDate, seed.CustomerPartyId), cancellationToken);
            var settledRow = Assert.Single(settled.Rows);
            var openLine = Assert.Single(settledRow.Documents);
            Assert.Equal(invoiceB.Id, openLine.CustomerDocumentId);
            Assert.Equal(49.000m, openLine.OpenAmount);
            Assert.Equal(0m, settledRow.UnappliedReceipts);
            Assert.Equal(0m, settledRow.UnappliedCredits);
            Assert.Equal(49.000m, settledRow.NetOpenItems);
            Assert.Equal(49.000m, settledRow.LedgerBalance);
            Assert.Equal(0m, settledRow.Difference);
            Assert.True(settled.IsReconciled);

            // Overdue aging buckets (invoiceB due date = 2027-01-04; on 2027-02-10 -> 37 days overdue -> Days31To60)
            var overdue = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(new DateOnly(2027, 2, 10), null), cancellationToken);
            Assert.Equal(49.000m, overdue.OpenDocuments.Days31To60);
            Assert.Equal(0m, overdue.OpenDocuments.NotDue);
            Assert.True(overdue.IsReconciled);

            // Customer document reversal blocked while active allocations exist
            var blockedDocumentReversal = await documents.ReverseAsync(
                actor,
                salesReturn.Id,
                new ReverseCustomerDocumentCommand(Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000011"), AgingDate, "Wrong return", salesReturn.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.LifecycleConflict, blockedDocumentReversal.Status);
            Assert.Contains(blockedDocumentReversal.Issues, issue => issue.Code == CustomerDocumentIssueCodes.AllocationsOutstanding);

            // Receipt Voucher ("R") reversal blocked while active customer allocations exist
            var blockedVoucherReversal = await vouchers.ReverseAsync(
                VoucherType.Receipt,
                seed.CompanyId,
                advanceVoucher.VoucherId,
                seed.UserId,
                Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000012"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(2),
                advanceVoucher.RowVersion,
                AgingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Duplicate advance receipt",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.LifecycleConflict, blockedVoucherReversal.Status);
            Assert.Contains(blockedVoucherReversal.Issues, issue => issue.Code == CustomerSettlementIssueCodes.VoucherCustomerAllocationsOutstanding);

            // Release advance allocation: stale rowversion rejected
            var advanceAlloc = advanceAllocation.Value!;
            var releaseActor = actor with { OccurredAtUtc = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc) };
            var stale = await settlement.ReleaseAsync(
                releaseActor,
                advanceAlloc.Id,
                new ReleaseCustomerSettlementCommand("Reversing duplicate advance", StaleRowVersion),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.ConcurrencyConflict, stale.Status);

            // Valid release on 2026-12-15
            var released = await settlement.ReleaseAsync(
                releaseActor,
                advanceAlloc.Id,
                new ReleaseCustomerSettlementCommand("Reversing duplicate advance", advanceAlloc.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, released.Status);
            var releasedAlloc = released.Value!;
            Assert.Equal(CustomerAllocationStatus.Released, releasedAlloc.Status);
            Assert.Equal(releaseActor.OccurredAtUtc, releasedAlloc.ReleasedAtUtc);

            // Double release rejected with LifecycleConflict
            var again = await settlement.ReleaseAsync(
                releaseActor,
                advanceAlloc.Id,
                new ReleaseCustomerSettlementCommand("Retry release", releasedAlloc.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.LifecycleConflict, again.Status);

            // Historical aging on 2026-12-14 (day BEFORE release): advance still applied -> invoiceB open = 49.000
            var historical = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(new DateOnly(2026, 12, 14), null), cancellationToken);
            var historicalRow = Assert.Single(historical.Rows);
            Assert.Equal(49.000m, historicalRow.Documents.Single(line => line.CustomerDocumentId == invoiceB.Id).OpenAmount);
            Assert.Equal(0m, historicalRow.UnappliedReceipts);
            Assert.Equal(0m, historicalRow.Difference);
            Assert.True(historical.IsReconciled);

            // Aging on 2026-12-20 (AFTER release): invoiceB reopened to 74.000, unapplied receipt = 25.000, net still 49.000
            var reopened = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(AgingDate, null), cancellationToken);
            var reopenedRow = Assert.Single(reopened.Rows);
            Assert.Equal(74.000m, reopenedRow.Documents.Single(line => line.CustomerDocumentId == invoiceB.Id).OpenAmount);
            Assert.Equal(25.000m, reopenedRow.UnappliedReceipts);
            Assert.Equal(49.000m, reopenedRow.NetOpenItems);
            Assert.Equal(49.000m, reopenedRow.LedgerBalance);
            Assert.Equal(0m, reopenedRow.Difference);
            Assert.True(reopened.IsReconciled);

            // Now Receipt Voucher reversal succeeds after release!
            var voucherReversal = await vouchers.ReverseAsync(
                VoucherType.Receipt,
                seed.CompanyId,
                advanceVoucher.VoucherId,
                seed.UserId,
                Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000013"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(3),
                advanceVoucher.RowVersion,
                AgingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Duplicate advance receipt",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.Success, voucherReversal.Status);

            // Aging after voucher reversal: unapplied receipts = 0, ledger balance = 74.000, net = 74.000, reconciled!
            var afterReversal = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(new DateOnly(2026, 12, 31), null), cancellationToken);
            var afterRow = Assert.Single(afterReversal.Rows);
            Assert.Equal(0m, afterRow.UnappliedReceipts);
            Assert.Equal(74.000m, afterRow.LedgerBalance);
            Assert.Equal(74.000m, afterRow.NetOpenItems);
            Assert.Equal(0m, afterRow.Difference);
            Assert.True(afterReversal.IsReconciled);

            // Reversed receipt voucher can no longer be allocated
            var reversedReceipt = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, CustomerSettlementSourceKind.CustomerAdvance, advanceVoucher.VoucherId, 1.000m), cancellationToken);
            Assert.Equal(CustomerSettlementIssueCodes.SourceInvalid, Assert.Single(reversedReceipt.Issues).Code);

            await using var context = Seeds.CreateContext(connectionString);
            Assert.Equal(6, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfCustomerSettlementStore.AllocatedEventType, cancellationToken));
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfCustomerSettlementStore.ReleasedEventType, cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AllocationSupportsIdempotentReplayRejectsCommandIdReuseMismatchAndSupportsMultiCustomerReceiptVoucher()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCustomerSettlementMulti_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            long customerTwoId;
            await using (var context = Seeds.CreateContext(connectionString))
            {
                var customerTwo = new Party
                {
                    CompanyId = seed.CompanyId,
                    PartyCode = "C-002",
                    PartyType = (byte)PartyType.Customer,
                    NameEn = "Customer Two",
                    DefaultReceivableAccountId = seed.ReceivableAccountId,
                    IsActive = true,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Parties.Add(customerTwo);
                await context.SaveChangesAsync(cancellationToken);
                customerTwoId = customerTwo.Id;

                context.CustomerSalesProfiles.Add(new CustomerSalesProfileRecord
                {
                    CompanyId = seed.CompanyId,
                    PartyId = customerTwoId,
                    Origin = (byte)CustomerOrigin.Local,
                    DefaultCurrencyCode = "JOD",
                    PaymentTermsNetDays = 30,
                    CreditPolicy = (byte)CustomerCreditPolicy.Advisory,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                });
                await context.SaveChangesAsync(cancellationToken);
            }

            var documents = Seeds.Service(connectionString);
            var settlement = new CustomerSettlementService(new EfCustomerSettlementStore(connectionString));
            var actor = Seeds.Actor(seed);

            var invoiceOne = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "CI-C1", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m),
                10,
                cancellationToken);
            var invoiceTwo = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "CI-C2", CustomerDocumentSettlement.Credit, seed.ReceivableAccountId, 100.000m) with
                {
                    CustomerPartyId = customerTwoId
                },
                11,
                cancellationToken);

            var vouchers = new EfVoucherDraftStore(connectionString);
            var multiCustomerReceipt = new VoucherDraftMutation(
                VoucherType.Receipt,
                ReceiptDate,
                ReceiptDate,
                seed.CashAccountId,
                seed.CustomerPartyId,
                "Multi-customer batch receipt",
                "RCP-MULTI-001",
                PaymentMethod.BankTransfer,
                "Receipt from Customer One and Customer Two",
                150.000m,
                [
                    new VoucherLineMutation(1, seed.ReceivableAccountId, seed.CustomerPartyId, 100.000m, "Receipt from Customer One", null),
                    new VoucherLineMutation(2, seed.ReceivableAccountId, customerTwoId, 50.000m, "Receipt from Customer Two", null)
                ]);
            var voucherDraft = await vouchers.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                actor.OccurredAtUtc,
                multiCustomerReceipt,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, voucherDraft.Status);
            var receiptPost = await vouchers.PostReceiptAsync(
                seed.CompanyId,
                voucherDraft.Voucher!.Id,
                seed.UserId,
                Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000101"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(1),
                voucherDraft.Voucher.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherPostStoreStatus.Success, receiptPost.Status);
            var receiptVoucherId = receiptPost.Outcome!.VoucherId;

            // Customer One allocation + idempotent replay + CommandId reuse mismatch
            var commandIdOne = Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000201");
            var allocCommandOne = new AllocateCustomerSettlementCommand(
                commandIdOne,
                invoiceOne.Id,
                CustomerSettlementSourceKind.ReceiptVoucher,
                receiptVoucherId,
                100.000m,
                ReceiptDate,
                invoiceOne.RowVersion);

            var first = await settlement.AllocateAsync(actor, allocCommandOne, cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, first.Status);

            var replay = await settlement.AllocateAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(2) },
                allocCommandOne,
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, replay.Status);
            Assert.Equal(first.Value!.Id, replay.Value!.Id);

            var mismatch = await settlement.AllocateAsync(
                actor,
                allocCommandOne with { Amount = 90.000m },
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.CommandConflict, mismatch.Status);
            Assert.Contains(mismatch.Issues, issue => issue.Code == CustomerSettlementIssueCodes.CommandIdReuseMismatch);

            // Stale rowversion conflict on Customer Two
            var staleVersion = await settlement.AllocateAsync(
                actor,
                new AllocateCustomerSettlementCommand(
                    Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000202"),
                    invoiceTwo.Id,
                    CustomerSettlementSourceKind.ReceiptVoucher,
                    receiptVoucherId,
                    50.000m,
                    ReceiptDate,
                    StaleRowVersion),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.ConcurrencyConflict, staleVersion.Status);

            // Valid allocation for Customer Two (independent customer portion of multi-customer receipt voucher)
            var allocTwo = await settlement.AllocateAsync(
                actor,
                new AllocateCustomerSettlementCommand(
                    Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000203"),
                    invoiceTwo.Id,
                    CustomerSettlementSourceKind.ReceiptVoucher,
                    receiptVoucherId,
                    50.000m,
                    ReceiptDate,
                    invoiceTwo.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.Success, allocTwo.Status);

            // Exceeding Customer Two's portion of the multi-customer receipt voucher is rejected
            var overCustomerTwo = await settlement.AllocateAsync(
                actor,
                new AllocateCustomerSettlementCommand(
                    Guid.Parse("9c0d1e2f-3a4b-4c5d-8e6f-7a8b9c000204"),
                    invoiceTwo.Id,
                    CustomerSettlementSourceKind.ReceiptVoucher,
                    receiptVoucherId,
                    1.000m,
                    ReceiptDate),
                cancellationToken);
            Assert.Equal(CustomerSettlementOperationStatus.ValidationFailed, overCustomerTwo.Status);
            Assert.Contains(overCustomerTwo.Issues, issue => issue.Code == CustomerSettlementIssueCodes.AllocationRejected);

            var aging = await settlement.GetAgingAsync(seed.CompanyId, new ReceivablesAgingQuery(AgingDate, null), cancellationToken);
            Assert.True(aging.IsReconciled);
            Assert.Equal(0m, aging.Difference);
            Assert.Equal(0m, aging.UnappliedReceipts);
            Assert.Equal(82.000m, aging.LedgerBalance);
            Assert.Equal(82.000m, aging.NetOpenItems);

            await using var verifyContext = Seeds.CreateContext(connectionString);
            Assert.Equal(2, await verifyContext.CustomerSettlementAllocations.CountAsync(item => item.CompanyId == seed.CompanyId, cancellationToken));
            Assert.Equal(2, await verifyContext.CommandExecutions.CountAsync(
                item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.AllocateCustomerSettlement,
                cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static AllocateCustomerSettlementCommand Allocation(
        long targetDocumentId,
        CustomerSettlementSourceKind kind,
        long sourceId,
        decimal amount) =>
        new(Guid.NewGuid(), targetDocumentId, kind, sourceId, amount, ReceiptDate);

    private static async Task<CustomerDocumentSnapshot> PostDocumentAsync(
        string connectionString,
        CustomerDocumentService service,
        SalesActor actor,
        CreateCustomerDocumentCommand command,
        int sequence,
        CancellationToken cancellationToken)
    {
        var draft = await service.CreateDraftAsync(actor, command, cancellationToken);
        Assert.Equal(CustomerDocumentOperationStatus.Success, draft.Status);
        var document = draft.Value!;
        var posted = await service.PostAsync(
            actor,
            document.Id,
            new PostCustomerDocumentCommand(
                new Guid(sequence, 0x7b1c, 0x4d2e, 0x8f, 0x9a, 0x10, 0x21, 0x32, 0x43, 0x54, 0x65),
                PostingDate,
                document.RowVersion),
            cancellationToken);
        Assert.Equal(CustomerDocumentOperationStatus.Success, posted.Status);

        return (await new EfCustomerDocumentStore(connectionString).GetByIdAsync(actor.CompanyId, document.Id, cancellationToken))!;
    }

    private static async Task<VoucherPostOutcomeSnapshot> PostReceiptAsync(
        EfVoucherDraftStore vouchers,
        Seeds.SeedState seed,
        SalesActor actor,
        DateOnly date,
        string referenceNo,
        decimal amount,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var draftResult = await vouchers.CreateDraftAsync(
            seed.CompanyId,
            seed.UserId,
            Guid.NewGuid(),
            actor.OccurredAtUtc,
            new VoucherDraftMutation(
                VoucherType.Receipt,
                date,
                date,
                seed.CashAccountId,
                seed.CustomerPartyId,
                "Customer One",
                referenceNo,
                PaymentMethod.BankTransfer,
                "Customer receipt",
                amount,
                [new VoucherLineMutation(1, seed.ReceivableAccountId, seed.CustomerPartyId, amount, "Customer receipt", null)]),
            cancellationToken);
        Assert.Equal(VoucherStoreWriteStatus.Success, draftResult.Status);
        var draft = draftResult.Voucher!;

        var postResult = await vouchers.PostReceiptAsync(
            seed.CompanyId,
            draft.Id,
            seed.UserId,
            commandId,
            Guid.NewGuid(),
            actor.OccurredAtUtc.AddMinutes(1),
            draft.RowVersion,
            cancellationToken);
        Assert.Equal(VoucherPostStoreStatus.Success, postResult.Status);
        return postResult.Outcome!;
    }
}
