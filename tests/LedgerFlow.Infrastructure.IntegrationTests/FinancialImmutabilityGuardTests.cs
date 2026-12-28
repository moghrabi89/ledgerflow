using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Vouchers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FinancialImmutabilityGuardTests
{
    private static readonly DateOnly PostingDate = new(2026, 12, 10);

    [Fact]
    public async Task PostedJournalEntryAndLinesRejectDirectSqlTamperingWhileDraftAndReversalWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowImmutabilityJe_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedBaseAsync(connectionString, cancellationToken);
            var store = new EfJournalStore(connectionString);
            var occurredAtUtc = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

            // Draft create, edit, and discard must remain allowed.
            var disposableDraft = await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc,
                DraftMutation(seed, 50.000m, "Disposable draft"),
                cancellationToken);
            Assert.Equal(JournalStoreWriteStatus.Success, disposableDraft.Status);

            var editedDraft = await store.ReplaceDraftAsync(
                seed.CompanyId,
                disposableDraft.Journal!.Id,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(1),
                DraftMutation(seed, 75.000m, "Edited draft"),
                disposableDraft.Journal.RowVersion,
                cancellationToken);
            Assert.Equal(JournalStoreWriteStatus.Success, editedDraft.Status);

            var discardedDraft = await store.DiscardDraftAsync(
                seed.CompanyId,
                editedDraft.Journal!.Id,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(2),
                editedDraft.Journal.RowVersion,
                cancellationToken);
            Assert.Equal(JournalStoreWriteStatus.Success, discardedDraft.Status);

            // Create and post a journal entry.
            var draft = await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(3),
                DraftMutation(seed, 100.000m, "Posted journal"),
                cancellationToken);
            Assert.Equal(JournalStoreWriteStatus.Success, draft.Status);

            var posted = await store.PostDraftAsync(
                seed.CompanyId,
                draft.Journal!.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(4),
                draft.Journal.RowVersion,
                cancellationToken);
            Assert.Equal(JournalPostStoreStatus.Success, posted.Status);
            var postedJournalId = posted.Outcome!.JournalEntryId;

            // Direct SQL UPDATE on posted JournalEntry must throw 51002; DELETE with lines is blocked by FK (547).
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[JournalEntry] SET [Description] = N'Tampered' WHERE [Id] = @Id;",
                postedJournalId,
                51002);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[JournalEntry] WHERE [Id] = @Id;",
                postedJournalId,
                547);

            // Direct SQL DELETE on a posted JournalEntry without child lines must throw 51002 from the trigger.
            long linelessPostedJournalId;
            await using (var context = CreateContext(connectionString))
            {
                var lineless = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "JV-2026-999901",
                    JournalType = (byte)JournalType.General,
                    DocumentDate = PostingDate,
                    PostingDate = PostingDate,
                    FiscalYearId = seed.FiscalYearId,
                    AccountingPeriodId = seed.PeriodId,
                    Description = "Lineless posted journal for delete trigger test",
                    Status = (byte)JournalStatus.Posted,
                    TotalDebit = 10.000m,
                    TotalCredit = 10.000m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedByUserId = seed.UserId,
                    PostedAtUtc = occurredAtUtc
                };
                context.JournalEntries.Add(lineless);
                await context.SaveChangesAsync(cancellationToken);
                linelessPostedJournalId = lineless.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[JournalEntry] WHERE [Id] = @Id;",
                linelessPostedJournalId,
                51002);

            // Direct SQL UPDATE and DELETE on posted JournalEntryLine must throw 51003.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[JournalEntryLine] SET [Description] = N'Tampered' WHERE [JournalEntryId] = @Id;",
                postedJournalId,
                51003);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[JournalEntryLine] WHERE [JournalEntryId] = @Id;",
                postedJournalId,
                51003);

            // CK_JournalEntry_PostedBalance must reject unbalanced posted insert (SQL error 547).
            AssertSqlError(
                connectionString,
                $"""
                 INSERT INTO [acct].[JournalEntry]
                     ([CompanyId], [JournalNo], [JournalType], [DocumentDate], [PostingDate], [FiscalYearId], [AccountingPeriodId], [Description], [Status], [TotalDebit], [TotalCredit], [CreatedByUserId], [CreatedAtUtc], [PostedByUserId], [PostedAtUtc])
                 VALUES
                     ({seed.CompanyId}, N'JV-BAD-001', 1, '2026-12-10', '2026-12-10', {seed.FiscalYearId}, {seed.PeriodId}, N'Unbalanced', 1, 100.0000, 90.0000, {seed.UserId}, SYSUTCDATETIME(), {seed.UserId}, SYSUTCDATETIME());
                 """,
                postedJournalId,
                547);

            // Governed reversal of the posted journal must still succeed.
            var reversed = await store.ReversePostedAsync(
                seed.CompanyId,
                postedJournalId,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(5),
                PostingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Audit test reversal",
                cancellationToken);
            Assert.Equal(JournalReverseStoreStatus.Success, reversed.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CurrencyAndTaxFactsRejectDirectSqlUpdateAndDelete()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowImmutabilityFacts_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedBaseAsync(connectionString, cancellationToken);
            var occurredAtUtc = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

            long currencyFactId;
            long taxFactId;
            await using (var context = CreateContext(connectionString))
            {
                context.CurrencyMasters.AddRange(
                    new CurrencyMaster
                    {
                        CompanyId = seed.CompanyId,
                        Code = "JOD",
                        Scale = 3,
                        IsActive = true,
                        CreatedAtUtc = occurredAtUtc
                    },
                    new CurrencyMaster
                    {
                        CompanyId = seed.CompanyId,
                        Code = "USD",
                        Scale = 2,
                        IsActive = true,
                        CreatedAtUtc = occurredAtUtc
                    });

                var taxCode = new TaxCodeRecord
                {
                    CompanyId = seed.CompanyId,
                    Code = "VAT16",
                    NameEn = "VAT 16%",
                    NameAr = "ضريبة 16%",
                    Direction = (byte)TaxFlowDirection.Input,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    Treatment = (byte)TaxTreatment.Standard,
                    TaxAccountId = seed.ExpenseAccountId,
                    IsActive = true,
                    CreatedAtUtc = occurredAtUtc
                };
                context.TaxCodes.Add(taxCode);
                await context.SaveChangesAsync(cancellationToken);

                var taxRateVersion = new TaxRateVersionRecord
                {
                    CompanyId = seed.CompanyId,
                    TaxCodeId = taxCode.Id,
                    Version = 1,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    RatePercent = 16.0000m,
                    RecoverablePercent = 100.0000m,
                    Status = (byte)TaxRuleVersionStatus.Active,
                    Source = "ISTD",
                    SourceReference = "LAW-2026",
                    CreatedAtUtc = occurredAtUtc
                };
                context.TaxRateVersions.Add(taxRateVersion);

                var journal = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "JV-2026-000100",
                    JournalType = (byte)JournalType.General,
                    DocumentDate = PostingDate,
                    PostingDate = PostingDate,
                    FiscalYearId = seed.FiscalYearId,
                    AccountingPeriodId = seed.PeriodId,
                    Description = "Fact test journal",
                    Status = (byte)JournalStatus.Draft,
                    TotalDebit = 0m,
                    TotalCredit = 0m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc
                };
                context.JournalEntries.Add(journal);
                await context.SaveChangesAsync(cancellationToken);

                var debitLine = new JournalEntryLine
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryId = journal.Id,
                    LineNo = 1,
                    AccountId = seed.ExpenseAccountId,
                    Debit = 100.000m,
                    Credit = 0m,
                    CreatedAtUtc = occurredAtUtc
                };
                var creditLine = new JournalEntryLine
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryId = journal.Id,
                    LineNo = 2,
                    AccountId = seed.CashAccountId,
                    Debit = 0m,
                    Credit = 100.000m,
                    CreatedAtUtc = occurredAtUtc
                };
                context.JournalEntryLines.AddRange(debitLine, creditLine);
                await context.SaveChangesAsync(cancellationToken);

                journal.Status = (byte)JournalStatus.Posted;
                journal.TotalDebit = 100.000m;
                journal.TotalCredit = 100.000m;
                journal.PostedByUserId = seed.UserId;
                journal.PostedAtUtc = occurredAtUtc;
                await context.SaveChangesAsync(cancellationToken);

                var currencyFact = new JournalLineCurrencyFact
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryLineId = debitLine.Id,
                    TransactionCurrencyCode = "USD",
                    TransactionAmount = 141.04m,
                    BaseCurrencyCode = "JOD",
                    Rate = 0.709000000000m,
                    RateEffectiveDate = PostingDate,
                    RateSource = "CBJ",
                    RateSourceReference = "REF-1",
                    CreatedAtUtc = occurredAtUtc
                };
                var taxFact = new JournalLineTaxFact
                {
                    CompanyId = seed.CompanyId,
                    JournalEntryLineId = creditLine.Id,
                    TaxCodeId = taxCode.Id,
                    TaxRateVersionId = taxRateVersion.Id,
                    AdjustmentKind = (byte)TaxAdjustmentKind.Original,
                    PricingBasis = (byte)TaxPricingBasis.Exclusive,
                    TaxPointDate = PostingDate,
                    RateDate = PostingDate,
                    CurrencyCode = "JOD",
                    NetAmount = 100.000m,
                    TaxAmount = 16.000m,
                    RecoverableTaxAmount = 16.000m,
                    NonRecoverableTaxAmount = 0m,
                    CreatedAtUtc = occurredAtUtc
                };
                context.JournalLineCurrencyFacts.Add(currencyFact);
                context.JournalLineTaxFacts.Add(taxFact);
                await context.SaveChangesAsync(cancellationToken);

                currencyFactId = currencyFact.Id;
                taxFactId = taxFact.Id;
            }

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[JournalLineCurrencyFact] SET [Rate] = 0.800000000000 WHERE [Id] = @Id;",
                currencyFactId,
                51004);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[JournalLineCurrencyFact] WHERE [Id] = @Id;",
                currencyFactId,
                51004);

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[JournalLineTaxFact] SET [TaxAmount] = 0, [RecoverableTaxAmount] = 0 WHERE [Id] = @Id;",
                taxFactId,
                51005);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[JournalLineTaxFact] WHERE [Id] = @Id;",
                taxFactId,
                51005);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostedVoucherAndLinesRejectTamperingAndDeleteWhileAllowingGovernedReversal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowImmutabilityVoucher_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedBaseAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var occurredAtUtc = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

            // Draft edit and discard must still work.
            var draftToDiscard = await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc,
                ReceiptVoucherMutation(seed, 50.000m, "Draft receipt"),
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, draftToDiscard.Status);

            var edited = await store.ReplaceDraftAsync(
                seed.CompanyId,
                draftToDiscard.Voucher!.Id,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(1),
                ReceiptVoucherMutation(seed, 60.000m, "Edited receipt"),
                draftToDiscard.Voucher.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, edited.Status);

            var discarded = await store.DiscardDraftAsync(
                seed.CompanyId,
                edited.Voucher!.Id,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(2),
                edited.Voucher.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, discarded.Status);

            // Create and post a receipt voucher.
            var draft = await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(3),
                ReceiptVoucherMutation(seed, 120.000m, "Posted receipt"),
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, draft.Status);

            var posted = await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Voucher!.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(4),
                draft.Voucher.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherPostStoreStatus.Success, posted.Status);
            var voucherId = posted.Outcome!.VoucherId;

            // Direct SQL payload edit and tampered reversal must throw 51006; DELETE with lines is blocked by FK (547).
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[Voucher] SET [Amount] = 999.0000 WHERE [Id] = @Id;",
                voucherId,
                51006);
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[Voucher] SET [Status] = 2, [Amount] = 999.0000 WHERE [Id] = @Id;",
                voucherId,
                51006);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[Voucher] WHERE [Id] = @Id;",
                voucherId,
                547);

            // Direct SQL DELETE on a posted Voucher without child lines must throw 51006 from the trigger.
            long linelessPostedVoucherId;
            await using (var context = CreateContext(connectionString))
            {
                var linelessVoucher = new Voucher
                {
                    CompanyId = seed.CompanyId,
                    VoucherType = "R",
                    VoucherNo = "RV-2026-999901",
                    VoucherDate = PostingDate,
                    PostingDate = PostingDate,
                    CashBankAccountId = seed.CashAccountId,
                    PaymentMethod = (byte)PaymentMethod.Cash,
                    Description = "Lineless posted voucher for delete trigger test",
                    Amount = 10.000m,
                    Status = (byte)VoucherStatus.Posted,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedByUserId = seed.UserId,
                    PostedAtUtc = occurredAtUtc
                };
                context.Vouchers.Add(linelessVoucher);
                await context.SaveChangesAsync(cancellationToken);
                linelessPostedVoucherId = linelessVoucher.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[Voucher] WHERE [Id] = @Id;",
                linelessPostedVoucherId,
                51006);

            // Direct SQL line edit throws 51007; DELETE on a line referenced by JournalEntryLine is blocked by FK (547).
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[VoucherLine] SET [Amount] = 999.0000 WHERE [VoucherId] = @Id;",
                voucherId,
                51007);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[VoucherLine] WHERE [VoucherId] = @Id;",
                voucherId,
                547);

            // Direct SQL DELETE on a posted VoucherLine not referenced by a JournalEntryLine throws 51007 from the trigger.
            long unreferencedPostedVoucherId;
            await using (var context = CreateContext(connectionString))
            {
                var unreferencedVoucher = new Voucher
                {
                    CompanyId = seed.CompanyId,
                    VoucherType = "R",
                    VoucherNo = "RV-2026-999902",
                    VoucherDate = PostingDate,
                    PostingDate = PostingDate,
                    CashBankAccountId = seed.CashAccountId,
                    PaymentMethod = (byte)PaymentMethod.Cash,
                    Description = "Posted voucher with unreferenced line for delete trigger test",
                    Amount = 10.000m,
                    Status = (byte)VoucherStatus.Draft,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc
                };
                context.Vouchers.Add(unreferencedVoucher);
                await context.SaveChangesAsync(cancellationToken);

                context.VoucherLines.Add(new VoucherLine
                {
                    CompanyId = seed.CompanyId,
                    VoucherId = unreferencedVoucher.Id,
                    LineNo = 1,
                    AccountId = seed.RevenueAccountId,
                    Amount = 10.000m,
                    Description = "Posted voucher line for delete trigger test",
                    CreatedAtUtc = occurredAtUtc
                });
                await context.SaveChangesAsync(cancellationToken);

                unreferencedVoucher.Status = (byte)VoucherStatus.Posted;
                unreferencedVoucher.PostedByUserId = seed.UserId;
                unreferencedVoucher.PostedAtUtc = occurredAtUtc;
                await context.SaveChangesAsync(cancellationToken);
                unreferencedPostedVoucherId = unreferencedVoucher.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[VoucherLine] WHERE [VoucherId] = @Id;",
                unreferencedPostedVoucherId,
                51007);

            // Governed reversal (Posted -> Reversed) must succeed.
            var reversed = await store.ReverseAsync(
                VoucherType.Receipt,
                seed.CompanyId,
                voucherId,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                occurredAtUtc.AddMinutes(5),
                posted.Outcome.RowVersion,
                PostingDate,
                seed.FiscalYearId,
                seed.PeriodId,
                "Audit test voucher reversal",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.Success, reversed.Status);

            // Once reversed, status reversion must throw 51006.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[Voucher] SET [Status] = 1 WHERE [Id] = @Id;",
                voucherId,
                51006);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostedSupplierDocumentAndLinesRejectTamperingAndDeleteWhileAllowingGovernedReversal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowImmutabilitySupDoc_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedBaseAsync(connectionString, cancellationToken);
            var occurredAtUtc = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

            long supplierDocId;
            long linelessPostedSupplierDocId;
            await using (var context = CreateContext(connectionString))
            {
                context.CurrencyMasters.Add(new CurrencyMaster
                {
                    CompanyId = seed.CompanyId,
                    Code = "JOD",
                    Scale = 3,
                    IsActive = true,
                    CreatedAtUtc = occurredAtUtc
                });

                var supplier = new Party
                {
                    CompanyId = seed.CompanyId,
                    PartyCode = "SUP-001",
                    NameEn = "Test Supplier",
                    NameAr = "مورد اختبار",
                    PartyType = (byte)PartyType.Supplier,
                    IsActive = true,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc
                };
                context.Parties.Add(supplier);

                var taxCode = new TaxCodeRecord
                {
                    CompanyId = seed.CompanyId,
                    Code = "VAT16",
                    NameEn = "VAT 16%",
                    NameAr = "ضريبة 16%",
                    Direction = (byte)TaxFlowDirection.Input,
                    SupplyLocation = (byte)TaxSupplyLocation.Domestic,
                    Treatment = (byte)TaxTreatment.Standard,
                    TaxAccountId = seed.ExpenseAccountId,
                    IsActive = true,
                    CreatedAtUtc = occurredAtUtc
                };
                context.TaxCodes.Add(taxCode);

                var journal = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "TX-2026-000001",
                    JournalType = (byte)JournalType.TaxDocument,
                    DocumentDate = PostingDate,
                    PostingDate = PostingDate,
                    FiscalYearId = seed.FiscalYearId,
                    AccountingPeriodId = seed.PeriodId,
                    Description = "Supplier invoice journal",
                    Status = (byte)JournalStatus.Posted,
                    TotalDebit = 100.000m,
                    TotalCredit = 100.000m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedByUserId = seed.UserId,
                    PostedAtUtc = occurredAtUtc
                };
                var linelessJournal = new JournalEntry
                {
                    CompanyId = seed.CompanyId,
                    JournalNo = "TX-2026-000002",
                    JournalType = (byte)JournalType.TaxDocument,
                    DocumentDate = PostingDate,
                    PostingDate = PostingDate,
                    FiscalYearId = seed.FiscalYearId,
                    AccountingPeriodId = seed.PeriodId,
                    Description = "Lineless supplier invoice journal",
                    Status = (byte)JournalStatus.Posted,
                    TotalDebit = 50.000m,
                    TotalCredit = 50.000m,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedByUserId = seed.UserId,
                    PostedAtUtc = occurredAtUtc
                };
                context.JournalEntries.AddRange(journal, linelessJournal);
                await context.SaveChangesAsync(cancellationToken);

                var doc = new SupplierDocumentRecord
                {
                    CompanyId = seed.CompanyId,
                    SupplierPartyId = supplier.Id,
                    Kind = (byte)SupplierDocumentKind.Invoice,
                    Settlement = (byte)PurchaseSettlementTerms.Cash,
                    SupplierInvoiceNumber = "SINV-001",
                    NormalizedNumber = "SINV001",
                    Fingerprint = new string('A', 64),
                    InvoiceDate = PostingDate,
                    DueDate = PostingDate,
                    SettlementAccountId = seed.CashAccountId,
                    CurrencyCode = "JOD",
                    PricingBasis = (byte)TaxPricingBasis.Exclusive,
                    GrossAmount = 100.000m,
                    Status = (byte)SupplierDocumentStatus.Draft,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc
                };
                var linelessDoc = new SupplierDocumentRecord
                {
                    CompanyId = seed.CompanyId,
                    SupplierPartyId = supplier.Id,
                    Kind = (byte)SupplierDocumentKind.Invoice,
                    Settlement = (byte)PurchaseSettlementTerms.Cash,
                    SupplierInvoiceNumber = "SINV-002",
                    NormalizedNumber = "SINV002",
                    Fingerprint = new string('B', 64),
                    InvoiceDate = PostingDate,
                    DueDate = PostingDate,
                    SettlementAccountId = seed.CashAccountId,
                    CurrencyCode = "JOD",
                    PricingBasis = (byte)TaxPricingBasis.Exclusive,
                    GrossAmount = 50.000m,
                    Status = (byte)SupplierDocumentStatus.Posted,
                    JournalEntryId = linelessJournal.Id,
                    CreatedByUserId = seed.UserId,
                    CreatedAtUtc = occurredAtUtc
                };
                context.SupplierDocuments.AddRange(doc, linelessDoc);
                await context.SaveChangesAsync(cancellationToken);

                var line = new SupplierDocumentLineRecord
                {
                    CompanyId = seed.CompanyId,
                    SupplierDocumentId = doc.Id,
                    LineNo = 1,
                    AccountId = seed.ExpenseAccountId,
                    TaxCodeId = taxCode.Id,
                    Amount = 100.000m,
                    Description = "Supplies"
                };
                context.SupplierDocumentLines.Add(line);
                await context.SaveChangesAsync(cancellationToken);

                // Draft -> Posted transition must be allowed.
                doc.Status = (byte)SupplierDocumentStatus.Posted;
                doc.JournalEntryId = journal.Id;
                await context.SaveChangesAsync(cancellationToken);

                supplierDocId = doc.Id;
                linelessPostedSupplierDocId = linelessDoc.Id;
            }

            // Direct SQL payload edit and tampered reversal must throw 51008; DELETE with lines is blocked by FK (547).
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[SupplierDocument] SET [GrossAmount] = 999.000000 WHERE [Id] = @Id;",
                supplierDocId,
                51008);
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[SupplierDocument] SET [Status] = 3, [GrossAmount] = 999.000000 WHERE [Id] = @Id;",
                supplierDocId,
                51008);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[SupplierDocument] WHERE [Id] = @Id;",
                supplierDocId,
                547);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[SupplierDocument] WHERE [Id] = @Id;",
                linelessPostedSupplierDocId,
                51008);

            // Direct SQL line edit and delete must throw 51009.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[SupplierDocumentLine] SET [Amount] = 999.000000 WHERE [SupplierDocumentId] = @Id;",
                supplierDocId,
                51009);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[SupplierDocumentLine] WHERE [SupplierDocumentId] = @Id;",
                supplierDocId,
                51009);

            // Governed Posted (2) -> Reversed (3) status-only transition must succeed.
            ExecuteNonQuery(
                connectionString,
                "UPDATE [acct].[SupplierDocument] SET [Status] = 3 WHERE [Id] = @Id;",
                supplierDocId);

            // Once reversed, status reversion must throw 51008.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[SupplierDocument] SET [Status] = 2 WHERE [Id] = @Id;",
                supplierDocId,
                51008);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static JournalDraftMutation DraftMutation(BaseSeed seed, decimal amount, string description) =>
        new(
            JournalType.General,
            PostingDate,
            PostingDate,
            seed.FiscalYearId,
            seed.PeriodId,
            "REF-001",
            description,
            amount,
            amount,
            [
                new JournalLineMutation(1, seed.ExpenseAccountId, null, amount, 0m, "Debit line", null),
                new JournalLineMutation(2, seed.CashAccountId, null, 0m, amount, "Credit line", null)
            ]);

    private static VoucherDraftMutation ReceiptVoucherMutation(BaseSeed seed, decimal amount, string description) =>
        new(
            VoucherType.Receipt,
            PostingDate,
            PostingDate,
            seed.CashAccountId,
            null,
            "Cash Customer",
            "RV-REF-001",
            PaymentMethod.Cash,
            description,
            amount,
            [
                new VoucherLineMutation(1, seed.RevenueAccountId, null, amount, "Cash sale", null)
            ]);

    private static async Task<BaseSeed> SeedBaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var company = new Company
        {
            Code = "IMMTST",
            NameEn = "Immutability Test Co",
            NameAr = "شركة اختبار الثبات",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "imm.tester",
            DisplayName = "Immutability Tester",
            PasswordHash = "HASH",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        var fiscalYear = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            IsCurrent = true,
            Status = 0,
            CreatedAtUtc = now
        };
        context.FiscalYears.Add(fiscalYear);
        await context.SaveChangesAsync(cancellationToken);

        var period = new AccountingPeriod
        {
            CompanyId = company.Id,
            FiscalYearId = fiscalYear.Id,
            PeriodNo = 12,
            Name = "Dec 2026",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0
        };
        context.AccountingPeriods.Add(period);

        var cash = new Account
        {
            CompanyId = company.Id,
            Code = "1110",
            NameEn = "Cash on Hand",
            NameAr = "النقدية بالصندوق",
            AccountClass = (byte)AccountClass.Asset,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsCashAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now
        };
        var expense = new Account
        {
            CompanyId = company.Id,
            Code = "5110",
            NameEn = "Office Expense",
            NameAr = "مصروفات مكتبية",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now
        };
        var revenue = new Account
        {
            CompanyId = company.Id,
            Code = "4110",
            NameEn = "Sales Revenue",
            NameAr = "إيرادات المبيعات",
            AccountClass = (byte)AccountClass.Revenue,
            NormalBalance = "C",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now
        };
        context.Accounts.AddRange(cash, expense, revenue);
        await context.SaveChangesAsync(cancellationToken);

        return new BaseSeed(company.Id, user.Id, fiscalYear.Id, period.Id, cash.Id, expense.Id, revenue.Id);
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedSqlErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedSqlErrorNumber, exception.Number);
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
        var connectionString = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        Assert.False(
            string.IsNullOrWhiteSpace(connectionString),
            "LEDGERFLOW_TEST_CONNECTION must point to a reachable SQL Server instance for integration tests.");
        return connectionString!;
    }

    private static string WithDatabase(string masterConnectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(masterConnectionString)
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
            $"""
             IF DB_ID(N'{databaseName}') IS NOT NULL
             BEGIN
                 ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                 DROP DATABASE [{databaseName}];
             END
             """,
            connection);
        command.ExecuteNonQuery();
    }

    private sealed record BaseSeed(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long CashAccountId,
        long ExpenseAccountId,
        long RevenueAccountId);
}
