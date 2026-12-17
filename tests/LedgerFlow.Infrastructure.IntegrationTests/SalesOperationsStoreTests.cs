using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Sales;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.EntityFrameworkCore;
using Seeds = LedgerFlow.Infrastructure.IntegrationTests.CustomerDocumentStoreTests;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SalesOperationsStoreTests
{
    private static readonly DateOnly QuotationDate = new(2026, 12, 2);
    private static readonly DateOnly ValidUntilDate = new(2026, 12, 31);
    private static readonly DateOnly OrderDate = new(2026, 12, 3);
    private static readonly DateOnly PostingDate = new(2026, 12, 10);

    [Fact]
    public async Task ProfileQuotationOrderLifecycleAndInvoicedCancellationGuardsWorkEndToEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSalesOperations_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            var approverId = await AddUserAsync(connectionString, seed.CompanyId, cancellationToken);
            var store = new EfSalesOperationsStore(connectionString);
            var service = new SalesOperationsService(
                store,
                new WorkflowSalesOrderApprovalGate(new WorkflowApprovalGate(new EfWorkflowStore(connectionString))));
            var creator = Seeds.Actor(seed);
            var approver = creator with { UserId = approverId };

            // 1. Customer sales profile update + rowversion concurrency
            var existingProfile = (await service.GetCustomerProfileAsync(seed.CompanyId, seed.CustomerPartyId, cancellationToken))!;
            var profileCommand = new SaveCustomerSalesProfileCommand(
                seed.CustomerPartyId,
                CustomerOrigin.Local,
                "jod",
                45,
                7500.000m,
                CustomerCreditPolicy.EnforceBlock,
                true,
                existingProfile.RowVersion);
            var savedProfile = await service.SaveCustomerProfileAsync(creator, profileCommand, cancellationToken);
            Assert.Equal(SalesOperationStatus.Success, savedProfile.Status);
            var saved = savedProfile.Value!;
            Assert.Equal(45, saved.NetPaymentTermsDays);
            Assert.Equal("JOD", saved.DefaultCurrencyCode);
            Assert.Equal(7500.000m, saved.CreditLimit);
            Assert.Equal(CustomerCreditPolicy.EnforceBlock, saved.CreditPolicy);

            var staleProfile = await service.SaveCustomerProfileAsync(creator, profileCommand, cancellationToken);
            Assert.Equal(SalesOperationStatus.ConcurrencyConflict, staleProfile.Status);

            // 2. Non-revenue account is rejected
            var nonRevenueQuote = await service.CreateQuotationAsync(
                creator,
                new CreateSalesQuotationCommand(
                    "SQ-BAD",
                    seed.CustomerPartyId,
                    QuotationDate,
                    ValidUntilDate,
                    "Wrong account class",
                    [new SalesQuotationLineCommand(1, "Cash line", seed.CashAccountId, seed.OutputTaxCodeId, 1m, 10m)]),
                cancellationToken);
            Assert.Equal(SalesOperationStatus.ValidationFailed, nonRevenueQuote.Status);

            // 3. Quotation create -> duplicate -> submit -> SoD block -> approve -> send
            var quotationCommand = new CreateSalesQuotationCommand(
                "SQ-0001",
                seed.CustomerPartyId,
                QuotationDate,
                ValidUntilDate,
                "Annual enterprise license",
                [new SalesQuotationLineCommand(1, "Enterprise license", seed.RevenueAccountId, seed.OutputTaxCodeId, 10m, 12.5m)]);
            var createdQuotation = await service.CreateQuotationAsync(creator, quotationCommand, cancellationToken);
            Assert.Equal(SalesOperationStatus.Success, createdQuotation.Status);
            var quotation = createdQuotation.Value!;
            Assert.Equal(SalesQuotationStatus.Draft, quotation.Status);
            Assert.Equal(125.000m, quotation.GrossTotal);
            Assert.Null(quotation.ConvertedSalesOrderId);
            Assert.Equal(SalesOperationStatus.Duplicate, (await service.CreateQuotationAsync(creator, quotationCommand, cancellationToken)).Status);

            quotation = (await service.TransitionQuotationAsync(creator, quotation.Id, SalesQuotationAction.Submit, quotation.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesQuotationStatus.Submitted, quotation.Status);

            var selfApproveQuote = await service.TransitionQuotationAsync(creator, quotation.Id, SalesQuotationAction.Approve, quotation.RowVersion, cancellationToken);
            Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfApproveQuote.Issues).Code);

            quotation = (await service.TransitionQuotationAsync(approver, quotation.Id, SalesQuotationAction.Approve, quotation.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesQuotationStatus.Approved, quotation.Status);

            quotation = (await service.TransitionQuotationAsync(creator, quotation.Id, SalesQuotationAction.Send, quotation.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesQuotationStatus.Sent, quotation.Status);

            // 4. Convert Sent quotation to SalesOrder in one transaction
            var orderCommand = new CreateSalesOrderCommand(
                "SO-0101",
                seed.CustomerPartyId,
                quotation.Id,
                OrderDate,
                new DateOnly(2026, 12, 15),
                "Converted from SQ-0001",
                [new SalesOrderLineCommand(1, "Enterprise license", seed.RevenueAccountId, seed.OutputTaxCodeId, 10m, 12.5m)]);
            var createdOrder = await service.CreateOrderAsync(creator, orderCommand, cancellationToken);
            Assert.Equal(SalesOperationStatus.Success, createdOrder.Status);
            var order = createdOrder.Value!;
            Assert.Equal(SalesOrderStatus.Draft, order.Status);
            Assert.Equal(quotation.Id, order.SalesQuotationId);
            Assert.Equal(45, order.NetPaymentTermsDays);
            Assert.Equal(7500.000m, order.CreditLimit);
            Assert.Equal(CustomerCreditPolicy.EnforceBlock, order.CreditPolicy);
            Assert.Equal(125.000m, order.GrossTotal);

            var convertedQuotation = (await service.GetQuotationAsync(seed.CompanyId, quotation.Id, cancellationToken))!;
            Assert.Equal(SalesQuotationStatus.Converted, convertedQuotation.Status);
            Assert.Equal(order.Id, convertedQuotation.ConvertedSalesOrderId);

            // Second conversion of same quotation is blocked; duplicate order no is blocked
            var secondConversion = await service.CreateOrderAsync(creator, orderCommand with { OrderNo = "SO-0102" }, cancellationToken);
            Assert.Equal(SalesOperationStatus.LifecycleConflict, secondConversion.Status);
            Assert.Equal(SalesOperationStatus.Duplicate, (await service.CreateOrderAsync(creator, orderCommand with { SalesQuotationId = null }, cancellationToken)).Status);

            // 5. SalesOrder submit -> SoD block -> premature issue block -> approve -> issue
            order = (await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Submit, order.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesOrderStatus.Submitted, order.Status);

            var selfApproveOrder = await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Approve, order.RowVersion, cancellationToken);
            Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfApproveOrder.Issues).Code);

            var prematureIssue = await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Issue, order.RowVersion, cancellationToken);
            Assert.Equal(SalesOperationStatus.LifecycleConflict, prematureIssue.Status);

            order = (await service.TransitionOrderAsync(approver, order.Id, SalesOrderAction.Approve, order.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesOrderStatus.Approved, order.Status);

            order = (await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Issue, order.RowVersion, cancellationToken)).Value!;
            Assert.Equal(SalesOrderStatus.Issued, order.Status);

            // 6. Cancel without invoiced progress succeeds on an issued order
            var directOrder = (await service.CreateOrderAsync(creator, orderCommand with { OrderNo = "SO-0103", SalesQuotationId = null }, cancellationToken)).Value!;
            directOrder = (await service.TransitionOrderAsync(creator, directOrder.Id, SalesOrderAction.Submit, directOrder.RowVersion, cancellationToken)).Value!;
            directOrder = (await service.TransitionOrderAsync(approver, directOrder.Id, SalesOrderAction.Approve, directOrder.RowVersion, cancellationToken)).Value!;
            directOrder = (await service.TransitionOrderAsync(creator, directOrder.Id, SalesOrderAction.Issue, directOrder.RowVersion, cancellationToken)).Value!;
            var cancelled = await service.TransitionOrderAsync(creator, directOrder.Id, SalesOrderAction.Cancel, directOrder.RowVersion, cancellationToken);
            Assert.Equal(SalesOperationStatus.Success, cancelled.Status);
            Assert.Equal(SalesOrderStatus.Cancelled, cancelled.Value!.Status);

            // 7. Invoicing progress blocks cancellation; Close succeeds instead
            var orderLineId = Assert.Single(order.Lines).Id;
            var documentService = new CustomerDocumentService(
                new EfCustomerDocumentStore(connectionString),
                new WorkflowCustomerDocumentApprovalGate(new WorkflowApprovalGate(new EfWorkflowStore(connectionString))));
            var invoiceDraft = await documentService.CreateDraftAsync(
                creator,
                new CreateCustomerDocumentCommand(
                    seed.CustomerPartyId,
                    CustomerDocumentKind.Invoice,
                    CustomerDocumentSettlement.Credit,
                    "SI-OPS-001",
                    new DateOnly(2026, 12, 5),
                    null,
                    order.Id,
                    seed.ReceivableAccountId,
                    TaxPricingBasis.Exclusive,
                    [
                        new CustomerDocumentLineCommand(
                            1,
                            orderLineId,
                            seed.RevenueAccountId,
                            seed.OutputTaxCodeId,
                            4.0000m,
                            12.500000m,
                            50.000m,
                            "Enterprise license")
                    ]),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, invoiceDraft.Status);
            var postedInvoice = await documentService.PostAsync(
                creator,
                invoiceDraft.Value!.Id,
                new PostCustomerDocumentCommand(Guid.Parse("7d1e2f3a-4b5c-4d6e-8f7a-9b0c1d2e1111"), PostingDate, invoiceDraft.Value.RowVersion),
                cancellationToken);
            Assert.Equal(CustomerDocumentOperationStatus.Success, postedInvoice.Status);

            order = (await service.GetOrderAsync(seed.CompanyId, order.Id, cancellationToken))!;
            Assert.Equal(SalesOrderStatus.PartiallyInvoiced, order.Status);
            Assert.Equal(4.0000m, Assert.Single(order.Lines).InvoicedQuantity);

            var blockedCancel = await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Cancel, order.RowVersion, cancellationToken);
            Assert.Equal(SalesOperationStatus.LifecycleConflict, blockedCancel.Status);

            var closed = await service.TransitionOrderAsync(creator, order.Id, SalesOrderAction.Close, order.RowVersion, cancellationToken);
            Assert.Equal(SalesOperationStatus.Success, closed.Status);
            Assert.Equal(SalesOrderStatus.Closed, closed.Value!.Status);

            // 8. Audit events recorded for every mutation
            await using var context = Seeds.CreateContext(connectionString);
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSalesOperationsStore.CustomerProfileSavedEventType, cancellationToken));
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSalesOperationsStore.QuotationCreatedEventType, cancellationToken));
            Assert.Equal(4, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSalesOperationsStore.QuotationTransitionedEventType, cancellationToken));
            Assert.Equal(2, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSalesOperationsStore.OrderCreatedEventType, cancellationToken));
            Assert.Equal(8, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfSalesOperationsStore.OrderTransitionedEventType, cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<long> AddUserAsync(string connectionString, long companyId, CancellationToken cancellationToken)
    {
        await using var context = Seeds.CreateContext(connectionString);
        var user = new ApplicationUser
        {
            CompanyId = companyId,
            Username = "sales-approver",
            DisplayName = "Sales Approver",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);
        return user.Id;
    }
}
