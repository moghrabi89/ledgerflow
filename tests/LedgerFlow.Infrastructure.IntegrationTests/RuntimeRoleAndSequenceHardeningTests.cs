using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class RuntimeRoleAndSequenceHardeningTests
{
    private const int ExpectedMigrationCount = 39;

    [Fact]
    public async Task RuntimeRoleCanQueryAndMutateRuntimeSchemasWhileAuditEventRemainsAppendOnly()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowRuntimeRole_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long fiscalYearId;
            long periodId;
            long accountId;
            long auditEventId;

            await using (var setupContext = CreateContext(connectionString))
            {
                await setupContext.Database.MigrateAsync(cancellationToken);

                var now = DateTime.UtcNow;
                var company = new Company
                {
                    Code = "RTROLE",
                    NameEn = "Runtime Role Verification Co.",
                    NameAr = "شركة التحقق من صلاحيات الدور",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                setupContext.Companies.Add(company);
                await setupContext.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "rtrole.operator",
                    DisplayName = "Runtime Role Operator",
                    PasswordHash = "HASH",
                    IsActive = true,
                    CreatedAtUtc = now
                };
                setupContext.Users.Add(user);
                await setupContext.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = now
                };
                setupContext.FiscalYears.Add(fiscalYear);
                await setupContext.SaveChangesAsync(cancellationToken);
                fiscalYearId = fiscalYear.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 1,
                    Name = "January 2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 1, 31),
                    Status = 0
                };
                setupContext.AccountingPeriods.Add(period);
                await setupContext.SaveChangesAsync(cancellationToken);
                periodId = period.Id;

                var account = new Account
                {
                    CompanyId = companyId,
                    Code = "1010",
                    NameEn = "Cash on Hand",
                    NameAr = "الصندوق",
                    AccountClass = 1,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedByUserId = userId,
                    CreatedAtUtc = now
                };
                setupContext.Accounts.Add(account);
                await setupContext.SaveChangesAsync(cancellationToken);
                accountId = account.Id;

                var auditEvent = new AuditEvent
                {
                    CompanyId = companyId,
                    EventType = "RUNTIME_ROLE_SEED",
                    EntityType = "Company",
                    EntityId = companyId,
                    OccurredAtUtc = now,
                    CorrelationId = Guid.NewGuid(),
                    AfterJson = "{\"probe\":true}"
                };
                setupContext.AuditEvents.Add(auditEvent);
                await setupContext.SaveChangesAsync(cancellationToken);
                auditEventId = auditEvent.Id;
            }

            await using var probeConnection = new SqlConnection(connectionString);
            await probeConnection.OpenAsync(cancellationToken);

            await ExecuteNonQueryAsync(
                probeConnection,
                """
                CREATE USER [ledgerflow_app_probe] WITHOUT LOGIN;
                ALTER ROLE [ledgerflow_app] ADD MEMBER [ledgerflow_app_probe];
                EXECUTE AS USER = 'ledgerflow_app_probe';
                """,
                cancellationToken);

            try
            {
                Assert.Equal(
                    ExpectedMigrationCount,
                    await ExecuteScalarIntAsync(
                        probeConnection,
                        "SELECT COUNT(*) FROM [dbo].[__EFMigrationsHistory];",
                        cancellationToken));

                Assert.Equal(
                    0,
                    await ExecuteScalarIntAsync(
                        probeConnection,
                        "SELECT COUNT(*) FROM [wf].[Workflow];",
                        cancellationToken));

                Assert.Equal(
                    0,
                    await ExecuteScalarIntAsync(
                        probeConnection,
                        "SELECT COUNT(*) FROM [privacy].[RetentionPolicy];",
                        cancellationToken));

                Assert.Equal(
                    0,
                    await ExecuteScalarIntAsync(
                        probeConnection,
                        "SELECT COUNT(*) FROM [docs].[Evidence];",
                        cancellationToken));

                Assert.Equal(
                    0,
                    await ExecuteScalarIntAsync(
                        probeConnection,
                        "SELECT COUNT(*) FROM [integration].[OutboxMessage];",
                        cancellationToken));

                await using (var appContext = CreateContext(probeConnection))
                {
                    var now = DateTime.UtcNow;

                    var policy = new WorkflowPolicy
                    {
                        CompanyId = companyId,
                        PolicyKey = "WF-RUNTIME-ROLE-TEST",
                        SubjectType = "ManualJournal",
                        EffectiveFromUtc = now.AddMinutes(-5),
                        IsActive = true,
                        CreatedByUserId = userId,
                        CreatedAtUtc = now
                    };
                    appContext.WorkflowPolicies.Add(policy);
                    await appContext.SaveChangesAsync(cancellationToken);

                    policy.IsActive = false;
                    policy.UpdatedByUserId = userId;
                    policy.UpdatedAtUtc = now.AddSeconds(1);
                    await appContext.SaveChangesAsync(cancellationToken);

                    var journalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                        appContext,
                        companyId,
                        fiscalYearId,
                        FinancialDocumentType.ManualJournal,
                        "J",
                        cancellationToken);

                    var journal = new JournalEntry
                    {
                        CompanyId = companyId,
                        JournalNo = journalNo,
                        JournalType = 1,
                        DocumentDate = new DateOnly(2026, 1, 15),
                        PostingDate = new DateOnly(2026, 1, 15),
                        FiscalYearId = fiscalYearId,
                        AccountingPeriodId = periodId,
                        Description = "Runtime role journal posting check",
                        Status = 0,
                        TotalDebit = 25.000m,
                        TotalCredit = 25.000m,
                        CreatedByUserId = userId,
                        CreatedAtUtc = now
                    };
                    appContext.JournalEntries.Add(journal);
                    await appContext.SaveChangesAsync(cancellationToken);

                    appContext.JournalEntryLines.AddRange(
                        new JournalEntryLine
                        {
                            CompanyId = companyId,
                            JournalEntryId = journal.Id,
                            LineNo = 1,
                            AccountId = accountId,
                            Debit = 25.000m,
                            Credit = 0m,
                            Description = "Debit line",
                            CreatedAtUtc = now
                        },
                        new JournalEntryLine
                        {
                            CompanyId = companyId,
                            JournalEntryId = journal.Id,
                            LineNo = 2,
                            AccountId = accountId,
                            Debit = 0m,
                            Credit = 25.000m,
                            Description = "Credit line",
                            CreatedAtUtc = now
                        });
                    await appContext.SaveChangesAsync(cancellationToken);

                    journal.Status = 1;
                    journal.PostedByUserId = userId;
                    journal.PostedAtUtc = now;
                    await appContext.SaveChangesAsync(cancellationToken);
                }

                await Assert.ThrowsAsync<SqlException>(async () =>
                {
                    await using var updateCmd = new SqlCommand(
                        "UPDATE [audit].[AuditEvent] SET [EventType] = N'TAMPERED' WHERE [Id] = @Id;",
                        probeConnection);
                    updateCmd.Parameters.AddWithValue("@Id", auditEventId);
                    await updateCmd.ExecuteNonQueryAsync(cancellationToken);
                });

                await Assert.ThrowsAsync<SqlException>(async () =>
                {
                    await using var deleteCmd = new SqlCommand(
                        "DELETE FROM [audit].[AuditEvent] WHERE [Id] = @Id;",
                        probeConnection);
                    deleteCmd.Parameters.AddWithValue("@Id", auditEventId);
                    await deleteCmd.ExecuteNonQueryAsync(cancellationToken);
                });
            }
            finally
            {
                await ExecuteNonQueryAsync(probeConnection, "REVERT;", cancellationToken);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DocumentSequenceAllocationSeparatesDistinctPrefixesWithinSharedDocumentTypes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowSeqHardening_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using var context = CreateContext(connectionString);
            await context.Database.MigrateAsync(cancellationToken);

            var company = new Company
            {
                Code = "SEQTEST",
                NameEn = "Sequence Hardening Co.",
                NameAr = "شركة اختبار التسلسل",
                BaseCurrencyCode = "JOD",
                CurrencyScale = 3,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.Companies.Add(company);
            await context.SaveChangesAsync(cancellationToken);

            var fiscalYear = new FiscalYear
            {
                CompanyId = company.Id,
                Code = "FY2026",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = 0,
                IsCurrent = true,
                CreatedAtUtc = DateTime.UtcNow
            };
            context.FiscalYears.Add(fiscalYear);
            await context.SaveChangesAsync(cancellationToken);

            var scenarios = new (FinancialDocumentType DocumentType, string Prefix)[]
            {
                (FinancialDocumentType.TaxDocument, "WHT"),
                (FinancialDocumentType.TaxDocument, "CIT"),
                (FinancialDocumentType.TaxDocument, "TAX"),
                (FinancialDocumentType.InventoryAdjustment, "ADJ"),
                (FinancialDocumentType.InventoryAdjustment, "NRV"),
                (FinancialDocumentType.FixedAssetAdjustment, "FAA"),
                (FinancialDocumentType.FixedAssetAdjustment, "FAR"),
                (FinancialDocumentType.FixedAssetAdjustment, "FRV"),
                (FinancialDocumentType.TreasuryAdjustment, "PCR"),
                (FinancialDocumentType.TreasuryAdjustment, "BCH")
            };

            foreach (var (documentType, prefix) in scenarios)
            {
                var first = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                    context,
                    company.Id,
                    fiscalYear.Id,
                    documentType,
                    prefix,
                    cancellationToken);

                Assert.Equal($"{prefix}-2026-000001", first);
            }

            foreach (var (documentType, prefix) in scenarios)
            {
                var second = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                    context,
                    company.Id,
                    fiscalYear.Id,
                    documentType,
                    prefix,
                    cancellationToken);

                Assert.Equal($"{prefix}-2026-000002", second);
            }

            var sequenceCount = await context.DocumentSequences
                .AsNoTracking()
                .CountAsync(
                    s => s.CompanyId == company.Id && s.FiscalYearId == fiscalYear.Id,
                    cancellationToken);

            Assert.Equal(scenarios.Length, sequenceCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static LedgerFlowDbContext CreateContext(SqlConnection openConnection)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(openConnection)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for SQL Server persistence integration tests.")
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

    private static async Task ExecuteNonQueryAsync(
        SqlConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(commandText, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> ExecuteScalarIntAsync(
        SqlConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(commandText, connection);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
    }
}
