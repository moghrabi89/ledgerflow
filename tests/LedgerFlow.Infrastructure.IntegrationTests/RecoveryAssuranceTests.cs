using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class RecoveryAssuranceTests
{
    private const string InitialMigrationId = "20261206102910_InitialLedgerSchema";
    private const string IntegrityMigrationId = "20261206110000_AddPersistenceIntegrityGuards";
    private const string DimensionMigrationId = "20261208133015_AddOrganizationalDimensions";
    private const string WorkflowMigrationId = "20261208192309_AddWorkflowApprovalFoundation";
    private const string PartyApprovalMigrationId = "20261208205848_AddPartyApprovalState";
    private const string PrivacyGovernanceMigrationId = "20261209174500_AddPrivacyGovernancePersistence";
    private const string PrivacySubjectRequestMigrationId = "20261209190000_AddPrivacySubjectRequestWorkflow";
    private const string PrivacyProcessingGovernanceMigrationId = "20261209193000_AddPrivacyProcessingGovernanceRegistry";

    [Fact]
    public async Task FullBackupRestoresToIsolatedDatabaseAndPassesLedgerDiagnostics()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var backupDirectory = RequiredBackupDirectory();
        var sourceDatabase = $"LedgerFlowRecoverySource_{Guid.NewGuid():N}";
        var restoredDatabase = $"LedgerFlowRecoveryRestored_{Guid.NewGuid():N}";
        var sourceConnectionString = WithDatabase(masterConnectionString, sourceDatabase);
        var restoredConnectionString = WithDatabase(masterConnectionString, restoredDatabase);
        var backupPath = CombineServerPath(
            backupDirectory,
            $"ledgerflow-recovery-{Guid.NewGuid():N}.bak");

        long companyId;
        Guid commandId;
        byte[] commandHash;

        try
        {
            (companyId, commandId, commandHash) =
                await SeedRecoveryFixtureAsync(sourceConnectionString, cancellationToken);

            await BackupAndVerifyAsync(
                masterConnectionString,
                sourceDatabase,
                backupPath,
                cancellationToken);

            await RestoreToIsolatedDatabaseAsync(
                masterConnectionString,
                restoredDatabase,
                backupPath,
                backupDirectory,
                cancellationToken);

            Assert.NotEqual(
                ExecuteScalarInt(sourceConnectionString, "SELECT DB_ID();"),
                ExecuteScalarInt(restoredConnectionString, "SELECT DB_ID();"));

            var readiness = await new EfSystemReadinessProbe(restoredConnectionString)
                .CheckAsync(cancellationToken);

            Assert.True(readiness.DatabaseReachable);
            Assert.True(readiness.SchemaCompatible);
            Assert.Equal(readiness.ExpectedSchemaVersion, readiness.AppliedSchemaVersion);

            await VerifyIntegrityDiagnosticsAsync(restoredConnectionString, cancellationToken);
            await VerifyAccountingReconciliationAsync(
                restoredConnectionString,
                companyId,
                cancellationToken);
            await VerifyCommandExecutionIntegrityAsync(
                restoredConnectionString,
                companyId,
                commandId,
                commandHash,
                cancellationToken);

            await using var restoredContext = CreateContext(restoredConnectionString);
            var restoredCompany = await restoredContext.Companies
                .AsNoTracking()
                .SingleAsync(item => item.Id == companyId, cancellationToken);

            Assert.Equal("شركة استعادة دفتر", restoredCompany.NameAr);
            Assert.Equal("JOD", restoredCompany.BaseCurrencyCode);
            Assert.Equal((byte)3, restoredCompany.CurrencyScale);

            var restoredJournal = await restoredContext.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.CompanyId == companyId, cancellationToken);
            Assert.Equal(175.000m, restoredJournal.TotalDebit);
            Assert.Equal(175.000m, restoredJournal.TotalCredit);
        }
        finally
        {
            DropDatabase(masterConnectionString, restoredDatabase);
            DropDatabase(masterConnectionString, sourceDatabase);
        }
    }

    [Fact]
    public async Task PreMigrationBackupSupportsUpgradeValidationAndRollbackRestore()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var backupDirectory = RequiredBackupDirectory();
        var sourceDatabase = $"LedgerFlowMigrationSource_{Guid.NewGuid():N}";
        var rollbackDatabase = $"LedgerFlowMigrationRollback_{Guid.NewGuid():N}";
        var sourceConnectionString = WithDatabase(masterConnectionString, sourceDatabase);
        var rollbackConnectionString = WithDatabase(masterConnectionString, rollbackDatabase);
        var backupPath = CombineServerPath(
            backupDirectory,
            $"ledgerflow-premigration-{Guid.NewGuid():N}.bak");

        long companyId;
        Guid commandId;
        byte[] commandHash;

        try
        {
            (companyId, commandId, commandHash) =
                await SeedPreMigrationFixtureAsync(sourceConnectionString, cancellationToken);

            VerifyMigrationHistory(
                sourceConnectionString,
                expectedCount: 2,
                expectedLatestMigration: IntegrityMigrationId);

            await BackupAndVerifyAsync(
                masterConnectionString,
                sourceDatabase,
                backupPath,
                cancellationToken,
                copyOnly: true);

            await VerifyCopyOnlyBackupAsync(
                masterConnectionString,
                sourceDatabase,
                backupPath,
                cancellationToken);

            await using (var upgradeContext = CreateContext(sourceConnectionString))
            {
                await upgradeContext.Database.MigrateAsync(cancellationToken);
            }

            VerifyMigrationHistory(
                sourceConnectionString,
                expectedCount: 8,
                expectedLatestMigration: PrivacyProcessingGovernanceMigrationId);
            Assert.Equal(1, IntegrityTriggerCount(sourceConnectionString));

            var upgradedReadiness = await new EfSystemReadinessProbe(sourceConnectionString)
                .CheckAsync(cancellationToken);
            Assert.True(upgradedReadiness.DatabaseReachable);
            Assert.True(upgradedReadiness.SchemaCompatible);
            Assert.Equal(PrivacyProcessingGovernanceMigrationId, upgradedReadiness.AppliedSchemaVersion);

            await VerifyIntegrityDiagnosticsAsync(sourceConnectionString, cancellationToken);
            await VerifySimpleLedgerApplicationReadAsync(
                sourceConnectionString,
                companyId,
                cancellationToken);
            await VerifyCommandExecutionIntegrityAsync(
                sourceConnectionString,
                companyId,
                commandId,
                commandHash,
                cancellationToken,
                expectedCommandType: "MigrationRehearsalProbe");

            await RestoreToIsolatedDatabaseAsync(
                masterConnectionString,
                rollbackDatabase,
                backupPath,
                backupDirectory,
                cancellationToken);

            VerifyMigrationHistory(
                rollbackConnectionString,
                expectedCount: 2,
                expectedLatestMigration: IntegrityMigrationId);
            Assert.Equal(1, IntegrityTriggerCount(rollbackConnectionString));

            var rollbackReadiness = await new EfSystemReadinessProbe(rollbackConnectionString)
                .CheckAsync(cancellationToken);
            Assert.True(rollbackReadiness.DatabaseReachable);
            Assert.False(rollbackReadiness.SchemaCompatible);
            Assert.Equal(PrivacyProcessingGovernanceMigrationId, rollbackReadiness.ExpectedSchemaVersion);
            Assert.Equal(IntegrityMigrationId, rollbackReadiness.AppliedSchemaVersion);

            await VerifyIntegrityDiagnosticsAsync(rollbackConnectionString, cancellationToken);
            await VerifySimpleLedgerApplicationReadAsync(
                rollbackConnectionString,
                companyId,
                cancellationToken);
            await VerifyCommandExecutionIntegrityAsync(
                rollbackConnectionString,
                companyId,
                commandId,
                commandHash,
                cancellationToken,
                expectedCommandType: "MigrationRehearsalProbe");
        }
        finally
        {
            DropDatabase(masterConnectionString, rollbackDatabase);
            DropDatabase(masterConnectionString, sourceDatabase);
        }
    }

    private static async Task<(long CompanyId, Guid CommandId, byte[] CommandHash)>
        SeedPreMigrationFixtureAsync(
            string connectionString,
            CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        context.GetService<IMigrator>().Migrate(IntegrityMigrationId);

        var now = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

        var company = new Company
        {
            Code = "MIGRATION",
            NameEn = "Migration Rehearsal Company",
            NameAr = "شركة بروفة الترحيل",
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
            Username = "migration-operator",
            DisplayName = "Migration Operator",
            PasswordHash = "integration-test-hash",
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
            Status = 0,
            IsCurrent = true,
            CreatedAtUtc = now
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

        var debitAccount = NewAccount(
            company.Id,
            user.Id,
            "5100-MIG",
            "Migration Expense",
            "مصروف الترحيل",
            AccountClass.Expense,
            "D",
            false,
            PartyRoleRequirement.None,
            ControlAccountType.None,
            now);
        var creditAccount = NewAccount(
            company.Id,
            user.Id,
            "2200-MIG",
            "Migration Liability",
            "التزام الترحيل",
            AccountClass.Liability,
            "C",
            false,
            PartyRoleRequirement.None,
            ControlAccountType.None,
            now);

        context.AccountingPeriods.Add(period);
        context.Accounts.AddRange(debitAccount, creditAccount);
        await context.SaveChangesAsync(cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = company.Id,
            JournalNo = "JV-2026-008888",
            JournalType = (byte)JournalType.General,
            DocumentDate = new DateOnly(2026, 12, 7),
            PostingDate = new DateOnly(2026, 12, 7),
            FiscalYearId = fiscalYear.Id,
            AccountingPeriodId = period.Id,
            Description = "Migration rehearsal fixture",
            Status = (byte)JournalStatus.Posted,
            TotalDebit = 50.000m,
            TotalCredit = 50.000m,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now,
            PostedByUserId = user.Id,
            PostedAtUtc = now
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        await InsertLegacyJournalLineAsync(
            context,
            company.Id,
            journal.Id,
            1,
            debitAccount.Id,
            50.000m,
            0m,
            "Migration rehearsal debit",
            now,
            cancellationToken);
        await InsertLegacyJournalLineAsync(
            context,
            company.Id,
            journal.Id,
            2,
            creditAccount.Id,
            0m,
            50.000m,
            "Migration rehearsal credit",
            now,
            cancellationToken);

        var commandId = Guid.Parse("4d164f40-1350-4fe6-a97b-94fb770ec002");
        var commandHash = Enumerable.Range(33, 32).Select(value => (byte)value).ToArray();

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = company.Id,
            CommandId = commandId,
            CommandType = "MigrationRehearsalProbe",
            TargetEntityType = "JournalEntry",
            TargetEntityId = journal.Id,
            RequestHash = commandHash,
            Status = 1,
            ResultPayloadJson = "{\"journalNo\":\"JV-2026-008888\"}",
            CreatedByUserId = user.Id,
            CreatedAtUtc = now,
            CompletedAtUtc = now
        });

        await context.SaveChangesAsync(cancellationToken);

        return (company.Id, commandId, commandHash);
    }

    private static async Task<(long CompanyId, Guid CommandId, byte[] CommandHash)>
        SeedRecoveryFixtureAsync(
            string connectionString,
            CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var now = new DateTime(2026, 12, 7, 14, 0, 0, DateTimeKind.Utc);

        var company = new Company
        {
            Code = "RECOVERY",
            NameEn = "Ledger Recovery Company",
            NameAr = "شركة استعادة دفتر",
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
            Username = "recovery-operator",
            DisplayName = "Recovery Operator",
            PasswordHash = "integration-test-hash",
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
            Status = 0,
            IsCurrent = true,
            CreatedAtUtc = now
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

        var receivable = NewAccount(
            company.Id,
            user.Id,
            "1100",
            "Accounts Receivable",
            "الذمم المدينة",
            AccountClass.Asset,
            "D",
            true,
            PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsReceivable,
            now);
        var payable = NewAccount(
            company.Id,
            user.Id,
            "2100",
            "Accounts Payable",
            "الذمم الدائنة",
            AccountClass.Liability,
            "C",
            true,
            PartyRoleRequirement.SupplierOrBoth,
            ControlAccountType.AccountsPayable,
            now);
        var revenue = NewAccount(
            company.Id,
            user.Id,
            "4100",
            "Recovery Revenue",
            "إيراد الاستعادة",
            AccountClass.Revenue,
            "C",
            false,
            PartyRoleRequirement.None,
            ControlAccountType.None,
            now);
        var expense = NewAccount(
            company.Id,
            user.Id,
            "5100",
            "Recovery Expense",
            "مصروف الاستعادة",
            AccountClass.Expense,
            "D",
            false,
            PartyRoleRequirement.None,
            ControlAccountType.None,
            now);

        context.Accounts.AddRange(receivable, payable, revenue, expense);
        await context.SaveChangesAsync(cancellationToken);

        var customer = new Party
        {
            CompanyId = company.Id,
            PartyCode = "C-RECOVERY",
            PartyType = (byte)PartyType.Customer,
            NameEn = "Recovery Customer",
            NameAr = "عميل الاستعادة",
            DefaultReceivableAccountId = receivable.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now
        };
        var supplier = new Party
        {
            CompanyId = company.Id,
            PartyCode = "S-RECOVERY",
            PartyType = (byte)PartyType.Supplier,
            NameEn = "Recovery Supplier",
            NameAr = "مورد الاستعادة",
            DefaultPayableAccountId = payable.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now
        };

        context.Parties.AddRange(customer, supplier);
        await context.SaveChangesAsync(cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = company.Id,
            JournalNo = "JV-2026-009999",
            JournalType = (byte)JournalType.General,
            DocumentDate = new DateOnly(2026, 12, 7),
            PostingDate = new DateOnly(2026, 12, 7),
            FiscalYearId = fiscalYear.Id,
            AccountingPeriodId = period.Id,
            Description = "Recovery assurance fixture",
            Status = (byte)JournalStatus.Posted,
            TotalDebit = 175.000m,
            TotalCredit = 175.000m,
            CreatedByUserId = user.Id,
            CreatedAtUtc = now,
            PostedByUserId = user.Id,
            PostedAtUtc = now
        };

        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            NewLine(company.Id, journal.Id, 1, receivable.Id, customer.Id, 100.000m, 0m, "Customer balance", now),
            NewLine(company.Id, journal.Id, 2, revenue.Id, null, 0m, 100.000m, "Revenue", now),
            NewLine(company.Id, journal.Id, 3, expense.Id, null, 75.000m, 0m, "Expense", now),
            NewLine(company.Id, journal.Id, 4, payable.Id, supplier.Id, 0m, 75.000m, "Supplier balance", now));

        var commandId = Guid.Parse("4d164f40-1350-4fe6-a97b-94fb770ec001");
        var commandHash = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();

        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = company.Id,
            CommandId = commandId,
            CommandType = "RecoveryAssuranceProbe",
            TargetEntityType = "JournalEntry",
            TargetEntityId = journal.Id,
            RequestHash = commandHash,
            Status = 1,
            ResultPayloadJson = "{\"journalNo\":\"JV-2026-009999\"}",
            CreatedByUserId = user.Id,
            CreatedAtUtc = now,
            CompletedAtUtc = now
        });

        await context.SaveChangesAsync(cancellationToken);

        return (company.Id, commandId, commandHash);
    }

    private static async Task InsertLegacyJournalLineAsync(
        LedgerFlowDbContext context,
        long companyId,
        long journalEntryId,
        int lineNo,
        long accountId,
        decimal debit,
        decimal credit,
        string description,
        DateTime createdAtUtc,
        CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO [acct].[JournalEntryLine]
                ([CompanyId], [JournalEntryId], [LineNo], [AccountId], [PartyId],
                 [SourceVoucherLineId], [Debit], [Credit], [Description], [ReferenceNo], [CreatedAtUtc])
            VALUES
                ({companyId}, {journalEntryId}, {lineNo}, {accountId}, NULL,
                 NULL, {debit}, {credit}, {description}, NULL, {createdAtUtc});
            """,
            cancellationToken);
    }

    private static Account NewAccount(
        long companyId,
        long userId,
        string code,
        string nameEn,
        string nameAr,
        AccountClass accountClass,
        string normalBalance,
        bool requiresParty,
        PartyRoleRequirement partyRole,
        ControlAccountType controlType,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameAr,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = requiresParty,
            PartyRoleRequirement = (byte)partyRole,
            IsControlAccount = controlType != ControlAccountType.None,
            ControlAccountType = (byte)controlType,
            CreatedByUserId = userId,
            CreatedAtUtc = now
        };

    private static JournalEntryLine NewLine(
        long companyId,
        long journalId,
        int lineNo,
        long accountId,
        long? partyId,
        decimal debit,
        decimal credit,
        string description,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryId = journalId,
            LineNo = lineNo,
            AccountId = accountId,
            PartyId = partyId,
            Debit = debit,
            Credit = credit,
            Description = description,
            CreatedAtUtc = now
        };

    private static async Task BackupAndVerifyAsync(
        string masterConnectionString,
        string sourceDatabase,
        string backupPath,
        CancellationToken cancellationToken,
        bool copyOnly = false)
    {
        var backupOptions = copyOnly
            ? "CHECKSUM, INIT, STATS = 5, COPY_ONLY"
            : "CHECKSUM, INIT, STATS = 5";

        var sql = $"""
            BACKUP DATABASE {QuoteSqlIdentifier(sourceDatabase)}
            TO DISK = {QuoteSqlUnicodeLiteral(backupPath)}
            WITH {backupOptions};

            RESTORE VERIFYONLY
            FROM DISK = {QuoteSqlUnicodeLiteral(backupPath)}
            WITH CHECKSUM;
            """;

        await ExecuteNonQueryAsync(
            masterConnectionString,
            sql,
            commandTimeoutSeconds: 180,
            cancellationToken);
    }

    private static async Task RestoreToIsolatedDatabaseAsync(
        string masterConnectionString,
        string restoredDatabase,
        string backupPath,
        string fallbackDataDirectory,
        CancellationToken cancellationToken)
    {
        var files = await ReadBackupFilesAsync(
            masterConnectionString,
            backupPath,
            cancellationToken);

        var dataDirectory = await ReadServerPathAsync(
            masterConnectionString,
            "InstanceDefaultDataPath",
            fallbackDataDirectory,
            cancellationToken);
        var logDirectory = await ReadServerPathAsync(
            masterConnectionString,
            "InstanceDefaultLogPath",
            dataDirectory,
            cancellationToken);

        var restoredDataPath = CombineServerPath(dataDirectory, $"{restoredDatabase}.mdf");
        var restoredLogPath = CombineServerPath(logDirectory, $"{restoredDatabase}_log.ldf");

        var restoreSql = $"""
            RESTORE DATABASE {QuoteSqlIdentifier(restoredDatabase)}
            FROM DISK = {QuoteSqlUnicodeLiteral(backupPath)}
            WITH
                MOVE {QuoteSqlUnicodeLiteral(files.DataLogicalName)} TO {QuoteSqlUnicodeLiteral(restoredDataPath)},
                MOVE {QuoteSqlUnicodeLiteral(files.LogLogicalName)} TO {QuoteSqlUnicodeLiteral(restoredLogPath)},
                RECOVERY;
            """;

        await ExecuteNonQueryAsync(
            masterConnectionString,
            restoreSql,
            commandTimeoutSeconds: 180,
            cancellationToken);

        await ExecuteNonQueryAsync(
            masterConnectionString,
            $"DBCC CHECKDB ({QuoteSqlUnicodeLiteral(restoredDatabase)}) WITH NO_INFOMSGS, ALL_ERRORMSGS;",
            commandTimeoutSeconds: 180,
            cancellationToken);
    }

    private static async Task<(string DataLogicalName, string LogLogicalName)>
        ReadBackupFilesAsync(
            string masterConnectionString,
            string backupPath,
            CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            $"RESTORE FILELISTONLY FROM DISK = {QuoteSqlUnicodeLiteral(backupPath)};",
            connection)
        {
            CommandTimeout = 60
        };

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        string? dataLogicalName = null;
        string? logLogicalName = null;
        var logicalNameOrdinal = reader.GetOrdinal("LogicalName");
        var typeOrdinal = reader.GetOrdinal("Type");

        while (await reader.ReadAsync(cancellationToken))
        {
            var logicalName = reader.GetString(logicalNameOrdinal);
            var type = reader.GetString(typeOrdinal);

            if (string.Equals(type, "D", StringComparison.Ordinal))
            {
                dataLogicalName ??= logicalName;
            }
            else if (string.Equals(type, "L", StringComparison.Ordinal))
            {
                logLogicalName ??= logicalName;
            }
        }

        return (
            dataLogicalName ?? throw new InvalidOperationException("Backup does not contain a data file."),
            logLogicalName ?? throw new InvalidOperationException("Backup does not contain a log file."));
    }

    private static async Task<string> ReadServerPathAsync(
        string masterConnectionString,
        string propertyName,
        string fallbackPath,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            $"SELECT CONVERT(nvarchar(260), SERVERPROPERTY({QuoteSqlUnicodeLiteral(propertyName)}));",
            connection);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is string path && !string.IsNullOrWhiteSpace(path)
            ? path
            : fallbackPath;
    }

    private static async Task VerifyIntegrityDiagnosticsAsync(
        string restoredConnectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(restoredConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(DatabaseIntegrityDiagnostics.SuiteSql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var diagnostics = new Dictionary<string, long>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            diagnostics.Add(reader.GetString(0), reader.GetInt64(1));
        }

        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, item => Assert.Equal(0L, item.Value));
    }

    private static async Task VerifyAccountingReconciliationAsync(
        string restoredConnectionString,
        long companyId,
        CancellationToken cancellationToken)
    {
        var store = new EfPostedJournalReadStore(restoredConnectionString);

        var arRows = await store.ListControlAccountReconciliationAsync(
            companyId,
            ControlAccountType.AccountsReceivable,
            cancellationToken);
        var ar = Assert.Single(arRows);
        Assert.Equal(ar.GeneralLedgerDebit, ar.SubledgerDebit);
        Assert.Equal(ar.GeneralLedgerCredit, ar.SubledgerCredit);
        Assert.Equal(0, ar.InvalidPartyLineCount);

        var apRows = await store.ListControlAccountReconciliationAsync(
            companyId,
            ControlAccountType.AccountsPayable,
            cancellationToken);
        var ap = Assert.Single(apRows);
        Assert.Equal(ap.GeneralLedgerDebit, ap.SubledgerDebit);
        Assert.Equal(ap.GeneralLedgerCredit, ap.SubledgerCredit);
        Assert.Equal(0, ap.InvalidPartyLineCount);

        var trialBalance = await store.ListTrialBalanceAccountsAsync(
            companyId,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            cancellationToken);

        var debit = trialBalance.Sum(row => row.OpeningDebit + row.PeriodDebit);
        var credit = trialBalance.Sum(row => row.OpeningCredit + row.PeriodCredit);

        Assert.Equal(175.000m, debit);
        Assert.Equal(175.000m, credit);
        Assert.Equal(0m, debit - credit);
    }

    private static async Task VerifyCommandExecutionIntegrityAsync(
        string restoredConnectionString,
        long companyId,
        Guid commandId,
        byte[] commandHash,
        CancellationToken cancellationToken,
        string expectedCommandType = "RecoveryAssuranceProbe")
    {
        await using var context = CreateContext(restoredConnectionString);
        var commands = await context.CommandExecutions
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.CommandId == commandId)
            .ToArrayAsync(cancellationToken);

        var command = Assert.Single(commands);
        Assert.Equal(expectedCommandType, command.CommandType);
        Assert.Equal(commandHash, command.RequestHash);
        Assert.Equal((byte)1, command.Status);
        Assert.NotNull(command.CompletedAtUtc);
    }

    private static async Task VerifyCopyOnlyBackupAsync(
        string masterConnectionString,
        string databaseName,
        string backupPath,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            """
            SELECT TOP (1) CAST(bs.[is_copy_only] AS int)
            FROM [msdb].[dbo].[backupset] AS bs
            INNER JOIN [msdb].[dbo].[backupmediafamily] AS bmf
                ON bmf.[media_set_id] = bs.[media_set_id]
            WHERE bs.[database_name] = @DatabaseName
              AND bmf.[physical_device_name] = @BackupPath
            ORDER BY bs.[backup_finish_date] DESC;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.Parameters.AddWithValue("@BackupPath", backupPath);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        Assert.Equal(
            1,
            Convert.ToInt32(
                value,
                System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void VerifyMigrationHistory(
        string connectionString,
        int expectedCount,
        string expectedLatestMigration)
    {
        Assert.Equal(
            expectedCount,
            ExecuteScalarInt(
                connectionString,
                "SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory];"));
        Assert.Equal(
            expectedLatestMigration,
            ExecuteScalarString(
                connectionString,
                "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
    }

    private static int IntegrityTriggerCount(string connectionString) =>
        ExecuteScalarInt(
            connectionString,
            """
            SELECT COUNT(*)
            FROM sys.triggers AS t
            INNER JOIN sys.objects AS o ON o.object_id = t.parent_id
            INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE s.name = N'audit'
              AND o.name = N'AuditEvent'
              AND t.name = N'TR_AuditEvent_AppendOnly';
            """);

    private static async Task VerifySimpleLedgerApplicationReadAsync(
        string connectionString,
        long companyId,
        CancellationToken cancellationToken)
    {
        var store = new EfPostedJournalReadStore(connectionString);

        var lines = await store.ListLinesAsync(
            companyId,
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            null,
            cancellationToken);
        Assert.Equal(2, lines.Count);

        var trialBalance = await store.ListTrialBalanceAccountsAsync(
            companyId,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            cancellationToken);

        Assert.Equal(2, trialBalance.Count);
        Assert.Equal(
            50.000m,
            trialBalance.Sum(row => row.OpeningDebit + row.PeriodDebit));
        Assert.Equal(
            50.000m,
            trialBalance.Sum(row => row.OpeningCredit + row.PeriodCredit));
    }

    private static string ExecuteScalarString(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToString(
                   command.ExecuteScalar(),
                   System.Globalization.CultureInfo.InvariantCulture)
               ?? string.Empty;
    }

    private static async Task ExecuteNonQueryAsync(
        string connectionString,
        string sql,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection)
        {
            CommandTimeout = commandTimeoutSeconds
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(
            command.ExecuteScalar(),
            System.Globalization.CultureInfo.InvariantCulture);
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
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string RequiredBackupDirectory()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_BACKUP_DIRECTORY");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_BACKUP_DIRECTORY must be a SQL Server-service-accessible directory.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static string CombineServerPath(string directory, string fileName)
    {
        var separator = directory.Contains('\\') ? "\\" : "/";
        return directory.TrimEnd('\\', '/') + separator + fileName;
    }

    private static string QuoteSqlIdentifier(string value) =>
        "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static string QuoteSqlUnicodeLiteral(string value) =>
        "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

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
