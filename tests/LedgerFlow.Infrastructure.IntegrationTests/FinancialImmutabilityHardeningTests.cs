using LedgerFlow.Application.Integrations;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Integrations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FinancialImmutabilityHardeningTests
{
    private const string DefaultLocalDbConnectionString =
        "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False";

    [Fact]
    public void HardenedTriggersBlockInsertOnPostedChildrenAndReversedBankReconciliationMutations()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowImmutability_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using var context = CreateContext(connectionString);
            context.Database.Migrate();

            var now = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
            var nowOffset = new DateTimeOffset(now);
            var company = new Company
            {
                Code = "IMMUT",
                NameEn = "Immutability Corp",
                NameAr = "شركة الثبات",
                BaseCurrencyCode = "JOD",
                CurrencyScale = 3,
                IsActive = true,
                CreatedAtUtc = now
            };
            context.Companies.Add(company);
            context.SaveChanges();

            var user = new ApplicationUser
            {
                CompanyId = company.Id,
                Username = "auditor",
                DisplayName = "Auditor",
                PasswordHash = "hash",
                IsActive = true,
                CreatedAtUtc = now
            };
            context.Users.Add(user);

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
                PeriodNo = 6,
                Name = "2026-06",
                StartDate = new DateOnly(2026, 6, 1),
                EndDate = new DateOnly(2026, 6, 30),
                Status = 0
            };
            context.AccountingPeriods.Add(period);

            var cashAccount = new Account
            {
                CompanyId = company.Id,
                Code = "1010",
                NameEn = "Cash",
                NameAr = "النقدية",
                AccountClass = (byte)AccountClass.Asset,
                NormalBalance = "D",
                IsPostingAccount = true,
                IsActive = true,
                CreatedByUserId = user.Id,
                CreatedAtUtc = now
            };
            var revenueAccount = new Account
            {
                CompanyId = company.Id,
                Code = "4010",
                NameEn = "Revenue",
                NameAr = "الإيرادات",
                AccountClass = (byte)AccountClass.Revenue,
                NormalBalance = "C",
                IsPostingAccount = true,
                IsActive = true,
                CreatedByUserId = user.Id,
                CreatedAtUtc = now
            };
            context.Accounts.AddRange(cashAccount, revenueAccount);
            context.SaveChanges();

            // 1. Posted JournalEntry -> INSERT onto JournalEntryLine must fail with 51003
            var journal = new JournalEntry
            {
                CompanyId = company.Id,
                JournalNo = "JV-2026-0001",
                JournalType = (byte)JournalType.General,
                DocumentDate = new DateOnly(2026, 6, 15),
                PostingDate = new DateOnly(2026, 6, 15),
                FiscalYearId = fiscalYear.Id,
                AccountingPeriodId = period.Id,
                Description = "Posted journal",
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = user.Id,
                CreatedAtUtc = now
            };
            context.JournalEntries.Add(journal);
            context.SaveChanges();

            context.JournalEntryLines.AddRange(
                new JournalEntryLine
                {
                    CompanyId = company.Id,
                    JournalEntryId = journal.Id,
                    LineNo = 1,
                    AccountId = cashAccount.Id,
                    Debit = 100m,
                    Credit = 0m,
                    CreatedAtUtc = now
                },
                new JournalEntryLine
                {
                    CompanyId = company.Id,
                    JournalEntryId = journal.Id,
                    LineNo = 2,
                    AccountId = revenueAccount.Id,
                    Debit = 0m,
                    Credit = 100m,
                    CreatedAtUtc = now
                });
            context.SaveChanges();

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = 100m;
            journal.TotalCredit = 100m;
            journal.PostedByUserId = user.Id;
            journal.PostedAtUtc = now;
            context.SaveChanges();

            var jeLineEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"""
                 INSERT INTO [acct].[JournalEntryLine]
                 ([CompanyId], [JournalEntryId], [LineNo], [AccountId], [Debit], [Credit], [CreatedAtUtc])
                 VALUES ({company.Id}, {journal.Id}, 3, {cashAccount.Id}, 10.0000, 0.0000, SYSUTCDATETIME());
                 """));
            Assert.Equal(51003, jeLineEx.Number);

            // 2. Posted Voucher -> INSERT onto VoucherLine must fail with 51007
            var voucher = new Voucher
            {
                CompanyId = company.Id,
                VoucherNo = "RV-2026-0001",
                VoucherType = "R",
                VoucherDate = new DateOnly(2026, 6, 15),
                PostingDate = new DateOnly(2026, 6, 15),
                CashBankAccountId = cashAccount.Id,
                PaymentMethod = (byte)PaymentMethod.Cash,
                Description = "Posted receipt",
                Amount = 100m,
                Status = (byte)VoucherStatus.Draft,
                JournalEntryId = journal.Id,
                CreatedByUserId = user.Id,
                CreatedAtUtc = now
            };
            context.Vouchers.Add(voucher);
            context.SaveChanges();

            context.VoucherLines.Add(new VoucherLine
            {
                CompanyId = company.Id,
                VoucherId = voucher.Id,
                LineNo = 1,
                AccountId = revenueAccount.Id,
                Amount = 100m,
                Description = "Receipt line",
                CreatedAtUtc = now
            });
            context.SaveChanges();

            voucher.Status = (byte)VoucherStatus.Posted;
            voucher.PostedByUserId = user.Id;
            voucher.PostedAtUtc = now;
            context.SaveChanges();

            var voucherLineEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"""
                 INSERT INTO [acct].[VoucherLine]
                 ([CompanyId], [VoucherId], [LineNo], [AccountId], [Amount], [CreatedAtUtc])
                 VALUES ({company.Id}, {voucher.Id}, 2, {revenueAccount.Id}, 5.0000, SYSUTCDATETIME());
                 """));
            Assert.Equal(51007, voucherLineEx.Number);

            // 3. Active ReportMappingVersion -> INSERT onto ReportAccountMapping must fail with 51028
            var mappingVersion = new ReportMappingVersionRecord
            {
                CompanyId = company.Id,
                MappingCode = "IFRS-FULL",
                NameEn = "IFRS Full",
                NameAr = "المعايير الدولية",
                EntityProfile = 1,
                VersionNumber = 1,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                Status = (byte)PolicyVersionStatus.Draft,
                CreatedByUserId = user.Id,
                CreatedAtUtc = nowOffset
            };
            context.ReportMappingVersions.Add(mappingVersion);
            context.SaveChanges();

            var mappingLine = new ReportMappingLineRecord
            {
                CompanyId = company.Id,
                ReportMappingVersionId = mappingVersion.Id,
                LineCode = "SOFP_CASH",
                StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                SectionCode = "CURRENT_ASSETS",
                DisplayOrder = 1,
                NameEn = "Cash and cash equivalents",
                NameAr = "النقد وما في حكمه",
                ExpectedAccountClass = (byte)AccountClass.Asset,
                IsContraAllowed = false,
                LinkedPolicyCode = "IAS7"
            };
            context.ReportMappingLines.Add(mappingLine);
            context.SaveChanges();

            mappingVersion.Status = (byte)PolicyVersionStatus.Active;
            mappingVersion.ActivatedByUserId = user.Id;
            mappingVersion.ActivatedAtUtc = nowOffset;
            context.SaveChanges();

            var mappingInsertEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"""
                 INSERT INTO [acct].[ReportAccountMapping]
                 ([CompanyId], [ReportMappingVersionId], [ReportMappingLineId], [AccountId], [MappedByUserId], [MappedAtUtc])
                 VALUES ({company.Id}, {mappingVersion.Id}, {mappingLine.Id}, {cashAccount.Id}, {user.Id}, SYSDATETIMEOFFSET());
                 """));
            Assert.Equal(51028, mappingInsertEx.Number);

            // 4. Published FinancialStatementPackage -> INSERT onto FinancialStatementPackageLine must fail with 51026
            var package = new FinancialStatementPackageRecord
            {
                CompanyId = company.Id,
                PackageCode = "FS-2026",
                VersionNumber = 1,
                FiscalYearId = fiscalYear.Id,
                FromDate = new DateOnly(2026, 1, 1),
                ToDate = new DateOnly(2026, 12, 31),
                ReportMappingVersionId = mappingVersion.Id,
                MappingCompletenessSha256 = new string('A', 64),
                EntityProfile = 1,
                DimensionKind = (byte)FinancialStatementDimensionKind.None,
                Status = (byte)FinancialStatementPackageStatus.Draft,
                IsYearClosed = false,
                TotalAssets = 100m,
                TotalLiabilities = 0m,
                TotalEquity = 100m,
                NetIncome = 100m,
                ClosingCash = 100m,
                ContentSha256 = new string('B', 64),
                PayloadJson = "{}",
                LegalClaimDisclaimer = "Disclaimer",
                CommandId = Guid.NewGuid(),
                PublishedByUserId = user.Id,
                PublishedAtUtc = nowOffset
            };
            context.FinancialStatementPackages.Add(package);
            context.SaveChanges();

            context.FinancialStatementPackageLines.Add(new FinancialStatementPackageLineRecord
            {
                CompanyId = company.Id,
                FinancialStatementPackageId = package.Id,
                StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                SectionCode = "CURRENT_ASSETS",
                LineCode = "SOFP_CASH",
                DisplayOrder = 1,
                NameEn = "Cash",
                NameAr = "النقد",
                CurrentAmount = 100m,
                IsComputedTotal = false
            });
            context.SaveChanges();

            package.Status = (byte)FinancialStatementPackageStatus.Published;
            context.SaveChanges();

            var pkgLineInsertEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"""
                 INSERT INTO [acct].[FinancialStatementPackageLine]
                 ([CompanyId], [FinancialStatementPackageId], [StatementKind], [SectionCode], [LineCode], [DisplayOrder], [NameEn], [NameAr], [CurrentAmount], [IsComputedTotal])
                 VALUES ({company.Id}, {package.Id}, 1, 'CURRENT_ASSETS', 'TAMPERED', 2, N'Tampered', N'مزور', 1.0000, 0);
                 """));
            Assert.Equal(51026, pkgLineInsertEx.Number);

            // 5. Reversed BankReconciliation (Status = 3) -> UPDATE and DELETE must fail with 51013
            var treasuryAccount = new TreasuryAccountRecord
            {
                CompanyId = company.Id,
                Code = "BANK-01",
                Name = "Main Bank",
                Kind = (int)TreasuryAccountKind.BankAccount,
                CurrencyCode = "JOD",
                GlAccountId = cashAccount.Id,
                IsActive = true,
                CreatedAtUtc = nowOffset,
                UpdatedAtUtc = nowOffset
            };
            context.TreasuryAccounts.Add(treasuryAccount);
            context.SaveChanges();

            var stmtImport = new BankStatementImportRecord
            {
                CompanyId = company.Id,
                TreasuryAccountId = treasuryAccount.Id,
                StatementReference = "STMT-2026-06",
                FingerprintSha256 = new string('C', 64),
                StatementStartDate = new DateOnly(2026, 6, 1),
                StatementEndDate = new DateOnly(2026, 6, 30),
                OpeningBalance = 0m,
                ClosingBalance = 100m,
                LineCount = 0,
                ImportedAtUtc = nowOffset,
                ImportedByUserId = user.Id
            };
            context.BankStatementImports.Add(stmtImport);
            context.SaveChanges();

            var recon = new BankReconciliationRecord
            {
                CompanyId = company.Id,
                TreasuryAccountId = treasuryAccount.Id,
                BankStatementImportId = stmtImport.Id,
                StatementDate = new DateOnly(2026, 6, 30),
                BookBalance = 100m,
                StatementClosingBalance = 100m,
                OutstandingDepositsTotal = 0m,
                UnpresentedChequesTotal = 0m,
                Difference = 0m,
                Status = (int)BankReconciliationStatus.Finalized,
                FinalizedAtUtc = nowOffset,
                FinalizedByUserId = user.Id,
                CreatedAtUtc = nowOffset,
                UpdatedAtUtc = nowOffset
            };
            context.BankReconciliations.Add(recon);
            context.SaveChanges();

            recon.Status = (int)BankReconciliationStatus.Reversed;
            recon.UpdatedAtUtc = nowOffset.AddMinutes(1);
            context.SaveChanges();

            var reconUpdateEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"UPDATE [acct].[BankReconciliation] SET [Status] = 1 WHERE [Id] = {recon.Id};"));
            Assert.Equal(51013, reconUpdateEx.Number);

            var reconDeleteEx = Assert.Throws<SqlException>(() => ExecuteNonQuery(
                connectionString,
                $"DELETE FROM [acct].[BankReconciliation] WHERE [Id] = {recon.Id};"));
            Assert.Equal(51013, reconDeleteEx.Number);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task OutboxTryStartReclaimsStaleInProgressLeaseAfterThreshold()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOutboxLease_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long outboxId;
            var t0 = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(ct);
                var company = new Company
                {
                    Code = "OUTBOX",
                    NameEn = "Outbox Lease Corp",
                    NameAr = "شركة الصندوق الصادر",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = t0
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(ct);
                companyId = company.Id;

                var outbox = new IntegrationOutboxMessage
                {
                    CompanyId = companyId,
                    SystemKey = "jofotara",
                    Operation = "EInvoiceSubmit",
                    IdempotencyKeySha256 = new string('1', 64),
                    PayloadHashSha256 = new string('D', 64),
                    Payload = [0x7B, 0x7D],
                    ContractMajor = 1,
                    ContractMinor = 0,
                    CorrelationId = Guid.NewGuid(),
                    Status = (byte)IntegrationOutboxStatus.Pending,
                    AttemptCount = 0,
                    MaxAttempts = 3,
                    CreatedAtUtc = t0
                };
                context.IntegrationOutboxMessages.Add(outbox);
                await context.SaveChangesAsync(ct);
                outboxId = outbox.Id;
            }

            var store = new EfIntegrationStateStore(connectionString);
            var firstStart = await store.TryStartOutboxAttemptAsync(companyId, outboxId, t0, ct);
            Assert.Equal(IntegrationOutboxStartStatus.Started, firstStart.Status);

            // Within 5-minute lease window -> still NotReady
            var activeLease = await store.TryStartOutboxAttemptAsync(
                companyId,
                outboxId,
                t0.AddMinutes(2),
                ct);
            Assert.Equal(IntegrationOutboxStartStatus.NotReady, activeLease.Status);

            // After 5-minute stale lease threshold -> reclaimed cleanly!
            var reclaimed = await store.TryStartOutboxAttemptAsync(
                companyId,
                outboxId,
                t0.AddMinutes(6),
                ct);
            Assert.Equal(IntegrationOutboxStartStatus.Started, reclaimed.Status);

            var snapshot = await store.GetOutboxAsync(companyId, outboxId, ct);
            Assert.NotNull(snapshot);
            Assert.Equal(2, snapshot.AttemptCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static LedgerFlowDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options);

    private static string RequiredTestConnectionString() =>
        Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION")
        ?? Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_SQLSERVER_CONNECTION")
        ?? DefaultLocalDbConnectionString;

    private static string WithDatabase(string masterConnectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void ExecuteNonQuery(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            $"""
             IF DB_ID(N'{databaseName}') IS NOT NULL
             BEGIN
                 ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                 DROP DATABASE [{databaseName}];
             END;
             """,
            connection);
        command.ExecuteNonQuery();
    }
}
