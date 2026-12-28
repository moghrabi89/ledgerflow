using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class EInvoicingPersistenceTests
{
    private const string PreviousMigrationId = "20261217072830_AddSalesSourcePersistence";
    private const string EInvoicingMigrationId = "20261217125928_AddJordanEInvoicingPersistence";

    [Fact]
    public void EInvoicingMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowEInvMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(EInvoicingMigrationId, applied);
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceCompanyConfiguration';"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoicePartyFiscalProfile';"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceTaxCodeMapping';"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceSubmission';"));
            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.triggers WHERE name = N'TR_EInvoiceSubmission_ImmutableAccepted';"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(EInvoicingMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceCompanyConfiguration';"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoicePartyFiscalProfile';"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceTaxCodeMapping';"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.tables t INNER JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = N'integration' AND t.name = N'EInvoiceSubmission';"));
            Assert.Equal(0, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.triggers WHERE name = N'TR_EInvoiceSubmission_ImmutableAccepted';"));

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(EInvoicingMigrationId, appliedAfterReapply);
            }

            Assert.Equal(1, ExecuteScalarInt(connectionString, "SELECT COUNT(*) FROM sys.triggers WHERE name = N'TR_EInvoiceSubmission_ImmutableAccepted';"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void EInvoicingConstraintsAndAcceptedImmutabilityTriggerAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowEInv_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long customerDocumentId;
            long creditNoteDocumentId;
            long submissionId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "EINV-CO",
                    NameEn = "Jordan E-Invoicing Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                context.CurrencyMasters.Add(new CurrencyMaster
                {
                    CompanyId = companyId,
                    Code = "JOD",
                    Scale = 3,
                    IsActive = true
                });

                var cashAccount = new Account
                {
                    CompanyId = companyId,
                    Code = "1110-CASH",
                    NameEn = "Cash",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.Add(cashAccount);

                var customer = new Party
                {
                    CompanyId = companyId,
                    PartyCode = "CUS-JO-1",
                    PartyType = (byte)PartyType.Customer,
                    NameEn = "Amman Buyer LLC",
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Parties.Add(customer);

                var taxCode = new TaxCodeRecord
                {
                    CompanyId = companyId,
                    Code = "JO-EXEMPT",
                    NameEn = "Jordan Exempt Supply",
                    Direction = (byte)TaxFlowDirection.Output,
                    Treatment = (byte)TaxTreatment.Exempt,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    IsActive = true
                };
                context.TaxCodes.Add(taxCode);
                context.SaveChanges();

                context.EInvoicePartyFiscalProfiles.Add(new EInvoicePartyFiscalProfileRecord
                {
                    CompanyId = companyId,
                    PartyId = customer.Id,
                    BuyerIdentifierScheme = (int)JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber,
                    BuyerIdentifierValue = "99887766",
                    BuyerCity = "Amman",
                    BuyerPostalCode = "11181",
                    BuyerGovernorate = "Amman",
                    BuyerCountryCode = "JO"
                });
                context.EInvoiceTaxCodeMappings.Add(new EInvoiceTaxCodeMappingRecord
                {
                    CompanyId = companyId,
                    TaxCodeId = taxCode.Id,
                    JoFotaraTaxCategory = (int)JoFotaraTaxCategoryCode.Exempt,
                    JoFotaraExemptionReasonCode = "VATEX-JO-01",
                    JoFotaraExemptionReasonText = "Exempt under Jordan GST schedule"
                });
                context.SaveChanges();

                var invoice = NewCustomerDocument(companyId, customer.Id, cashAccount.Id, "INV-JO-001", new string('a', 64), (byte)CustomerDocumentKind.Invoice);
                context.CustomerDocuments.Add(invoice);
                context.SaveChanges();

                var creditNote = NewCustomerDocument(companyId, customer.Id, cashAccount.Id, "CN-JO-001", new string('b', 64), (byte)CustomerDocumentKind.CreditNote);
                creditNote.OriginalCustomerDocumentId = invoice.Id;
                context.CustomerDocuments.Add(creditNote);
                context.SaveChanges();

                customerDocumentId = invoice.Id;
                creditNoteDocumentId = creditNote.Id;
            }

            // 1. CK_EInvoiceCompanyConfiguration_ProductionGate rejects ActivationState=2 without required governance references.
            AssertDatabaseUpdateRejected(
                connectionString,
                new EInvoiceCompanyConfigurationRecord
                {
                    CompanyId = companyId,
                    EnvironmentKey = "production",
                    EndpointUrl = "https://backend.jofotara.gov.jo/core/invoices/",
                    CredentialKey = "jofotara-prod-cred",
                    IsEnabled = true,
                    IsSandboxVerified = true,
                    IstdGuideReference = null,
                    ProfessionalReviewReference = null,
                    ActivationState = (int)EInvoiceActivationState.ProductionActivated,
                    ActivityNumber = "12345678",
                    SellerCity = "Amman",
                    SellerPostalCode = "11118",
                    SellerGovernorate = "Amman",
                    SellerCountryCode = "JO",
                    JoFotaraTaxpayerRegime = (int)JoFotaraTaxpayerRegime.GeneralSalesTax,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // Valid production configuration succeeds.
            using (var context = CreateContext(connectionString))
            {
                context.EInvoiceCompanyConfigurations.Add(new EInvoiceCompanyConfigurationRecord
                {
                    CompanyId = companyId,
                    EnvironmentKey = "production",
                    EndpointUrl = "https://backend.jofotara.gov.jo/core/invoices/",
                    CredentialKey = "jofotara-prod-cred",
                    IsEnabled = true,
                    IsSandboxVerified = true,
                    IstdGuideReference = "ISTD-GUIDE-2026-V1",
                    IstdGuideVerifiedOnUtc = DateTimeOffset.UtcNow,
                    ProfessionalReviewReference = "JO-TAX-REVIEW-2026-01",
                    ProfessionalReviewValidUntilUtc = DateTimeOffset.UtcNow.AddYears(1),
                    ActivationState = (int)EInvoiceActivationState.ProductionActivated,
                    ActivityNumber = "12345678",
                    SellerCity = "Amman",
                    SellerPostalCode = "11118",
                    SellerGovernorate = "Amman",
                    SellerCountryCode = "JO",
                    JoFotaraTaxpayerRegime = (int)JoFotaraTaxpayerRegime.GeneralSalesTax,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });
                context.SaveChanges();
            }

            // 2. CK_EInvoiceSubmission_VerifiedAccepted rejects Status=2 without QrCode / SignedXmlSha256Hex / AcceptedAtUtc.
            AssertDatabaseUpdateRejected(
                connectionString,
                new EInvoiceSubmissionRecord
                {
                    CompanyId = companyId,
                    CustomerDocumentId = customerDocumentId,
                    InvoiceUuid = Guid.NewGuid(),
                    DocumentTypeCode = (int)JoFotaraDocumentTypeCode.Invoice,
                    SubtypeCode = "012",
                    Status = (int)EInvoiceSubmissionStatus.Accepted,
                    PayloadSha256Hex = new string('c', 64),
                    QrCode = null,
                    SignedXmlSha256Hex = null,
                    AcceptedAtUtc = null,
                    AttemptCount = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 3. CK_EInvoiceSubmission_CreditNoteRequirements rejects DocumentTypeCode=381 without OriginalInvoiceUuid / CreditNoteReason.
            AssertDatabaseUpdateRejected(
                connectionString,
                new EInvoiceSubmissionRecord
                {
                    CompanyId = companyId,
                    CustomerDocumentId = creditNoteDocumentId,
                    InvoiceUuid = Guid.NewGuid(),
                    DocumentTypeCode = (int)JoFotaraDocumentTypeCode.CreditNote,
                    SubtypeCode = "012",
                    Status = (int)EInvoiceSubmissionStatus.Pending,
                    PayloadSha256Hex = new string('d', 64),
                    OriginalInvoiceUuid = null,
                    CreditNoteReason = null,
                    AttemptCount = 0,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 4. Insert Pending (Status=1) and transition Pending -> Accepted (Status=2) succeeds.
            using (var context = CreateContext(connectionString))
            {
                var submission = new EInvoiceSubmissionRecord
                {
                    CompanyId = companyId,
                    CustomerDocumentId = customerDocumentId,
                    InvoiceUuid = Guid.NewGuid(),
                    DocumentTypeCode = (int)JoFotaraDocumentTypeCode.Invoice,
                    SubtypeCode = "012",
                    Status = (int)EInvoiceSubmissionStatus.Pending,
                    PayloadSha256Hex = new string('e', 64),
                    AttemptCount = 0,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };
                context.EInvoiceSubmissions.Add(submission);
                context.SaveChanges();
                submissionId = submission.Id;
            }

            using (var context = CreateContext(connectionString))
            {
                var submission = context.EInvoiceSubmissions.Single(x => x.Id == submissionId);
                submission.Status = (int)EInvoiceSubmissionStatus.Accepted;
                submission.QrCode = "BASE64-TLV-QR-PAYLOAD";
                submission.SignedXmlSha256Hex = new string('f', 64);
                submission.AcceptedAtUtc = DateTimeOffset.UtcNow;
                submission.UpdatedAtUtc = DateTimeOffset.UtcNow;
                submission.AttemptCount = 1;
                context.SaveChanges();
            }

            // 5. TR_EInvoiceSubmission_ImmutableAccepted (51012) blocks both UPDATE and DELETE on Accepted (Status=2) rows.
            AssertSqlError(
                connectionString,
                "UPDATE [integration].[EInvoiceSubmission] SET [LastSafeMessage] = N'Tampered' WHERE [Id] = @Id;",
                submissionId,
                51012);

            AssertSqlError(
                connectionString,
                "DELETE FROM [integration].[EInvoiceSubmission] WHERE [Id] = @Id;",
                submissionId,
                51012);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static CustomerDocument NewCustomerDocument(
        long companyId,
        long customerPartyId,
        long settlementAccountId,
        string documentNumber,
        string fingerprint,
        byte kind) =>
        new()
        {
            CompanyId = companyId,
            Kind = kind,
            Settlement = (byte)CustomerDocumentSettlement.Credit,
            CustomerPartyId = customerPartyId,
            DocumentNumber = documentNumber,
            NormalizedNumber = documentNumber,
            Fingerprint = fingerprint,
            DocumentDate = new DateOnly(2026, 12, 17),
            DueDate = new DateOnly(2027, 1, 16),
            SettlementAccountId = settlementAccountId,
            CurrencyCode = "JOD",
            PricingBasis = (byte)TaxPricingBasis.Exclusive,
            Status = (byte)CustomerDocumentStatus.Draft,
            GrossAmount = 116.000000m,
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for e-invoicing persistence tests.")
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

    [Fact]
    public async Task LoadCustomerDocumentContextIgnoresDraftAndWithdrawnTaxRatesAndUsesOriginalDateForCreditNotes()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowEInvRate_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long invoiceId;
            long creditNoteId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(ct);

                var now = DateTime.UtcNow;
                var company = new Company
                {
                    Code = "EINV-RATE",
                    NameEn = "Rate Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    TaxRegistrationNo = "123456789",
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(ct);
                companyId = company.Id;

                context.CurrencyMasters.Add(new CurrencyMaster
                {
                    CompanyId = companyId,
                    Code = "JOD",
                    Scale = 3,
                    IsActive = true
                });

                var cashAccount = new Account
                {
                    CompanyId = companyId,
                    Code = "1110-CASH",
                    NameEn = "Cash",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                };
                context.Accounts.Add(cashAccount);

                var customer = new Party
                {
                    CompanyId = companyId,
                    PartyCode = "CUST-01",
                    NameEn = "Customer One",
                    PartyType = (byte)PartyType.Customer,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                };
                context.Parties.Add(customer);

                var taxCode = new TaxCodeRecord
                {
                    CompanyId = companyId,
                    Code = "GST-STD",
                    NameEn = "General Sales Tax",
                    Direction = (byte)TaxFlowDirection.Output,
                    Treatment = (byte)TaxTreatment.Standard,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    IsActive = true
                };
                context.TaxCodes.Add(taxCode);
                await context.SaveChangesAsync(ct);

                context.TaxRateVersions.AddRange(
                    new TaxRateVersionRecord
                    {
                        CompanyId = companyId,
                        TaxCodeId = taxCode.Id,
                        Version = 1,
                        EffectiveFrom = new DateOnly(2026, 1, 1),
                        EffectiveTo = new DateOnly(2026, 6, 30),
                        RatePercent = 16m,
                        RecoverablePercent = 100m,
                        Status = (byte)TaxRuleVersionStatus.Active,
                        Source = "ISTD",
                        CreatedAtUtc = now
                    },
                    new TaxRateVersionRecord
                    {
                        CompanyId = companyId,
                        TaxCodeId = taxCode.Id,
                        Version = 2,
                        EffectiveFrom = new DateOnly(2026, 7, 1),
                        EffectiveTo = null,
                        RatePercent = 10m,
                        RecoverablePercent = 100m,
                        Status = (byte)TaxRuleVersionStatus.Active,
                        Source = "ISTD",
                        CreatedAtUtc = now
                    },
                    new TaxRateVersionRecord
                    {
                        CompanyId = companyId,
                        TaxCodeId = taxCode.Id,
                        Version = 3,
                        EffectiveFrom = new DateOnly(2026, 1, 1),
                        EffectiveTo = null,
                        RatePercent = 99m,
                        RecoverablePercent = 100m,
                        Status = (byte)TaxRuleVersionStatus.Draft,
                        Source = "ISTD",
                        CreatedAtUtc = now
                    },
                    new TaxRateVersionRecord
                    {
                        CompanyId = companyId,
                        TaxCodeId = taxCode.Id,
                        Version = 4,
                        EffectiveFrom = new DateOnly(2026, 1, 1),
                        EffectiveTo = null,
                        RatePercent = 50m,
                        RecoverablePercent = 100m,
                        Status = (byte)TaxRuleVersionStatus.Withdrawn,
                        Source = "ISTD",
                        CreatedAtUtc = now
                    });

                var invoice = NewCustomerDocument(companyId, customer.Id, cashAccount.Id, "INV-2026-0001", new string('c', 64), (byte)CustomerDocumentKind.Invoice);
                invoice.DocumentDate = new DateOnly(2026, 5, 15);
                invoice.DueDate = new DateOnly(2026, 6, 15);
                context.CustomerDocuments.Add(invoice);
                await context.SaveChangesAsync(ct);
                invoiceId = invoice.Id;

                context.CustomerDocumentLines.Add(new CustomerDocumentLine
                {
                    CompanyId = companyId,
                    CustomerDocumentId = invoiceId,
                    LineNo = 1,
                    RevenueAccountId = cashAccount.Id,
                    Description = "Taxable item",
                    Amount = 100.000m,
                    TaxCodeId = taxCode.Id
                });

                var creditNote = NewCustomerDocument(companyId, customer.Id, cashAccount.Id, "CN-2026-0001", new string('d', 64), (byte)CustomerDocumentKind.CreditNote);
                creditNote.OriginalCustomerDocumentId = invoiceId;
                creditNote.DocumentDate = new DateOnly(2026, 8, 1);
                creditNote.DueDate = new DateOnly(2026, 8, 1);
                context.CustomerDocuments.Add(creditNote);
                await context.SaveChangesAsync(ct);
                creditNoteId = creditNote.Id;

                context.CustomerDocumentLines.Add(new CustomerDocumentLine
                {
                    CompanyId = companyId,
                    CustomerDocumentId = creditNoteId,
                    LineNo = 1,
                    RevenueAccountId = cashAccount.Id,
                    Description = "Credit note line",
                    Amount = 100.000m,
                    TaxCodeId = taxCode.Id
                });

                await context.SaveChangesAsync(ct);
            }

            var store = new LedgerFlow.Infrastructure.EInvoicing.EfEInvoicingStore(connectionString);

            var invoiceContext = await store.LoadCustomerDocumentContextAsync(companyId, invoiceId, ct);
            Assert.NotNull(invoiceContext);
            Assert.Equal(16m, Assert.Single(invoiceContext!.Lines).TaxRatePercent);

            var creditNoteContext = await store.LoadCustomerDocumentContextAsync(companyId, creditNoteId, ct);
            Assert.NotNull(creditNoteContext);
            Assert.Equal(16m, Assert.Single(creditNoteContext!.Lines).TaxRatePercent);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }
}
