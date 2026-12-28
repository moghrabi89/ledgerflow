using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Treasury;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class TreasuryPersistenceTests
{
    private const string PreviousMigrationId = "20261217125928_AddJordanEInvoicingPersistence";
    private const string TreasuryMigrationId = "20261226124156_AddCashAndTreasuryPersistence";

    private static readonly string[] ExpectedTreasuryTables =
    [
        "TreasuryAccount",
        "BankStatementImport",
        "BankStatementLine",
        "BankReconciliation",
        "BankReconciliationMatch",
        "ChequeRegister",
        "TreasuryTransfer",
        "TreasuryAdjustment"
    ];

    [Fact]
    public void TreasuryMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTrsMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(TreasuryMigrationId, applied);
            }

            foreach (var tableName in ExpectedTreasuryTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(TreasuryMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedTreasuryTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            Assert.Equal(0, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(0, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(TreasuryMigrationId, appliedAfterReapply);
            }

            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliation_ImmutableFinalized"));
            Assert.Equal(1, TriggerExists(connectionString, "TR_BankReconciliationMatch_ImmutableFinalized"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void TreasuryConstraintsAndFinalizedReconciliationTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTrs_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long periodId;
            long bankGlAccountId;
            long cashGlAccountId;
            long bankTreasuryAccountId;
            long statementImportId;
            long statementLineId;
            long journalEntryLineId;
            long reconciliationId;
            long matchId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "TRS-CO",
                    NameEn = "Treasury Persistence Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                fiscalYearId = fiscalYear.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 12,
                    Name = "2026-12",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);

                var bankGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1120-BANK",
                    NameEn = "Main Operating Bank",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var cashGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1110-CASH",
                    NameEn = "Main Cashbox",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(bankGl, cashGl);
                context.SaveChanges();

                periodId = period.Id;
                bankGlAccountId = bankGl.Id;
                cashGlAccountId = cashGl.Id;

                // Verify expanded DocumentSequence and JournalEntry type check constraints (8, 9, 10).
                context.DocumentSequences.AddRange(
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.TreasuryTransfer,
                        Prefix = "TR-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.TreasuryAdjustment,
                        Prefix = "TA-2026-",
                        NextValue = 1,
                        Padding = 6
                    },
                    new DocumentSequence
                    {
                        CompanyId = companyId,
                        FiscalYearId = fiscalYearId,
                        DocumentType = (byte)FinancialDocumentType.ChequeClearing,
                        Prefix = "CQ-2026-",
                        NextValue = 1,
                        Padding = 6
                    });

                var journalEntry = new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    JournalType = (byte)JournalType.TreasuryTransfer,
                    Status = (byte)JournalStatus.Draft,
                    DocumentDate = new DateOnly(2026, 12, 20),
                    PostingDate = new DateOnly(2026, 12, 20),
                    Description = "Treasury transfer draft for match test",
                    TotalDebit = 250.0000m,
                    TotalCredit = 250.0000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntries.Add(journalEntry);
                context.SaveChanges();

                var journalLine = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntry.Id,
                    LineNo = 1,
                    AccountId = bankGlAccountId,
                    Debit = 250.0000m,
                    Credit = 0m,
                    Description = "Bank transfer deposit",
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntryLines.Add(journalLine);

                var now = DateTimeOffset.UtcNow;
                var bankAccount = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BANK-01",
                    Name = "Arab Bank JOD",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = bankGlAccountId,
                    CurrencyCode = "JOD",
                    BankName = "Arab Bank",
                    AccountNumberOrIban = "JO94CBJO0010000000000131000302",
                    SwiftBic = "ARABJOAX",
                    OverdraftLimit = 0m,
                    ImprestLimit = 0m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                var cashAccount = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "CASH-01",
                    Name = "HQ Cashbox",
                    Kind = (int)TreasuryAccountKind.Cashbox,
                    GlAccountId = cashGlAccountId,
                    CurrencyCode = "JOD",
                    OverdraftLimit = 0m,
                    ImprestLimit = 500.0000m,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.TreasuryAccounts.AddRange(bankAccount, cashAccount);
                context.SaveChanges();

                bankTreasuryAccountId = bankAccount.Id;
                journalEntryLineId = journalLine.Id;

                var statementImport = new BankStatementImportRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    StatementReference = "STMT-2026-12",
                    FingerprintSha256 = new string('a', 64),
                    StatementStartDate = new DateOnly(2026, 12, 1),
                    StatementEndDate = new DateOnly(2026, 12, 31),
                    OpeningBalance = 1000.0000m,
                    ClosingBalance = 1250.0000m,
                    LineCount = 1,
                    ImportedAtUtc = now,
                    ImportedByUserId = 1
                };
                context.BankStatementImports.Add(statementImport);
                context.SaveChanges();
                statementImportId = statementImport.Id;

                var statementLine = new BankStatementLineRecord
                {
                    CompanyId = companyId,
                    BankStatementImportId = statementImportId,
                    LineNumber = 1,
                    BookingDate = new DateOnly(2026, 12, 20),
                    ValueDate = new DateOnly(2026, 12, 20),
                    Description = "Inbound transfer",
                    Reference = "TR-2026-000001",
                    DebitAmount = 0m,
                    CreditAmount = 250.0000m,
                    SignedAmount = 250.0000m,
                    RunningBalance = 1250.0000m,
                    Status = (int)BankStatementLineStatus.Unmatched
                };
                context.BankStatementLines.Add(statementLine);
                context.SaveChanges();
                statementLineId = statementLine.Id;
            }

            // 1. Unique (CompanyId, GlAccountId) on TreasuryAccount rejects duplicate GL account binding.
            AssertDatabaseUpdateRejected(
                connectionString,
                new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BANK-02",
                    Name = "Duplicate GL Binding",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = bankGlAccountId,
                    CurrencyCode = "JOD",
                    OverdraftLimit = 0m,
                    ImprestLimit = 0m,
                    IsActive = true,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 2. CK_ChequeRegister_Dates rejects MaturityDate < IssueDate.
            AssertDatabaseUpdateRejected(
                connectionString,
                new ChequeRegisterRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    Direction = (int)ChequeDirection.Issued,
                    ChequeNumber = "CHQ-0001",
                    IssueDate = new DateOnly(2026, 12, 20),
                    MaturityDate = new DateOnly(2026, 12, 10),
                    Amount = 100.0000m,
                    CurrencyCode = "JOD",
                    Status = (int)ChequeStatus.Registered,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 3. CK_TreasuryTransfer_DistinctAccounts rejects SourceTreasuryAccountId == DestinationTreasuryAccountId.
            AssertDatabaseUpdateRejected(
                connectionString,
                new TreasuryTransferRecord
                {
                    CompanyId = companyId,
                    TransferNumber = "TR-2026-000001",
                    SourceTreasuryAccountId = bankTreasuryAccountId,
                    DestinationTreasuryAccountId = bankTreasuryAccountId,
                    TransferDate = new DateOnly(2026, 12, 20),
                    SourceAmount = 100.0000m,
                    SourceCurrencyCode = "JOD",
                    ExchangeRate = 1.000000000000m,
                    BaseAmount = 100.0000m,
                    Status = (int)TreasuryTransferStatus.Draft,
                    Description = "Self transfer must fail",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 4. CK_BankReconciliation_FinalizedBalanced rejects Status=2 with Difference != 0 or FinalizedAtUtc == null.
            AssertDatabaseUpdateRejected(
                connectionString,
                new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 5.0000m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = DateTimeOffset.UtcNow,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = null,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });

            // 5. Create InProgress reconciliation + match, then finalize cleanly.
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var reconciliation = new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.InProgress,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(reconciliation);
                context.SaveChanges();
                reconciliationId = reconciliation.Id;

                var match = new BankReconciliationMatchRecord
                {
                    CompanyId = companyId,
                    BankReconciliationId = reconciliationId,
                    BankStatementLineId = statementLineId,
                    JournalEntryLineId = journalEntryLineId,
                    MatchedAmount = 250.0000m,
                    MatchEvidence = "Exact reference and amount match",
                    CreatedAtUtc = now
                };
                context.BankReconciliationMatches.Add(match);
                context.SaveChanges();
                matchId = match.Id;
            }

            using (var context = CreateContext(connectionString))
            {
                var reconciliation = context.BankReconciliations.Single(x => x.Id == reconciliationId);
                reconciliation.Status = (int)BankReconciliationStatus.Finalized;
                reconciliation.FinalizedAtUtc = DateTimeOffset.UtcNow;
                reconciliation.FinalizedByUserId = 1;
                reconciliation.UpdatedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // 6. TR_BankReconciliation_ImmutableFinalized (51013) blocks arbitrary UPDATE and DELETE on Finalized rows.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BankReconciliation] SET [BookBalance] = 999.0000 WHERE [Id] = @Id;",
                reconciliationId,
                51013);

            long childlessFinalizedReconciliationId;
            using (var context = CreateContext(connectionString))
            {
                var now = DateTimeOffset.UtcNow;
                var standalone = new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = bankTreasuryAccountId,
                    BankStatementImportId = statementImportId,
                    StatementDate = new DateOnly(2026, 12, 31),
                    BookBalance = 1250.0000m,
                    StatementClosingBalance = 1250.0000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.Finalized,
                    FinalizedAtUtc = now,
                    FinalizedByUserId = 1,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(standalone);
                context.SaveChanges();
                childlessFinalizedReconciliationId = standalone.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BankReconciliation] WHERE [Id] = @Id;",
                childlessFinalizedReconciliationId,
                51013);

            // 7. TR_BankReconciliationMatch_ImmutableFinalized (51014) blocks UPDATE and DELETE when parent reconciliation is Finalized.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BankReconciliationMatch] SET [MatchEvidence] = N'Tampered' WHERE [Id] = @Id;",
                matchId,
                51014);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BankReconciliationMatch] WHERE [Id] = @Id;",
                matchId,
                51014);

            // 8. Governed Finalized (2) -> Reversed (3) transition with business columns unchanged succeeds.
            using (var context = CreateContext(connectionString))
            {
                var reconciliation = context.BankReconciliations.Single(x => x.Id == reconciliationId);
                reconciliation.Status = (int)BankReconciliationStatus.Reversed;
                reconciliation.UpdatedAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ForeignCurrencyTransferAtDifferentRatePostsBalancedThreeLineJournalWithRealizedFxGainAndLoss()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowTrsFxGainLoss_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long usdBankGlId;
            long jodBankGlId;
            long fxGainLossGlId;
            long usdTreasuryAccountId;
            long jodTreasuryAccountId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "TRSFX",
                    NameEn = "Treasury FX Realized Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "trs-fx-user",
                    DisplayName = "Treasury FX User",
                    PasswordHash = "hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                context.CurrencyMasters.AddRange(
                    new CurrencyMaster { CompanyId = companyId, Code = "JOD", Scale = 3, IsActive = true },
                    new CurrencyMaster { CompanyId = companyId, Code = "USD", Scale = 2, IsActive = true });
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var fy = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fy);
                await context.SaveChangesAsync(cancellationToken);

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fy.Id,
                    PeriodNo = 6,
                    Name = "June 2026",
                    StartDate = new DateOnly(2026, 6, 1),
                    EndDate = new DateOnly(2026, 6, 30),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);

                var usdBankGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1113",
                    NameEn = "USD Bank",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsBankAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var jodBankGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1111",
                    NameEn = "JOD Bank",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsBankAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var equityGl = new Account
                {
                    CompanyId = companyId,
                    Code = "3100",
                    NameEn = "Opening Equity",
                    AccountClass = (byte)AccountClass.Equity,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var fxGainLossGl = new Account
                {
                    CompanyId = companyId,
                    Code = "4791",
                    NameEn = "Realized FX Gain Loss",
                    AccountClass = (byte)AccountClass.Revenue,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(usdBankGl, jodBankGl, equityGl, fxGainLossGl);
                await context.SaveChangesAsync(cancellationToken);

                usdBankGlId = usdBankGl.Id;
                jodBankGlId = jodBankGl.Id;
                fxGainLossGlId = fxGainLossGl.Id;

                var now = DateTimeOffset.UtcNow;
                var usdTreasury = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BNK-USD",
                    Name = "USD Bank Account",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = usdBankGlId,
                    CurrencyCode = "USD",
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                var jodTreasury = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BNK-JOD",
                    Name = "JOD Bank Account",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = jodBankGlId,
                    CurrencyCode = "JOD",
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.TreasuryAccounts.AddRange(usdTreasury, jodTreasury);

                var openingJournal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = "OPN-2026-000001",
                    JournalType = (byte)JournalType.General,
                    DocumentDate = new DateOnly(2026, 6, 1),
                    PostingDate = new DateOnly(2026, 6, 1),
                    FiscalYearId = fy.Id,
                    AccountingPeriodId = period.Id,
                    Description = "Opening USD bank funding",
                    Status = (byte)JournalStatus.Draft,
                    TotalDebit = 0m,
                    TotalCredit = 0m,
                    CreatedByUserId = userId,
                    CreatedAtUtc = DateTime.UtcNow,
                    PostedByUserId = null,
                    PostedAtUtc = null
                };
                context.JournalEntries.Add(openingJournal);
                await context.SaveChangesAsync(cancellationToken);

                var openingDebit = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = openingJournal.Id,
                    LineNo = 1,
                    AccountId = usdBankGlId,
                    Debit = 700.000m,
                    Credit = 0m,
                    Description = "Opening USD funding",
                    CreatedAtUtc = DateTime.UtcNow
                };
                var openingCredit = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = openingJournal.Id,
                    LineNo = 2,
                    AccountId = equityGl.Id,
                    Debit = 0m,
                    Credit = 700.000m,
                    Description = "Opening USD funding",
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntryLines.AddRange(openingDebit, openingCredit);
                await context.SaveChangesAsync(cancellationToken);

                openingJournal.Status = (byte)JournalStatus.Posted;
                openingJournal.TotalDebit = 700.000m;
                openingJournal.TotalCredit = 700.000m;
                openingJournal.PostedByUserId = userId;
                openingJournal.PostedAtUtc = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken);

                context.JournalLineCurrencyFacts.Add(new JournalLineCurrencyFact
                {
                    CompanyId = companyId,
                    JournalEntryLineId = openingDebit.Id,
                    TransactionCurrencyCode = "USD",
                    TransactionAmount = 1000.00m,
                    BaseCurrencyCode = "JOD",
                    Rate = 0.700m,
                    RateEffectiveDate = new DateOnly(2026, 6, 1),
                    RateSource = "Opening",
                    CreatedAtUtc = DateTime.UtcNow
                });
                await context.SaveChangesAsync(cancellationToken);

                usdTreasuryAccountId = usdTreasury.Id;
                jodTreasuryAccountId = jodTreasury.Id;
            }

            var store = new EfTreasuryStore(connectionString);
            var service = new TreasuryService(store);
            var actor = new TreasuryActor(
                userId,
                companyId,
                new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.TreasuryPost },
                "LOCALDB-TEST");

            // 1. Missing FxGainLossAccountId when rate differs from carrying book rate (0.720 vs 0.700) must fail closed
            var missingFxAccountEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
                service.PostTransferAsync(
                    actor,
                    new PostTreasuryTransferCommand(
                        Guid.NewGuid(),
                        usdTreasuryAccountId,
                        jodTreasuryAccountId,
                        new DateOnly(2026, 6, 10),
                        500.00m,
                        0.720m,
                        "USD to JOD without FX gain/loss account"),
                    cancellationToken));
            Assert.Equal(TreasuryService.FxGainLossAccountRequiredErrorCode, missingFxAccountEx.ErrorCode);

            // 2. Transfer 500 USD @ 0.720 (carrying = 350.000, transfer = 360.000 => +10.000 Realized FX Gain)
            var gainTransfer = await service.PostTransferAsync(
                actor,
                new PostTreasuryTransferCommand(
                    Guid.NewGuid(),
                    usdTreasuryAccountId,
                    jodTreasuryAccountId,
                    new DateOnly(2026, 6, 10),
                    500.00m,
                    0.720m,
                    "USD to JOD realized gain transfer",
                    FxGainLossAccountId: fxGainLossGlId),
                cancellationToken);

            await using (var verify = CreateContext(connectionString))
            {
                var gainLines = await verify.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.CompanyId == companyId && l.JournalEntryId == gainTransfer.JournalEntryId)
                    .OrderBy(l => l.LineNo)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(3, gainLines.Length);
                Assert.Equal(gainLines.Sum(l => l.Debit), gainLines.Sum(l => l.Credit));
                Assert.Equal(jodBankGlId, gainLines[0].AccountId);
                Assert.Equal(360.000m, gainLines[0].Debit);
                Assert.Equal(usdBankGlId, gainLines[1].AccountId);
                Assert.Equal(350.000m, gainLines[1].Credit);
                Assert.Equal(fxGainLossGlId, gainLines[2].AccountId);
                Assert.Equal(10.000m, gainLines[2].Credit);
            }

            // 3. Transfer remaining 500 USD @ 0.680 (carrying = 350.000, transfer = 340.000 => -10.000 Realized FX Loss)
            var lossTransfer = await service.PostTransferAsync(
                actor,
                new PostTreasuryTransferCommand(
                    Guid.NewGuid(),
                    usdTreasuryAccountId,
                    jodTreasuryAccountId,
                    new DateOnly(2026, 6, 12),
                    500.00m,
                    0.680m,
                    "USD to JOD realized loss transfer",
                    FxGainLossAccountId: fxGainLossGlId),
                cancellationToken);

            await using (var verify = CreateContext(connectionString))
            {
                var lossLines = await verify.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.CompanyId == companyId && l.JournalEntryId == lossTransfer.JournalEntryId)
                    .OrderBy(l => l.LineNo)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(3, lossLines.Length);
                Assert.Equal(lossLines.Sum(l => l.Debit), lossLines.Sum(l => l.Credit));
                Assert.Equal(jodBankGlId, lossLines[0].AccountId);
                Assert.Equal(340.000m, lossLines[0].Debit);
                Assert.Equal(usdBankGlId, lossLines[1].AccountId);
                Assert.Equal(350.000m, lossLines[1].Credit);
                Assert.Equal(fxGainLossGlId, lossLines[2].AccountId);
                Assert.Equal(10.000m, lossLines[2].Debit);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static int TableExistsInAcctSchema(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'acct' AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int TriggerExists(string connectionString, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.triggers WHERE name = @TriggerName;",
            connection);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for treasury persistence tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
        return builder.ConnectionString;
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
