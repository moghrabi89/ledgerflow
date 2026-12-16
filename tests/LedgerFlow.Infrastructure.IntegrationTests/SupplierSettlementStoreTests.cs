using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Purchasing;
using LedgerFlow.Infrastructure.Vouchers;
using Microsoft.EntityFrameworkCore;
using Seeds = LedgerFlow.Infrastructure.IntegrationTests.SupplierDocumentStoreTests;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SupplierSettlementStoreTests
{
    private static readonly DateOnly PostingDate = new(2026, 12, 10);
    private static readonly DateOnly PaymentDate = new(2026, 12, 12);
    private static readonly DateOnly AgingDate = new(2026, 12, 20);
    private static readonly byte[] StaleRowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

    [Fact]
    public async Task PaymentsAndCreditNotesSettleOpenItemsAndAgingReconcilesToThePayableLedger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierSettlement_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            var documents = Seeds.Service(connectionString);
            var settlement = new SupplierSettlementService(new EfSupplierSettlementStore(connectionString));
            var actor = Seeds.Actor(seed);

            var invoiceA = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "INV-A", PurchaseSettlementTerms.Credit, seed.PayableAccountId), 1, cancellationToken);
            var invoiceB = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "INV-B", PurchaseSettlementTerms.Credit, seed.PayableAccountId), 2, cancellationToken);
            var creditNote = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "CN-A", PurchaseSettlementTerms.Credit, seed.PayableAccountId) with
                {
                    Kind = SupplierDocumentKind.CreditNote,
                    OriginalSupplierDocumentId = invoiceA.Id,
                    Lines = [new SupplierDocumentLineCommand(1, null, seed.ExpenseAccountId, seed.InputTaxCodeId, null, null, 50.000m, "Returned goods")]
                },
                3,
                cancellationToken);
            var cashPurchase = await PostDocumentAsync(connectionString, documents, actor, Seeds.DirectInvoice(seed, "CASH-A", PurchaseSettlementTerms.Cash, seed.CashAccountId), 4, cancellationToken);

            var vouchers = new EfVoucherDraftStore(connectionString);
            var voucherDraft = await vouchers.CreateDraftAsync(seed.CompanyId, seed.UserId, Guid.NewGuid(), actor.OccurredAtUtc, PaymentMutation(seed, 100.000m), cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, voucherDraft.Status);
            var paymentDraft = voucherDraft.Voucher!;
            var voucherPost = await vouchers.PostPaymentAsync(
                seed.CompanyId,
                paymentDraft.Id,
                seed.UserId,
                Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000001"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(1),
                paymentDraft.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherPostStoreStatus.Success, voucherPost.Status);
            var payment = voucherPost.Outcome!;

            var before = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(AgingDate, null), cancellationToken);
            var beforeRow = Assert.Single(before.Rows);
            Assert.Equal(232.000m, beforeRow.OpenDocuments.NotDue);
            Assert.Equal(100.000m, beforeRow.UnappliedPayments);
            Assert.Equal(58.000m, beforeRow.UnappliedCreditNotes);
            Assert.Equal(74.000m, beforeRow.NetOpenItems);
            Assert.Equal(74.000m, beforeRow.LedgerBalance);
            Assert.True(before.IsReconciled);

            var cashTarget = await settlement.AllocateAsync(actor, Allocation(cashPurchase.Id, SupplierSettlementSourceKind.Payment, payment.VoucherId, 10m), cancellationToken);
            Assert.Equal(SupplierSettlementIssueCodes.TargetInvalid, Assert.Single(cashTarget.Issues).Code);

            var paymentAllocation = await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, SupplierSettlementSourceKind.Payment, payment.VoucherId, 100.000m), cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.Success, paymentAllocation.Status);

            var overCredit = await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, SupplierSettlementSourceKind.CreditNote, creditNote.Id, 58.000m), cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.ValidationFailed, overCredit.Status);
            Assert.Contains(overCredit.Issues, issue => issue.Code == SupplierSettlementIssueCodes.AllocationRejected);

            Assert.Equal(SupplierSettlementOperationStatus.Success, (await settlement.AllocateAsync(actor, Allocation(invoiceA.Id, SupplierSettlementSourceKind.CreditNote, creditNote.Id, 16.000m), cancellationToken)).Status);
            Assert.Equal(SupplierSettlementOperationStatus.Success, (await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, SupplierSettlementSourceKind.CreditNote, creditNote.Id, 42.000m), cancellationToken)).Status);

            var exhaustedPayment = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, SupplierSettlementSourceKind.Payment, payment.VoucherId, 1.000m), cancellationToken);
            Assert.Contains(exhaustedPayment.Issues, issue => issue.Code == SupplierSettlementIssueCodes.AllocationRejected);

            var settled = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(AgingDate, seed.SupplierPartyId), cancellationToken);
            var settledRow = Assert.Single(settled.Rows);
            var openLine = Assert.Single(settledRow.Documents);
            Assert.Equal(invoiceB.Id, openLine.SupplierDocumentId);
            Assert.Equal(74.000m, openLine.OpenAmount);
            Assert.Equal(0m, settledRow.UnappliedPayments);
            Assert.Equal(0m, settledRow.UnappliedCreditNotes);
            Assert.True(settled.IsReconciled);

            var overdue = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(new DateOnly(2027, 2, 10), null), cancellationToken);
            Assert.Equal(74.000m, overdue.OpenDocuments.Overdue31To60);
            Assert.Equal(0m, overdue.OpenDocuments.NotDue);

            var blockedDocumentReversal = await documents.ReverseAsync(
                actor,
                invoiceB.Id,
                new ReverseSupplierDocumentCommand(Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000011"), AgingDate, "Wrong supplier", invoiceB.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierDocumentOperationStatus.LifecycleConflict, blockedDocumentReversal.Status);
            Assert.Contains(blockedDocumentReversal.Issues, issue => issue.Code == SupplierDocumentIssueCodes.AllocationsOutstanding);

            var blockedVoucherReversal = await vouchers.ReverseAsync(
                VoucherType.Payment,
                seed.CompanyId,
                payment.VoucherId,
                seed.UserId,
                Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000012"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(2),
                payment.RowVersion,
                AgingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Paid twice",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.LifecycleConflict, blockedVoucherReversal.Status);
            Assert.Contains(blockedVoucherReversal.Issues, issue => issue.Code == VoucherIssueCodes.SupplierAllocationsOutstanding);

            var allocation = paymentAllocation.Value!;
            var stale = await settlement.ReleaseAsync(actor, allocation.Id, new ReleaseSupplierAllocationCommand(new DateOnly(2026, 12, 15), StaleRowVersion), cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.ConcurrencyConflict, stale.Status);

            var released = await settlement.ReleaseAsync(actor, allocation.Id, new ReleaseSupplierAllocationCommand(new DateOnly(2026, 12, 15), allocation.RowVersion), cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.Success, released.Status);
            var releasedAllocation = released.Value!;
            Assert.Equal(SupplierAllocationStatus.Released, releasedAllocation.Status);

            var again = await settlement.ReleaseAsync(actor, allocation.Id, new ReleaseSupplierAllocationCommand(new DateOnly(2026, 12, 15), releasedAllocation.RowVersion), cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.LifecycleConflict, again.Status);

            var historical = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(new DateOnly(2026, 12, 14), null), cancellationToken);
            Assert.DoesNotContain(Assert.Single(historical.Rows).Documents, line => line.SupplierDocumentId == invoiceA.Id);
            Assert.True(historical.IsReconciled);

            var reopened = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(AgingDate, null), cancellationToken);
            var reopenedRow = Assert.Single(reopened.Rows);
            Assert.Equal(100.000m, reopenedRow.Documents.Single(line => line.SupplierDocumentId == invoiceA.Id).OpenAmount);
            Assert.Equal(100.000m, reopenedRow.UnappliedPayments);
            Assert.True(reopened.IsReconciled);

            var voucherReversal = await vouchers.ReverseAsync(
                VoucherType.Payment,
                seed.CompanyId,
                payment.VoucherId,
                seed.UserId,
                Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000013"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(3),
                payment.RowVersion,
                AgingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Paid twice",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.Success, voucherReversal.Status);

            var afterReversal = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(new DateOnly(2026, 12, 31), null), cancellationToken);
            var afterRow = Assert.Single(afterReversal.Rows);
            Assert.Equal(0m, afterRow.UnappliedPayments);
            Assert.Equal(174.000m, afterRow.LedgerBalance);
            Assert.Equal(174.000m, afterRow.NetOpenItems);
            Assert.True(afterReversal.IsReconciled);

            var reversedPayment = await settlement.AllocateAsync(actor, Allocation(invoiceB.Id, SupplierSettlementSourceKind.Payment, payment.VoucherId, 1.000m), cancellationToken);
            Assert.Equal(SupplierSettlementIssueCodes.SourceInvalid, Assert.Single(reversedPayment.Issues).Code);

            await using var context = Seeds.CreateContext(connectionString);
            Assert.Equal(3, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSupplierSettlementStore.AllocatedEventType, cancellationToken));
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSupplierSettlementStore.ReleasedEventType, cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AllocationSupportsIdempotentReplayRejectsCommandIdReuseMismatchAndSupportsMultiSupplierPaymentVoucher()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSupplierSettlementMulti_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            long supplierTwoId;
            await using (var context = Seeds.CreateContext(connectionString))
            {
                var supplierTwo = new Party
                {
                    CompanyId = seed.CompanyId,
                    PartyCode = "S-002",
                    PartyType = (byte)PartyType.Supplier,
                    NameEn = "Supplier Two",
                    DefaultPayableAccountId = seed.PayableAccountId,
                    IsActive = true,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Parties.Add(supplierTwo);
                await context.SaveChangesAsync(cancellationToken);
                supplierTwoId = supplierTwo.Id;

                context.SupplierPurchasingProfiles.Add(new SupplierPurchasingProfileRecord
                {
                    CompanyId = seed.CompanyId,
                    PartyId = supplierTwoId,
                    Origin = (byte)SupplierOrigin.Local,
                    DefaultCurrencyCode = "JOD",
                    PaymentTermsNetDays = 30,
                    DefaultMatchingMode = (byte)PurchaseMatchingMode.ThreeWay,
                    OverReceiptPercent = 5.0000m,
                    UnderReceiptPercent = 10.0000m,
                    PriceVariancePercent = 2.0000m,
                    IsActive = true
                });
                await context.SaveChangesAsync(cancellationToken);
            }

            var documents = Seeds.Service(connectionString);
            var settlement = new SupplierSettlementService(new EfSupplierSettlementStore(connectionString));
            var actor = Seeds.Actor(seed);

            var invoiceOne = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "INV-S1", PurchaseSettlementTerms.Credit, seed.PayableAccountId),
                10,
                cancellationToken);
            var invoiceTwo = await PostDocumentAsync(
                connectionString,
                documents,
                actor,
                Seeds.DirectInvoice(seed, "INV-S2", PurchaseSettlementTerms.Credit, seed.PayableAccountId) with
                {
                    SupplierPartyId = supplierTwoId
                },
                11,
                cancellationToken);

            var vouchers = new EfVoucherDraftStore(connectionString);
            var multiSupplierPayment = new VoucherDraftMutation(
                VoucherType.Payment,
                PaymentDate,
                PaymentDate,
                seed.CashAccountId,
                seed.SupplierPartyId,
                "Multi-supplier batch payment",
                "PAY-MULTI-001",
                PaymentMethod.BankTransfer,
                "Payment to Supplier One and Supplier Two",
                150.000m,
                [
                    new VoucherLineMutation(1, seed.PayableAccountId, seed.SupplierPartyId, 100.000m, "Pay Supplier One", null),
                    new VoucherLineMutation(2, seed.PayableAccountId, supplierTwoId, 50.000m, "Pay Supplier Two", null)
                ]);
            var voucherDraft = await vouchers.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                actor.OccurredAtUtc,
                multiSupplierPayment,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, voucherDraft.Status);
            var paymentPost = await vouchers.PostPaymentAsync(
                seed.CompanyId,
                voucherDraft.Voucher!.Id,
                seed.UserId,
                Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000101"),
                Guid.NewGuid(),
                actor.OccurredAtUtc.AddMinutes(1),
                voucherDraft.Voucher.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherPostStoreStatus.Success, paymentPost.Status);
            var paymentVoucherId = paymentPost.Outcome!.VoucherId;

            var commandIdOne = Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000201");
            var allocCommandOne = new AllocateSupplierSettlementCommand(
                commandIdOne,
                invoiceOne.Id,
                SupplierSettlementSourceKind.Payment,
                paymentVoucherId,
                100.000m,
                PaymentDate,
                invoiceOne.RowVersion);

            var first = await settlement.AllocateAsync(actor, allocCommandOne, cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.Success, first.Status);

            var replay = await settlement.AllocateAsync(
                actor with { OccurredAtUtc = actor.OccurredAtUtc.AddMinutes(2) },
                allocCommandOne,
                cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.Success, replay.Status);
            Assert.Equal(first.Value!.Id, replay.Value!.Id);

            var mismatch = await settlement.AllocateAsync(
                actor,
                allocCommandOne with { Amount = 90.000m },
                cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.CommandConflict, mismatch.Status);
            Assert.Contains(mismatch.Issues, issue => issue.Code == SupplierSettlementIssueCodes.CommandIdReuseMismatch);

            var staleVersion = await settlement.AllocateAsync(
                actor,
                new AllocateSupplierSettlementCommand(
                    Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000202"),
                    invoiceTwo.Id,
                    SupplierSettlementSourceKind.Payment,
                    paymentVoucherId,
                    50.000m,
                    PaymentDate,
                    StaleRowVersion),
                cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.ConcurrencyConflict, staleVersion.Status);

            var allocTwo = await settlement.AllocateAsync(
                actor,
                new AllocateSupplierSettlementCommand(
                    Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000203"),
                    invoiceTwo.Id,
                    SupplierSettlementSourceKind.Payment,
                    paymentVoucherId,
                    50.000m,
                    PaymentDate,
                    invoiceTwo.RowVersion),
                cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.Success, allocTwo.Status);

            var overSupplierTwo = await settlement.AllocateAsync(
                actor,
                new AllocateSupplierSettlementCommand(
                    Guid.Parse("5b0c7a2e-1d3f-4e5a-9b6c-7d8e9f000204"),
                    invoiceTwo.Id,
                    SupplierSettlementSourceKind.Payment,
                    paymentVoucherId,
                    1.000m,
                    PaymentDate),
                cancellationToken);
            Assert.Equal(SupplierSettlementOperationStatus.ValidationFailed, overSupplierTwo.Status);
            Assert.Contains(overSupplierTwo.Issues, issue => issue.Code == SupplierSettlementIssueCodes.AllocationRejected);

            var aging = await settlement.AgingAsync(seed.CompanyId, new PayablesAgingQuery(AgingDate, null), cancellationToken);
            Assert.True(aging.IsReconciled);
            Assert.Equal(0m, aging.UnappliedPayments);
            Assert.Equal(82.000m, aging.LedgerBalance);

            await using var verifyContext = Seeds.CreateContext(connectionString);
            Assert.Equal(2, await verifyContext.SupplierSettlementAllocations.CountAsync(item => item.CompanyId == seed.CompanyId, cancellationToken));
            Assert.Equal(2, await verifyContext.CommandExecutions.CountAsync(
                item => item.CompanyId == seed.CompanyId && item.CommandType == FinancialCommandTypes.AllocateSupplierSettlement,
                cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static AllocateSupplierSettlementCommand Allocation(long documentId, SupplierSettlementSourceKind kind, long sourceId, decimal amount) =>
        new(Guid.NewGuid(), documentId, kind, sourceId, amount, PaymentDate);

    private static async Task<SupplierDocumentSnapshot> PostDocumentAsync(
        string connectionString,
        SupplierDocumentService service,
        PurchasingActor actor,
        CreateSupplierDocumentCommand command,
        int sequence,
        CancellationToken cancellationToken)
    {
        var draft = await service.CreateDraftAsync(actor, command, cancellationToken);
        Assert.Equal(SupplierDocumentOperationStatus.Success, draft.Status);
        var document = draft.Value!;
        var posted = await service.PostAsync(
            actor,
            document.Id,
            new PostSupplierDocumentCommand(new Guid(sequence, 0x7a1b, 0x4c2d, 0x8e, 0x9f, 0x10, 0x21, 0x32, 0x43, 0x54, 0x65), PostingDate, document.RowVersion),
            cancellationToken);
        Assert.Equal(SupplierDocumentOperationStatus.Success, posted.Status);

        return (await new EfSupplierDocumentStore(connectionString).GetAsync(actor.CompanyId, document.Id, cancellationToken))!;
    }

    private static VoucherDraftMutation PaymentMutation(Seeds.SeedState seed, decimal amount) =>
        new(
            VoucherType.Payment,
            PaymentDate,
            PaymentDate,
            seed.CashAccountId,
            seed.SupplierPartyId,
            "Supplier One",
            "PAY-001",
            PaymentMethod.BankTransfer,
            "Supplier payment",
            amount,
            [new VoucherLineMutation(1, seed.PayableAccountId, seed.SupplierPartyId, amount, "Supplier payment", null)]);
}
