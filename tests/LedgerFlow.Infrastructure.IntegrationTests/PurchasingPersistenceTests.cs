using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PurchasingPersistenceTests
{
    private const string PreviousMigrationId = "20261215180000_AddTaxComplianceControls";
    private const string PurchasingSourceMigrationId = "20261216090000_AddPurchasingSourcePersistence";

    [Fact]
    public void PurchasingSourceStateIsCompanyScopedConstrainedAndDuplicateSafe()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPurchasing_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long supplierId;
            long secondSupplierId;
            long otherCompanySupplierId;
            long expenseAccountId;
            long taxCodeId;
            long requisitionId;
            long orderId;
            long orderLineId;
            long secondOrderId;
            long secondOrderLineId;
            long receiptId;
            long invoiceId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("PUR-A", "Purchasing Company A");
                var otherCompany = NewCompany("PUR-B", "Purchasing Company B");
                context.Companies.AddRange(company, otherCompany);
                context.SaveChanges();
                companyId = company.Id;

                context.CurrencyMasters.AddRange(NewCurrency(companyId, "JOD", 3), NewCurrency(otherCompany.Id, "JOD", 3));
                var expense = NewAccount(companyId, "5100-SUPPLIES");
                context.Accounts.Add(expense);
                var supplier = NewParty(companyId, "SUP-1");
                var secondSupplier = NewParty(companyId, "SUP-2");
                var otherSupplier = NewParty(otherCompany.Id, "SUP-1");
                context.Parties.AddRange(supplier, secondSupplier, otherSupplier);
                var taxCode = new TaxCodeRecord
                {
                    CompanyId = companyId,
                    Code = "IN-STD",
                    NameEn = "Standard input",
                    Direction = 2,
                    Treatment = 1,
                    SupplyLocation = 1,
                    IsActive = true
                };
                context.TaxCodes.Add(taxCode);
                context.SaveChanges();
                supplierId = supplier.Id;
                secondSupplierId = secondSupplier.Id;
                otherCompanySupplierId = otherSupplier.Id;
                expenseAccountId = expense.Id;
                taxCodeId = taxCode.Id;

                context.SupplierPurchasingProfiles.Add(NewProfile(companyId, supplierId));
                var requisition = new PurchaseRequisitionRecord
                {
                    CompanyId = companyId,
                    RequisitionNo = "PR-0001",
                    RequestDate = new DateOnly(2026, 12, 1),
                    Status = (byte)PurchaseRequisitionStatus.Approved,
                    Description = "Office supplies",
                    RequestedByUserId = 1
                };
                context.PurchaseRequisitions.Add(requisition);
                context.SaveChanges();
                requisitionId = requisition.Id;

                context.PurchaseRequisitionLines.Add(new PurchaseRequisitionLineRecord
                {
                    CompanyId = companyId,
                    PurchaseRequisitionId = requisitionId,
                    LineNo = 1,
                    Description = "Printer toner",
                    AccountId = expenseAccountId,
                    Quantity = 10.0000m,
                    EstimatedUnitPrice = 12.500000m
                });

                var order = NewOrder(companyId, supplierId, "PO-0001", requisitionId);
                var secondOrder = NewOrder(companyId, supplierId, "PO-0002", null);
                context.PurchaseOrders.AddRange(order, secondOrder);
                context.SaveChanges();
                orderId = order.Id;
                secondOrderId = secondOrder.Id;

                var orderLine = NewOrderLine(companyId, orderId, 1, expenseAccountId, taxCodeId);
                var secondOrderLine = NewOrderLine(companyId, secondOrderId, 1, expenseAccountId, taxCodeId);
                context.PurchaseOrderLines.AddRange(orderLine, secondOrderLine);
                context.SaveChanges();
                orderLineId = orderLine.Id;
                secondOrderLineId = secondOrderLine.Id;

                var receipt = new GoodsReceiptRecord
                {
                    CompanyId = companyId,
                    ReceiptNo = "GRN-0001",
                    PurchaseOrderId = orderId,
                    ReceiptDate = new DateOnly(2026, 12, 3),
                    ReceivedByUserId = 1
                };
                context.GoodsReceipts.Add(receipt);
                context.SaveChanges();
                receiptId = receipt.Id;

                context.GoodsReceiptLines.Add(NewReceiptLine(companyId, receiptId, orderId, orderLineId, 6.0000m));

                var invoice = NewDocument(companyId, supplierId, expenseAccountId, "INV-001", "INV001", new string('a', 64));
                invoice.PurchaseOrderId = orderId;
                context.SupplierDocuments.Add(invoice);
                context.SaveChanges();
                invoiceId = invoice.Id;

                context.SupplierDocumentLines.Add(new SupplierDocumentLineRecord
                {
                    CompanyId = companyId,
                    SupplierDocumentId = invoiceId,
                    LineNo = 1,
                    PurchaseOrderLineId = orderLineId,
                    AccountId = expenseAccountId,
                    TaxCodeId = taxCodeId,
                    Quantity = 6.0000m,
                    UnitPrice = 12.500000m,
                    Amount = 75.000m,
                    Description = "Printer toner"
                });
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var profile = context.SupplierPurchasingProfiles.AsNoTracking().Single(item => item.PartyId == supplierId);
                var order = context.PurchaseOrders.AsNoTracking().Single(item => item.Id == orderId);
                var line = context.PurchaseOrderLines.AsNoTracking().Single(item => item.Id == orderLineId);
                var receiptLine = context.GoodsReceiptLines.AsNoTracking().Single(item => item.GoodsReceiptId == receiptId);
                var invoice = context.SupplierDocuments.AsNoTracking().Single(item => item.Id == invoiceId);

                Assert.Equal(30, profile.PaymentTermsNetDays);
                Assert.Equal(5.0000m, profile.OverReceiptPercent);
                Assert.True(profile.IsActive);
                Assert.NotEmpty(profile.RowVersion);
                Assert.Equal((byte)PurchaseMatchingMode.ThreeWay, order.MatchingMode);
                Assert.Equal(requisitionId, order.PurchaseRequisitionId);
                Assert.Equal(10.0000m, line.Quantity);
                Assert.Equal(12.500000m, line.UnitPrice);
                Assert.Equal(6.0000m, receiptLine.Quantity);
                Assert.Equal("INV001", invoice.NormalizedNumber);
                Assert.Equal(new DateOnly(2026, 12, 31), invoice.DueDate);
                Assert.Null(invoice.JournalEntryId);
            }

            AssertDatabaseUpdateRejected(connectionString, NewProfile(companyId, supplierId));
            AssertDatabaseUpdateRejected(connectionString, NewProfile(companyId, otherCompanySupplierId));
            var longTerms = NewProfile(companyId, secondSupplierId);
            longTerms.PaymentTermsNetDays = 366;
            AssertDatabaseUpdateRejected(connectionString, longTerms);

            var noMatching = NewOrder(companyId, supplierId, "PO-0003", null);
            noMatching.MatchingMode = (byte)PurchaseMatchingMode.NotRequired;
            AssertDatabaseUpdateRejected(connectionString, noMatching);
            var expectedBeforeOrder = NewOrder(companyId, supplierId, "PO-0004", null);
            expectedBeforeOrder.ExpectedDate = new DateOnly(2026, 11, 30);
            AssertDatabaseUpdateRejected(connectionString, expectedBeforeOrder);
            AssertDatabaseUpdateRejected(connectionString, NewOrder(companyId, supplierId, "PO-0001", null));

            var zeroQuantity = NewOrderLine(companyId, orderId, 2, expenseAccountId, taxCodeId);
            zeroQuantity.Quantity = 0m;
            AssertDatabaseUpdateRejected(connectionString, zeroQuantity);
            AssertDatabaseUpdateRejected(connectionString, NewOrderLine(companyId, orderId, 1, expenseAccountId, taxCodeId));

            AssertDatabaseUpdateRejected(connectionString, NewReceiptLine(companyId, receiptId, orderId, secondOrderLineId, 1.0000m));
            AssertDatabaseUpdateRejected(connectionString, NewReceiptLine(companyId, receiptId, secondOrderId, secondOrderLineId, 1.0000m));
            AssertDatabaseUpdateRejected(connectionString, NewReceiptLine(companyId, receiptId, orderId, orderLineId, 1.0000m));

            AssertDatabaseUpdateRejected(connectionString, NewDocument(companyId, supplierId, expenseAccountId, "inv 001", "INV001", new string('b', 64)));
            AssertDatabaseUpdateRejected(connectionString, NewDocument(companyId, supplierId, expenseAccountId, "INV-002", "INV002", new string('a', 64)));

            var cashCreditNote = NewDocument(companyId, supplierId, expenseAccountId, "CN-001", "CN001", new string('c', 64));
            cashCreditNote.Kind = (byte)SupplierDocumentKind.CreditNote;
            cashCreditNote.Settlement = (byte)PurchaseSettlementTerms.Cash;
            cashCreditNote.OriginalSupplierDocumentId = invoiceId;
            AssertDatabaseUpdateRejected(connectionString, cashCreditNote);

            var invoiceWithOriginal = NewDocument(companyId, supplierId, expenseAccountId, "INV-003", "INV003", new string('d', 64));
            invoiceWithOriginal.OriginalSupplierDocumentId = invoiceId;
            AssertDatabaseUpdateRejected(connectionString, invoiceWithOriginal);

            var creditNoteWithoutOriginal = NewDocument(companyId, supplierId, expenseAccountId, "CN-002", "CN002", new string('e', 64));
            creditNoteWithoutOriginal.Kind = (byte)SupplierDocumentKind.CreditNote;
            AssertDatabaseUpdateRejected(connectionString, creditNoteWithoutOriginal);

            var postedWithoutJournal = NewDocument(companyId, supplierId, expenseAccountId, "INV-004", "INV004", new string('f', 64));
            postedWithoutJournal.Status = 2;
            AssertDatabaseUpdateRejected(connectionString, postedWithoutJournal);

            var dueBeforeInvoice = NewDocument(companyId, supplierId, expenseAccountId, "INV-005", "INV005", new string('0', 64));
            dueBeforeInvoice.DueDate = new DateOnly(2026, 11, 30);
            AssertDatabaseUpdateRejected(connectionString, dueBeforeInvoice);

            AssertDatabaseUpdateRejected(connectionString, new SupplierDocumentLineRecord
            {
                CompanyId = companyId,
                SupplierDocumentId = invoiceId,
                LineNo = 2,
                PurchaseOrderLineId = orderLineId,
                AccountId = expenseAccountId,
                TaxCodeId = taxCodeId,
                Amount = 10.000m
            });

            AssertDatabaseUpdateRejected(connectionString, new SupplierDocumentLineRecord
            {
                CompanyId = companyId,
                SupplierDocumentId = invoiceId,
                LineNo = 3,
                AccountId = expenseAccountId,
                TaxCodeId = taxCodeId,
                Quantity = 1.0000m,
                Amount = 10.000m
            });

            using (var context = CreateContext(connectionString))
            {
                context.SupplierDocumentLines.Add(new SupplierDocumentLineRecord
                {
                    CompanyId = companyId,
                    SupplierDocumentId = invoiceId,
                    LineNo = 4,
                    AccountId = expenseAccountId,
                    TaxCodeId = taxCodeId,
                    Amount = 12.000m,
                    Description = "Delivery charge without an order line"
                });
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var creditNote = NewDocument(companyId, supplierId, expenseAccountId, "CN-003", "CN003", new string('9', 64));
                creditNote.Kind = (byte)SupplierDocumentKind.CreditNote;
                creditNote.OriginalSupplierDocumentId = invoiceId;
                creditNote.InvoiceDate = new DateOnly(2026, 12, 10);
                creditNote.DueDate = new DateOnly(2026, 12, 10);
                context.SupplierDocuments.Add(creditNote);
                context.SaveChanges();
            }

            Assert.Equal(2, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[SupplierDocument] WHERE [CompanyId] = {companyId};"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[GoodsReceiptLine] WHERE [CompanyId] = {companyId};"));
            Assert.Equal(2, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[SupplierDocumentLine] WHERE [CompanyId] = {companyId};"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void PurchasingMigrationRollbackDropsOnlyPurchasingTablesAndPreservesPriorData()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPurchasingUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long partyId;

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);

                var company = NewCompany("LEGACY-PUR", "Legacy Purchasing Upgrade");
                context.Companies.Add(company);
                context.SaveChanges();

                var party = NewParty(company.Id, "LEGACY-SUP");
                context.Parties.Add(party);
                context.SaveChanges();
                partyId = party.Id;

                context.GetService<IMigrator>().Migrate(PurchasingSourceMigrationId);
            }

            Assert.Equal(PurchasingSourceMigrationId, LatestMigration(connectionString));
            Assert.Equal(10, PurchasingTableCount(connectionString));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Party] WHERE [Id] = {partyId};"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PreviousMigrationId);
            }

            Assert.Equal(PreviousMigrationId, LatestMigration(connectionString));
            Assert.Equal(0, PurchasingTableCount(connectionString));
            Assert.Equal(1, ExecuteScalarInt(connectionString, $"SELECT COUNT(*) FROM [acct].[Party] WHERE [Id] = {partyId};"));
            Assert.Equal(2, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'TaxPeriod', N'TaxRegimeActivation');"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(PurchasingSourceMigrationId);
            }

            Assert.Equal(PurchasingSourceMigrationId, LatestMigration(connectionString));
            Assert.Equal(10, PurchasingTableCount(connectionString));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static int PurchasingTableCount(string connectionString) =>
        ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name IN (N'SupplierPurchasingProfile', N'PurchaseRequisition', N'PurchaseRequisitionLine', N'PurchaseOrder', N'PurchaseOrderLine', N'GoodsReceipt', N'GoodsReceiptLine', N'SupplierDocument', N'SupplierDocumentLine', N'SupplierSettlementAllocation');");

    private static Party NewParty(long companyId, string code) =>
        new()
        {
            CompanyId = companyId,
            PartyCode = code,
            PartyType = 2,
            NameEn = $"Supplier {code}",
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static SupplierPurchasingProfileRecord NewProfile(long companyId, long partyId) =>
        new()
        {
            CompanyId = companyId,
            PartyId = partyId,
            Origin = (byte)SupplierOrigin.Local,
            DefaultCurrencyCode = "JOD",
            PaymentTermsNetDays = 30,
            CreditLimit = 5000.000m,
            DefaultMatchingMode = (byte)PurchaseMatchingMode.ThreeWay,
            OverReceiptPercent = 5.0000m,
            UnderReceiptPercent = 10.0000m,
            PriceVariancePercent = 2.0000m,
            IsActive = true
        };

    private static PurchaseOrderRecord NewOrder(long companyId, long supplierId, string orderNo, long? requisitionId) =>
        new()
        {
            CompanyId = companyId,
            OrderNo = orderNo,
            SupplierPartyId = supplierId,
            PurchaseRequisitionId = requisitionId,
            OrderDate = new DateOnly(2026, 12, 1),
            ExpectedDate = new DateOnly(2026, 12, 5),
            CurrencyCode = "JOD",
            Status = (byte)PurchaseOrderStatus.Issued,
            MatchingMode = (byte)PurchaseMatchingMode.ThreeWay,
            OverReceiptPercent = 5.0000m,
            UnderReceiptPercent = 10.0000m,
            PriceVariancePercent = 2.0000m,
            CreatedByUserId = 1
        };

    private static PurchaseOrderLineRecord NewOrderLine(long companyId, long orderId, int lineNo, long accountId, long taxCodeId) =>
        new()
        {
            CompanyId = companyId,
            PurchaseOrderId = orderId,
            LineNo = lineNo,
            Description = "Printer toner",
            AccountId = accountId,
            TaxCodeId = taxCodeId,
            Quantity = 10.0000m,
            UnitPrice = 12.500000m,
            ReceivedQuantity = 0m,
            InvoicedQuantity = 0m
        };

    private static GoodsReceiptLineRecord NewReceiptLine(long companyId, long receiptId, long orderId, long orderLineId, decimal quantity) =>
        new()
        {
            CompanyId = companyId,
            GoodsReceiptId = receiptId,
            PurchaseOrderId = orderId,
            PurchaseOrderLineId = orderLineId,
            Quantity = quantity
        };

    private static SupplierDocumentRecord NewDocument(long companyId, long supplierId, long settlementAccountId, string number, string normalized, string fingerprint) =>
        new()
        {
            CompanyId = companyId,
            SupplierPartyId = supplierId,
            Kind = (byte)SupplierDocumentKind.Invoice,
            Settlement = (byte)PurchaseSettlementTerms.Credit,
            SupplierInvoiceNumber = number,
            NormalizedNumber = normalized,
            Fingerprint = fingerprint,
            InvoiceDate = new DateOnly(2026, 12, 1),
            DueDate = new DateOnly(2026, 12, 31),
            SettlementAccountId = settlementAccountId,
            CurrencyCode = "JOD",
            PricingBasis = 1,
            GrossAmount = 87.000m,
            Status = 1,
            CreatedByUserId = 1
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

    private static Account NewAccount(long companyId, string code) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = 5,
            NormalBalance = "D",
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for purchasing persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString); connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ExecuteScalarString(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString); connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString); connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """, connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
