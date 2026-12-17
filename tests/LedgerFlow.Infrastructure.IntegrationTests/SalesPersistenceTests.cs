using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class SalesPersistenceTests
{
    private const string PreviousMigrationId = "20261216125454_AddFinancialImmutabilityGuards";
    private const string SalesSourceMigrationId = "20261217072830_AddSalesSourcePersistence";

    [Fact]
    public void SalesSourceStateIsCompanyScopedConstrainedAndDuplicateSafe()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSales_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long customerId;
            long secondCustomerId;
            long otherCompanyCustomerId;
            long revenueAccountId;
            long cashAccountId;
            long taxCodeId;
            long quotationId;
            long orderId;
            long orderLineId;
            long invoiceId;
            long creditNoteId;
            long receiptVoucherId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("SLS-A", "Sales Company A");
                var otherCompany = NewCompany("SLS-B", "Sales Company B");
                context.Companies.AddRange(company, otherCompany);
                context.SaveChanges();
                companyId = company.Id;

                context.CurrencyMasters.AddRange(NewCurrency(companyId, "JOD", 3), NewCurrency(otherCompany.Id, "JOD", 3));
                var revenue = NewAccount(companyId, "4100-SALES", 4, "C");
                var cash = NewAccount(companyId, "1110-CASH", 1, "D");
                context.Accounts.AddRange(revenue, cash);
                var customer = NewParty(companyId, "CUS-1");
                var secondCustomer = NewParty(companyId, "CUS-2");
                var otherCustomer = NewParty(otherCompany.Id, "CUS-1");
                context.Parties.AddRange(customer, secondCustomer, otherCustomer);
                var taxCode = new TaxCodeRecord
                {
                    CompanyId = companyId,
                    Code = "OUT-STD",
                    NameEn = "Standard output",
                    Direction = (byte)TaxFlowDirection.Output,
                    Treatment = (byte)TaxTreatment.Standard,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    IsActive = true
                };
                context.TaxCodes.Add(taxCode);
                context.SaveChanges();
                customerId = customer.Id;
                secondCustomerId = secondCustomer.Id;
                otherCompanyCustomerId = otherCustomer.Id;
                revenueAccountId = revenue.Id;
                cashAccountId = cash.Id;
                taxCodeId = taxCode.Id;

                context.CustomerSalesProfiles.Add(NewProfile(companyId, customerId));

                var quotation = NewQuotation(companyId, customerId, "SQ-0001");
                context.SalesQuotations.Add(quotation);
                context.SaveChanges();
                quotationId = quotation.Id;

                context.SalesQuotationLines.Add(new SalesQuotationLine
                {
                    CompanyId = companyId,
                    SalesQuotationId = quotationId,
                    LineNo = 1,
                    Description = "Consulting retainer",
                    RevenueAccountId = revenueAccountId,
                    TaxCodeId = taxCodeId,
                    Quantity = 10.0000m,
                    UnitPrice = 25.000000m
                });

                var order = NewOrder(companyId, customerId, "SO-0001", quotationId);
                context.SalesOrders.Add(order);
                context.SaveChanges();
                orderId = order.Id;

                var orderLine = NewOrderLine(companyId, orderId, 1, revenueAccountId, taxCodeId);
                context.SalesOrderLines.Add(orderLine);
                context.SaveChanges();
                orderLineId = orderLine.Id;

                var invoice = NewDocument(companyId, customerId, cashAccountId, "SINV-001", "SINV-001", new string('a', 64));
                invoice.SalesOrderId = orderId;
                context.CustomerDocuments.Add(invoice);
                context.SaveChanges();
                invoiceId = invoice.Id;

                context.CustomerDocumentLines.Add(new CustomerDocumentLine
                {
                    CompanyId = companyId,
                    CustomerDocumentId = invoiceId,
                    LineNo = 1,
                    SalesOrderLineId = orderLineId,
                    RevenueAccountId = revenueAccountId,
                    TaxCodeId = taxCodeId,
                    Quantity = 4.0000m,
                    UnitPrice = 25.000000m,
                    Amount = 100.000m,
                    Description = "Milestone 1"
                });

                var creditNote = NewDocument(companyId, customerId, cashAccountId, "SCN-001", "SCN-001", new string('9', 64));
                creditNote.Kind = (byte)CustomerDocumentKind.CreditNote;
                creditNote.OriginalCustomerDocumentId = invoiceId;
                creditNote.DocumentDate = new DateOnly(2026, 12, 10);
                creditNote.DueDate = new DateOnly(2026, 12, 10);
                creditNote.GrossAmount = 20.000m;
                context.CustomerDocuments.Add(creditNote);

                var receiptVoucher = new Voucher
                {
                    CompanyId = companyId,
                    VoucherType = "R",
                    VoucherNo = "RV-2026-000010",
                    VoucherDate = new DateOnly(2026, 12, 11),
                    PostingDate = new DateOnly(2026, 12, 11),
                    CashBankAccountId = cashAccountId,
                    PrimaryPartyId = customerId,
                    PaymentMethod = (byte)PaymentMethod.Cash,
                    Description = "Customer receipt",
                    Amount = 50.000m,
                    Status = (byte)VoucherStatus.Draft,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Vouchers.Add(receiptVoucher);
                context.SaveChanges();
                creditNoteId = creditNote.Id;
                receiptVoucherId = receiptVoucher.Id;

                context.CustomerSettlementAllocations.AddRange(
                    new CustomerSettlementAllocation
                    {
                        CompanyId = companyId,
                        CustomerPartyId = customerId,
                        TargetCustomerDocumentId = invoiceId,
                        SourceKind = (byte)CustomerSettlementSourceKind.ReceiptVoucher,
                        ReceiptVoucherId = receiptVoucherId,
                        Amount = 50.000m,
                        AllocationDate = new DateOnly(2026, 12, 11),
                        Status = (byte)CustomerAllocationStatus.Active,
                        CreatedByUserId = 1
                    },
                    new CustomerSettlementAllocation
                    {
                        CompanyId = companyId,
                        CustomerPartyId = customerId,
                        TargetCustomerDocumentId = invoiceId,
                        SourceKind = (byte)CustomerSettlementSourceKind.CreditNote,
                        SourceCustomerDocumentId = creditNoteId,
                        Amount = 20.000m,
                        AllocationDate = new DateOnly(2026, 12, 12),
                        Status = (byte)CustomerAllocationStatus.Released,
                        CreatedByUserId = 1,
                        ReleasedByUserId = 1,
                        ReleasedAtUtc = DateTime.UtcNow
                    });
                context.SaveChanges();
            }

            Assert.Equal(8, SalesTableCount(connectionString));

            using (var context = CreateContext(connectionString))
            {
                var profile = context.CustomerSalesProfiles.AsNoTracking().Single(item => item.PartyId == customerId);
                var quotation = context.SalesQuotations.AsNoTracking().Single(item => item.Id == quotationId);
                var order = context.SalesOrders.AsNoTracking().Single(item => item.Id == orderId);
                var line = context.SalesOrderLines.AsNoTracking().Single(item => item.Id == orderLineId);
                var invoice = context.CustomerDocuments.AsNoTracking().Single(item => item.Id == invoiceId);

                Assert.Equal(30, profile.PaymentTermsNetDays);
                Assert.Equal((byte)CustomerCreditPolicy.EnforceBlock, profile.CreditPolicy);
                Assert.True(profile.IsActive);
                Assert.NotEmpty(profile.RowVersion);
                Assert.Equal((byte)SalesQuotationStatus.Approved, quotation.Status);
                Assert.Equal(quotationId, order.SalesQuotationId);
                Assert.Equal(10.0000m, line.Quantity);
                Assert.Equal(25.000000m, line.UnitPrice);
                Assert.Equal("SINV-001", invoice.NormalizedNumber);
                Assert.Equal(new DateOnly(2026, 12, 31), invoice.DueDate);
                Assert.Null(invoice.JournalEntryId);
            }

            // Profile constraints & cross-company FK protection
            AssertDatabaseUpdateRejected(connectionString, NewProfile(companyId, customerId));
            AssertDatabaseUpdateRejected(connectionString, NewProfile(companyId, otherCompanyCustomerId));
            var longTerms = NewProfile(companyId, secondCustomerId);
            longTerms.PaymentTermsNetDays = 366;
            AssertDatabaseUpdateRejected(connectionString, longTerms);
            var badPolicy = NewProfile(companyId, secondCustomerId);
            badPolicy.CreditPolicy = 9;
            AssertDatabaseUpdateRejected(connectionString, badPolicy);

            // Quotation constraints
            var expiredBeforeDate = NewQuotation(companyId, customerId, "SQ-0002");
            expiredBeforeDate.ValidUntilDate = new DateOnly(2026, 11, 30);
            AssertDatabaseUpdateRejected(connectionString, expiredBeforeDate);
            AssertDatabaseUpdateRejected(connectionString, NewQuotation(companyId, customerId, "   "));
            AssertDatabaseUpdateRejected(connectionString, NewQuotation(companyId, customerId, "SQ-0001"));

            // Order & order line constraints
            var deliveryBeforeOrder = NewOrder(companyId, customerId, "SO-0002", null);
            deliveryBeforeOrder.RequestedDeliveryDate = new DateOnly(2026, 11, 30);
            AssertDatabaseUpdateRejected(connectionString, deliveryBeforeOrder);
            AssertDatabaseUpdateRejected(connectionString, NewOrder(companyId, customerId, "SO-0001", null));

            var overInvoicedLine = NewOrderLine(companyId, orderId, 2, revenueAccountId, taxCodeId);
            overInvoicedLine.InvoicedQuantity = 11.0000m;
            AssertDatabaseUpdateRejected(connectionString, overInvoicedLine);
            var zeroQtyLine = NewOrderLine(companyId, orderId, 3, revenueAccountId, taxCodeId);
            zeroQtyLine.Quantity = 0m;
            AssertDatabaseUpdateRejected(connectionString, zeroQtyLine);

            // CustomerDocument duplicate controls & CHECK constraints
            AssertDatabaseUpdateRejected(connectionString, NewDocument(companyId, customerId, cashAccountId, "sinv 001", "SINV-001", new string('b', 64)));
            AssertDatabaseUpdateRejected(connectionString, NewDocument(companyId, customerId, cashAccountId, "SINV-002", "SINV-002", new string('a', 64)));

            var cashCreditNote = NewDocument(companyId, customerId, cashAccountId, "SCN-002", "SCN-002", new string('c', 64));
            cashCreditNote.Kind = (byte)CustomerDocumentKind.CreditNote;
            cashCreditNote.Settlement = (byte)CustomerDocumentSettlement.Cash;
            cashCreditNote.OriginalCustomerDocumentId = invoiceId;
            AssertDatabaseUpdateRejected(connectionString, cashCreditNote);

            var cashSalesReturn = NewDocument(companyId, customerId, cashAccountId, "SR-001", "SR-001", new string('d', 64));
            cashSalesReturn.Kind = (byte)CustomerDocumentKind.SalesReturn;
            cashSalesReturn.Settlement = (byte)CustomerDocumentSettlement.Cash;
            cashSalesReturn.OriginalCustomerDocumentId = invoiceId;
            AssertDatabaseUpdateRejected(connectionString, cashSalesReturn);

            var invoiceWithOriginal = NewDocument(companyId, customerId, cashAccountId, "SINV-003", "SINV-003", new string('e', 64));
            invoiceWithOriginal.OriginalCustomerDocumentId = invoiceId;
            AssertDatabaseUpdateRejected(connectionString, invoiceWithOriginal);

            var creditNoteWithoutOriginal = NewDocument(companyId, customerId, cashAccountId, "SCN-003", "SCN-003", new string('f', 64));
            creditNoteWithoutOriginal.Kind = (byte)CustomerDocumentKind.CreditNote;
            AssertDatabaseUpdateRejected(connectionString, creditNoteWithoutOriginal);

            var postedWithoutJournal = NewDocument(companyId, customerId, cashAccountId, "SINV-004", "SINV-004", new string('0', 64));
            postedWithoutJournal.Status = (byte)CustomerDocumentStatus.Posted;
            AssertDatabaseUpdateRejected(connectionString, postedWithoutJournal);

            var dueBeforeDate = NewDocument(companyId, customerId, cashAccountId, "SINV-005", "SINV-005", new string('1', 64));
            dueBeforeDate.DueDate = new DateOnly(2026, 11, 30);
            AssertDatabaseUpdateRejected(connectionString, dueBeforeDate);

            // CustomerDocumentLine OrderMatch CHECK
            AssertDatabaseUpdateRejected(connectionString, new CustomerDocumentLine
            {
                CompanyId = companyId,
                CustomerDocumentId = invoiceId,
                LineNo = 2,
                SalesOrderLineId = orderLineId,
                RevenueAccountId = revenueAccountId,
                TaxCodeId = taxCodeId,
                Amount = 10.000m
            });
            AssertDatabaseUpdateRejected(connectionString, new CustomerDocumentLine
            {
                CompanyId = companyId,
                CustomerDocumentId = invoiceId,
                LineNo = 3,
                RevenueAccountId = revenueAccountId,
                TaxCodeId = taxCodeId,
                Quantity = 1.0000m,
                Amount = 10.000m
            });

            // CustomerSettlementAllocation CHECK constraints
            AssertDatabaseUpdateRejected(connectionString, new CustomerSettlementAllocation
            {
                CompanyId = companyId,
                CustomerPartyId = customerId,
                TargetCustomerDocumentId = invoiceId,
                SourceKind = (byte)CustomerSettlementSourceKind.ReceiptVoucher,
                ReceiptVoucherId = receiptVoucherId,
                SourceCustomerDocumentId = creditNoteId,
                Amount = 10.000m,
                AllocationDate = new DateOnly(2026, 12, 12),
                Status = (byte)CustomerAllocationStatus.Active,
                CreatedByUserId = 1
            });
            AssertDatabaseUpdateRejected(connectionString, new CustomerSettlementAllocation
            {
                CompanyId = companyId,
                CustomerPartyId = customerId,
                TargetCustomerDocumentId = invoiceId,
                SourceKind = (byte)CustomerSettlementSourceKind.CreditNote,
                SourceCustomerDocumentId = invoiceId,
                Amount = 10.000m,
                AllocationDate = new DateOnly(2026, 12, 12),
                Status = (byte)CustomerAllocationStatus.Active,
                CreatedByUserId = 1
            });
            AssertDatabaseUpdateRejected(connectionString, new CustomerSettlementAllocation
            {
                CompanyId = companyId,
                CustomerPartyId = customerId,
                TargetCustomerDocumentId = invoiceId,
                SourceKind = (byte)CustomerSettlementSourceKind.ReceiptVoucher,
                ReceiptVoucherId = receiptVoucherId,
                Amount = 10.000m,
                AllocationDate = new DateOnly(2026, 12, 12),
                Status = (byte)CustomerAllocationStatus.Released,
                CreatedByUserId = 1
            });

            Assert.Equal(2, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[CustomerDocument] WHERE [CompanyId] = {companyId};"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[CustomerDocumentLine] WHERE [CompanyId] = {companyId};"));
            Assert.Equal(2, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[CustomerSettlementAllocation] WHERE [CompanyId] = {companyId};"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void PostedCustomerDocumentAndLinesRejectTamperingAndDeleteWhileAllowingDraftEditsAndGovernedReversal()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSalesImmutability_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var postingDate = new DateOnly(2026, 12, 10);
            var now = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
            long customerDocId;
            long linelessPostedDocId;
            long reversalJournalId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("SLS-IMM", "Sales Immutability Co");
                context.Companies.Add(company);
                context.SaveChanges();

                context.CurrencyMasters.Add(NewCurrency(company.Id, "JOD", 3));
                var revenue = NewAccount(company.Id, "4100-REV", 4, "C");
                var cash = NewAccount(company.Id, "1110-CASH", 1, "D");
                context.Accounts.AddRange(revenue, cash);

                var customer = NewParty(company.Id, "CUS-IMM");
                context.Parties.Add(customer);

                var taxCode = new TaxCodeRecord
                {
                    CompanyId = company.Id,
                    Code = "VAT16",
                    NameEn = "VAT 16%",
                    Direction = (byte)TaxFlowDirection.Output,
                    Treatment = (byte)TaxTreatment.Standard,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    IsActive = true
                };
                context.TaxCodes.Add(taxCode);

                var fiscalYear = new FiscalYear
                {
                    CompanyId = company.Id,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = now
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();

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
                context.SaveChanges();

                var postJournal = NewPostedJournal(company.Id, fiscalYear.Id, period.Id, "SI-2026-000001", postingDate, now);
                var linelessJournal = NewPostedJournal(company.Id, fiscalYear.Id, period.Id, "SI-2026-000002", postingDate, now);
                var revJournal = NewPostedJournal(company.Id, fiscalYear.Id, period.Id, "SI-2026-000003", postingDate, now);
                context.JournalEntries.AddRange(postJournal, linelessJournal, revJournal);
                context.SaveChanges();
                reversalJournalId = revJournal.Id;

                // Draft create, edit, and line edit must succeed.
                var doc = NewDocument(company.Id, customer.Id, cash.Id, "CINV-001", "CINV-001", new string('A', 64));
                doc.DocumentDate = postingDate;
                doc.DueDate = postingDate;
                doc.GrossAmount = 100.000m;

                var linelessDoc = NewDocument(company.Id, customer.Id, cash.Id, "CINV-002", "CINV-002", new string('B', 64));
                linelessDoc.DocumentDate = postingDate;
                linelessDoc.DueDate = postingDate;
                linelessDoc.GrossAmount = 50.000m;
                linelessDoc.Status = (byte)CustomerDocumentStatus.Posted;
                linelessDoc.JournalEntryId = linelessJournal.Id;

                context.CustomerDocuments.AddRange(doc, linelessDoc);
                context.SaveChanges();

                var line = new CustomerDocumentLine
                {
                    CompanyId = company.Id,
                    CustomerDocumentId = doc.Id,
                    LineNo = 1,
                    RevenueAccountId = revenue.Id,
                    TaxCodeId = taxCode.Id,
                    Amount = 90.000m,
                    Description = "Draft line"
                };
                context.CustomerDocumentLines.Add(line);
                context.SaveChanges();

                line.Amount = 100.000m;
                line.Description = "Updated draft line";
                context.SaveChanges();

                doc.Status = (byte)CustomerDocumentStatus.Posted;
                doc.JournalEntryId = postJournal.Id;
                context.SaveChanges();

                customerDocId = doc.Id;
                linelessPostedDocId = linelessDoc.Id;
            }

            // Direct SQL payload edit and tampered reversal must throw 51010; DELETE with lines is blocked by FK (547).
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[CustomerDocument] SET [GrossAmount] = 999.000000 WHERE [Id] = @Id;",
                customerDocId,
                51010);
            AssertSqlError(
                connectionString,
                $"UPDATE [acct].[CustomerDocument] SET [Status] = 3, [ReversalJournalEntryId] = {reversalJournalId}, [GrossAmount] = 999.000000 WHERE [Id] = @Id;",
                customerDocId,
                51010);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[CustomerDocument] WHERE [Id] = @Id;",
                customerDocId,
                547);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[CustomerDocument] WHERE [Id] = @Id;",
                linelessPostedDocId,
                51010);

            // Direct SQL line edit and delete must throw 51011.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[CustomerDocumentLine] SET [Amount] = 999.000000 WHERE [CustomerDocumentId] = @Id;",
                customerDocId,
                51011);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[CustomerDocumentLine] WHERE [CustomerDocumentId] = @Id;",
                customerDocId,
                51011);

            // Governed Posted (2) -> Reversed (3) transition must succeed.
            ExecuteNonQuery(
                connectionString,
                $"UPDATE [acct].[CustomerDocument] SET [Status] = 3, [ReversalJournalEntryId] = {reversalJournalId}, [UpdatedByUserId] = 1, [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [Id] = @Id;",
                customerDocId);

            // Once reversed, reverting back to Posted (2) must throw 51010.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[CustomerDocument] SET [Status] = 2, [ReversalJournalEntryId] = NULL WHERE [Id] = @Id;",
                customerDocId,
                51010);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void SalesMigrationRollbackDropsOnlySalesTablesAndTriggersAndPreservesPriorData()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSalesUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long partyId;

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);

                var company = NewCompany("LEGACY-SLS", "Legacy Sales Upgrade");
                context.Companies.Add(company);
                context.SaveChanges();

                var party = NewParty(company.Id, "LEGACY-CUS");
                context.Parties.Add(party);
                context.SaveChanges();
                partyId = party.Id;

                context.GetService<IMigrator>().Migrate(SalesSourceMigrationId);
            }

            Assert.Equal(SalesSourceMigrationId, LatestMigration(connectionString));
            Assert.Equal(8, SalesTableCount(connectionString));
            Assert.Equal(2, SalesTriggerCount(connectionString));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Party] WHERE [Id] = {partyId};"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);
            }

            Assert.Equal(PreviousMigrationId, LatestMigration(connectionString));
            Assert.Equal(0, SalesTableCount(connectionString));
            Assert.Equal(0, SalesTriggerCount(connectionString));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Party] WHERE [Id] = {partyId};"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name = N'SupplierDocument';"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(SalesSourceMigrationId);
            }

            Assert.Equal(SalesSourceMigrationId, LatestMigration(connectionString));
            Assert.Equal(8, SalesTableCount(connectionString));
            Assert.Equal(2, SalesTriggerCount(connectionString));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static int SalesTableCount(string connectionString) =>
        ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'CustomerSalesProfile', N'SalesQuotation', N'SalesQuotationLine', N'SalesOrder', N'SalesOrderLine', N'CustomerDocument', N'CustomerDocumentLine', N'CustomerSettlementAllocation');");

    private static int SalesTriggerCount(string connectionString) =>
        ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.triggers AS t INNER JOIN sys.objects AS o ON o.object_id = t.parent_id INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id WHERE s.name = N'acct' AND t.name IN (N'TR_CustomerDocument_ImmutablePosted', N'TR_CustomerDocumentLine_ImmutablePosted');");

    private static Party NewParty(long companyId, string code) =>
        new()
        {
            CompanyId = companyId,
            PartyCode = code,
            PartyType = (byte)PartyType.Customer,
            NameEn = $"Customer {code}",
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static CustomerSalesProfileRecord NewProfile(long companyId, long partyId) =>
        new()
        {
            CompanyId = companyId,
            PartyId = partyId,
            Origin = (byte)CustomerOrigin.Local,
            DefaultCurrencyCode = "JOD",
            PaymentTermsNetDays = 30,
            CreditLimit = 10000.000m,
            CreditPolicy = (byte)CustomerCreditPolicy.EnforceBlock,
            IsActive = true
        };

    private static SalesQuotation NewQuotation(long companyId, long customerId, string quotationNo) =>
        new()
        {
            CompanyId = companyId,
            QuotationNo = quotationNo,
            CustomerPartyId = customerId,
            QuotationDate = new DateOnly(2026, 12, 1),
            ValidUntilDate = new DateOnly(2026, 12, 15),
            CurrencyCode = "JOD",
            Status = (byte)SalesQuotationStatus.Approved,
            Description = "Annual consulting proposal",
            CreatedByUserId = 1
        };

    private static SalesOrder NewOrder(long companyId, long customerId, string orderNo, long? quotationId) =>
        new()
        {
            CompanyId = companyId,
            OrderNo = orderNo,
            CustomerPartyId = customerId,
            SalesQuotationId = quotationId,
            OrderDate = new DateOnly(2026, 12, 2),
            RequestedDeliveryDate = new DateOnly(2026, 12, 10),
            CurrencyCode = "JOD",
            Status = (byte)SalesOrderStatus.Issued,
            Description = "Confirmed order",
            CreatedByUserId = 1
        };

    private static SalesOrderLine NewOrderLine(long companyId, long orderId, int lineNo, long revenueAccountId, long taxCodeId) =>
        new()
        {
            CompanyId = companyId,
            SalesOrderId = orderId,
            LineNo = lineNo,
            Description = "Consulting retainer",
            RevenueAccountId = revenueAccountId,
            TaxCodeId = taxCodeId,
            Quantity = 10.0000m,
            UnitPrice = 25.000000m,
            InvoicedQuantity = 0m
        };

    private static CustomerDocument NewDocument(long companyId, long customerId, long settlementAccountId, string number, string normalized, string fingerprint) =>
        new()
        {
            CompanyId = companyId,
            CustomerPartyId = customerId,
            Kind = (byte)CustomerDocumentKind.Invoice,
            Settlement = (byte)CustomerDocumentSettlement.Credit,
            DocumentNumber = number,
            NormalizedNumber = normalized,
            Fingerprint = fingerprint,
            DocumentDate = new DateOnly(2026, 12, 1),
            DueDate = new DateOnly(2026, 12, 31),
            SettlementAccountId = settlementAccountId,
            CurrencyCode = "JOD",
            PricingBasis = (byte)TaxPricingBasis.Exclusive,
            GrossAmount = 116.000m,
            Status = (byte)CustomerDocumentStatus.Draft,
            CreatedByUserId = 1
        };

    private static JournalEntry NewPostedJournal(long companyId, long fiscalYearId, long periodId, string journalNo, DateOnly postingDate, DateTime now) =>
        new()
        {
            CompanyId = companyId,
            JournalNo = journalNo,
            JournalType = (byte)JournalType.TaxDocument,
            DocumentDate = postingDate,
            PostingDate = postingDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            Description = "Sales document journal",
            Status = (byte)JournalStatus.Posted,
            TotalDebit = 100.000m,
            TotalCredit = 100.000m,
            CreatedByUserId = 1,
            CreatedAtUtc = now,
            PostedByUserId = 1,
            PostedAtUtc = now
        };

    private static string LatestMigration(string connectionString) =>
        ExecuteScalarString(connectionString, "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;");

    private static Company NewCompany(string code, string nameEn) =>
        new()
        {
            Code = code,
            NameEn = nameEn,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static CurrencyMaster NewCurrency(long companyId, string code, byte scale) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            Scale = scale,
            IsActive = true
        };

    private static Account NewAccount(long companyId, string code, byte accountClass, string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

    private static void ExecuteNonQuery(string connectionString, string sql, long id)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        command.ExecuteNonQuery();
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for sales persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ExecuteScalarString(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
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
