using System.Text.Json;
using LedgerFlow.Application.Printing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Printing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class OutputDeliveryAuditStoreTests
{
    [Fact]
    public async Task PrintReprintAndPdfAuditAreIdempotentAndDoNotMutateJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOutputAudit_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long journalId;
            byte[] originalRowVersion;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = new Company
                {
                    Code = "OUT",
                    NameEn = "Output Audit Company",
                    NameAr = "شركة تدقيق المخرجات",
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
                    Username = "output-user",
                    DisplayName = "Output User",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);

                var year = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 1,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(year);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = year.Id,
                    PeriodNo = 12,
                    Name = "December 2026",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 1
                };
                context.AccountingPeriods.Add(period);
                await context.SaveChangesAsync(cancellationToken);

                var journal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = "JV-2026-000777",
                    JournalType = (byte)JournalType.General,
                    DocumentDate = new DateOnly(2026, 12, 7),
                    PostingDate = new DateOnly(2026, 12, 7),
                    FiscalYearId = year.Id,
                    AccountingPeriodId = period.Id,
                    ReferenceNo = "OUTPUT-AUDIT",
                    Description = "Immutable output-audit source",
                    Status = (byte)JournalStatus.Posted,
                    TotalDebit = 123.456m,
                    TotalCredit = 123.456m,
                    CreatedByUserId = userId,
                    CreatedAtUtc = new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc),
                    PostedByUserId = userId,
                    PostedAtUtc = new DateTime(2026, 12, 7, 9, 5, 0, DateTimeKind.Utc)
                };
                context.JournalEntries.Add(journal);
                await context.SaveChangesAsync(cancellationToken);
                journalId = journal.Id;
                originalRowVersion = journal.RowVersion.ToArray();
            }

            var store = new EfOutputDeliveryAuditStore(connectionString);
            var firstDeliveryId =
                Guid.Parse("87d1d50f-e609-41bd-a962-962ae5723921");
            var firstWrite = Write(
                companyId,
                userId,
                journalId,
                firstDeliveryId,
                OutputDeliveryKind.Print,
                null);

            var first = await store.RecordAsync(firstWrite, cancellationToken);
            var firstSnapshot = Assert.IsType<OutputDeliveryAuditSnapshot>(first.Value);
            Assert.Equal(OutputDeliveryAuditStoreStatus.Success, first.Status);
            Assert.Equal(OutputDeliveryAuditEventTypes.PrintSubmitted, firstSnapshot.EventType);
            Assert.False(firstSnapshot.IsReprint);

            var retry = await store.RecordAsync(firstWrite, cancellationToken);
            var retrySnapshot = Assert.IsType<OutputDeliveryAuditSnapshot>(retry.Value);
            Assert.Equal(firstSnapshot.AuditEventId, retrySnapshot.AuditEventId);
            Assert.Equal(firstSnapshot.EventType, retrySnapshot.EventType);

            var reprint = await store.RecordAsync(
                Write(
                    companyId,
                    userId,
                    journalId,
                    Guid.Parse("a8d54f48-0fdb-4f03-a88c-55ad7f13f0b9"),
                    OutputDeliveryKind.Print,
                    null),
                cancellationToken);
            var reprintSnapshot = Assert.IsType<OutputDeliveryAuditSnapshot>(reprint.Value);
            Assert.Equal(OutputDeliveryAuditEventTypes.ReprintSubmitted, reprintSnapshot.EventType);
            Assert.True(reprintSnapshot.IsReprint);

            var artifactHash = new string('A', 64);
            var pdf = await store.RecordAsync(
                Write(
                    companyId,
                    userId,
                    journalId,
                    Guid.Parse("dfdff391-235f-41d8-8be3-d777d3f7692c"),
                    OutputDeliveryKind.PdfExport,
                    artifactHash),
                cancellationToken);
            var pdfSnapshot = Assert.IsType<OutputDeliveryAuditSnapshot>(pdf.Value);
            Assert.Equal(OutputDeliveryAuditEventTypes.PdfExported, pdfSnapshot.EventType);
            Assert.False(pdfSnapshot.IsReprint);

            var conflict = await store.RecordAsync(
                firstWrite with { ApplicationVersion = "9.9.9" },
                cancellationToken);
            Assert.Equal(OutputDeliveryAuditStoreStatus.DeliveryIdConflict, conflict.Status);
            Assert.Null(conflict.Value);

            Assert.True(await store.HasPriorPrintAsync(
                companyId,
                OutputDeliveryEntityTypes.JournalEntry,
                journalId,
                cancellationToken));

            await using var verification = CreateContext(connectionString);
            var journalAfter = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == companyId && item.Id == journalId,
                    cancellationToken);

            Assert.Equal("JV-2026-000777", journalAfter.JournalNo);
            Assert.Equal((byte)JournalStatus.Posted, journalAfter.Status);
            Assert.Equal(123.456m, journalAfter.TotalDebit);
            Assert.Equal(123.456m, journalAfter.TotalCredit);
            Assert.Equal(
                Convert.ToHexString(originalRowVersion),
                Convert.ToHexString(journalAfter.RowVersion));

            var auditEvents = await verification.AuditEvents
                .AsNoTracking()
                .Where(entry =>
                    entry.CompanyId == companyId &&
                    entry.EntityType == OutputDeliveryEntityTypes.JournalEntry &&
                    entry.EntityId == journalId &&
                    (entry.EventType == OutputDeliveryAuditEventTypes.PrintSubmitted ||
                     entry.EventType == OutputDeliveryAuditEventTypes.ReprintSubmitted ||
                     entry.EventType == OutputDeliveryAuditEventTypes.PdfExported))
                .OrderBy(entry => entry.Id)
                .ToArrayAsync(cancellationToken);

            Assert.Equal(3, auditEvents.Length);
            Assert.Equal(firstDeliveryId, auditEvents[0].CorrelationId);
            Assert.Equal(
                OutputDeliveryAuditEventTypes.ReprintSubmitted,
                auditEvents[1].EventType);
            Assert.Equal(
                OutputDeliveryAuditEventTypes.PdfExported,
                auditEvents[2].EventType);
            Assert.Equal("JV-2026-000777", auditEvents[2].DocumentNo);
            Assert.NotNull(auditEvents[2].PayloadHash);
            Assert.Equal(32, auditEvents[2].PayloadHash!.Length);

            using var payload = JsonDocument.Parse(
                auditEvents[2].AfterJson
                ?? throw new InvalidOperationException(
                    "PDF output audit payload was not persisted."));
            Assert.Equal(
                "PdfExport",
                payload.RootElement.GetProperty("OutputKind").GetString());
            Assert.Equal(
                artifactHash,
                payload.RootElement.GetProperty("ArtifactSha256").GetString());
            Assert.False(payload.RootElement.GetProperty("IsReprint").GetBoolean());
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static OutputDeliveryAuditWrite Write(
        long companyId,
        long userId,
        long journalId,
        Guid deliveryId,
        OutputDeliveryKind kind,
        string? artifactHash) =>
        new(
            companyId,
            userId,
            deliveryId,
            new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc),
            OutputDeliveryEntityTypes.JournalEntry,
            journalId,
            "JV-2026-000777",
            kind,
            $"Journal:{journalId}:JV-2026-000777",
            "0.1.0",
            artifactHash,
            "SQL-TEST-PC");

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

    private static string WithDatabase(
        string connectionString,
        string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(
        string masterConnectionString,
        string databaseName)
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
