using System.Text.Json;
using LedgerFlow.Application.Parties;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PartyStoreTests
{
    private static readonly string[] ExpectedPartyLifecycleEvents =
    [
        "PARTY_CREATED",
        "PARTY_CHANGED",
        "PARTY_DEACTIVATED",
        "PARTY_REACTIVATED"
    ];

    [Fact]
    public async Task PartyLifecyclePersistsBilingualDataAuditConcurrencyAndHistoryProtection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowParties_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long userId;
            long arAccountId;
            long apAccountId;
            long cashAccountId;
            long foreignAccountId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = Company("PARTY1", "Party Test Company", "شركة اختبار الأطراف");
                var secondCompany = Company("PARTY2", "Second Company", "شركة ثانية");
                context.Companies.AddRange(company, secondCompany);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "party-admin",
                    DisplayName = "Party Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;

                var ar = Account(
                    companyId,
                    userId,
                    "1120",
                    "Accounts Receivable",
                    "الذمم المدينة",
                    AccountClass.Asset,
                    NormalBalance.Debit,
                    true,
                    false,
                    ControlAccountType.AccountsReceivable,
                    PartyRoleRequirement.CustomerOrBoth);
                var ap = Account(
                    companyId,
                    userId,
                    "2110",
                    "Accounts Payable",
                    "الذمم الدائنة",
                    AccountClass.Liability,
                    NormalBalance.Credit,
                    true,
                    false,
                    ControlAccountType.AccountsPayable,
                    PartyRoleRequirement.SupplierOrBoth);
                var cash = Account(
                    companyId,
                    userId,
                    "1110",
                    "Cash",
                    "النقدية",
                    AccountClass.Asset,
                    NormalBalance.Debit,
                    false,
                    true,
                    ControlAccountType.None,
                    PartyRoleRequirement.None);
                var foreign = Account(
                    secondCompanyId,
                    userId,
                    "1120",
                    "Foreign AR",
                    "ذمم شركة أخرى",
                    AccountClass.Asset,
                    NormalBalance.Debit,
                    true,
                    false,
                    ControlAccountType.AccountsReceivable,
                    PartyRoleRequirement.CustomerOrBoth);

                context.Accounts.AddRange(ar, ap, cash, foreign);
                await context.SaveChangesAsync(cancellationToken);
                arAccountId = ar.Id;
                apAccountId = ap.Id;
                cashAccountId = cash.Id;
                foreignAccountId = foreign.Id;
            }

            await AssertCrossCompanyDefaultRejectedAsync(
                connectionString,
                companyId,
                userId,
                foreignAccountId,
                cancellationToken);

            var store = new EfPartyStore(connectionString);
            var now = new DateTime(2026, 12, 6, 14, 30, 0, DateTimeKind.Utc);

            var created = Required(await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now,
                Mutation(
                    "B0001",
                    "Trading Partner",
                    "شريك تجاري",
                    arAccountId,
                    apAccountId),
                cancellationToken));

            Assert.Equal("شريك تجاري", created.NameAr);
            Assert.Equal(PartyType.Both, created.PartyType);

            var duplicate = await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(1),
                Mutation(
                    "B0001",
                    "Duplicate",
                    "مكرر",
                    arAccountId,
                    apAccountId),
                cancellationToken);
            Assert.Equal(PartyStoreWriteStatus.DuplicateCode, duplicate.Status);

            var updated = Required(await store.UpdateAsync(
                companyId,
                created.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(2),
                Mutation(
                    created.PartyCode,
                    "Trading Partner Updated",
                    "شريك تجاري محدث",
                    arAccountId,
                    apAccountId),
                created.RowVersion,
                cancellationToken));
            Assert.NotEqual(
                Convert.ToHexString(created.RowVersion),
                Convert.ToHexString(updated.RowVersion));

            var stale = await store.UpdateAsync(
                companyId,
                created.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(3),
                Mutation(
                    created.PartyCode,
                    "Stale",
                    "قديم",
                    arAccountId,
                    apAccountId),
                created.RowVersion,
                cancellationToken);
            Assert.Equal(PartyStoreWriteStatus.ConcurrencyConflict, stale.Status);

            var deactivated = Required(await store.SetActiveAsync(
                companyId,
                created.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(4),
                false,
                updated.RowVersion,
                cancellationToken));
            Assert.False(deactivated.IsActive);

            var inactiveSearch = await store.SearchAsync(
                companyId,
                new PartySearchCriteria(null, "B0001", 1, 100),
                cancellationToken);
            var historical = Assert.Single(inactiveSearch.Items);
            Assert.False(historical.IsActive);

            var reactivated = Required(await store.SetActiveAsync(
                companyId,
                created.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(5),
                true,
                deactivated.RowVersion,
                cancellationToken));
            Assert.True(reactivated.IsActive);

            var normalizedArabicSearch = await store.SearchAsync(
                companyId,
                new PartySearchCriteria(null, "شَرِيك", 1, 100),
                cancellationToken);
            var normalizedArabicParty = Assert.Single(normalizedArabicSearch.Items);
            Assert.Equal(created.Id, normalizedArabicParty.Id);

            await SeedVoucherHistoryAsync(
                connectionString,
                companyId,
                userId,
                cashAccountId,
                created.Id,
                cancellationToken);

            await using (var context = CreateContext(connectionString))
            {
                var partyWithHistory = await context.Parties.SingleAsync(
                    party => party.Id == created.Id,
                    cancellationToken);
                context.Parties.Remove(partyWithHistory);
                await Assert.ThrowsAsync<DbUpdateException>(
                    () => context.SaveChangesAsync(cancellationToken));
            }

            await using (var verification = CreateContext(connectionString))
            {
                var events = await verification.AuditEvents
                    .AsNoTracking()
                    .Where(entry =>
                        entry.CompanyId == companyId &&
                        entry.EntityType == "Party" &&
                        entry.EntityId == created.Id)
                    .OrderBy(entry => entry.OccurredAtUtc)
                    .ToArrayAsync(cancellationToken);

                Assert.Equal(
                    ExpectedPartyLifecycleEvents,
                    events.Select(entry => entry.EventType).ToArray());

                var beforeJson = events[1].BeforeJson
                    ?? throw new InvalidOperationException("Party audit BeforeJson was not captured.");
                var afterJson = events[1].AfterJson
                    ?? throw new InvalidOperationException("Party audit AfterJson was not captured.");
                using var before = JsonDocument.Parse(beforeJson);
                using var after = JsonDocument.Parse(afterJson);
                Assert.Equal(
                    "شريك تجاري",
                    before.RootElement.GetProperty("NameAr").GetString());
                Assert.Equal(
                    "شريك تجاري محدث",
                    after.RootElement.GetProperty("NameAr").GetString());
                Assert.Equal(
                    "[REDACTED]",
                    before.RootElement.GetProperty("Address").GetString());
                Assert.DoesNotContain("Amman", beforeJson, StringComparison.Ordinal);
                Assert.DoesNotContain("Amman", afterJson, StringComparison.Ordinal);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PartyAuditEventsRedactPiiFieldsAtWriteTime()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPartiesPii_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(cancellationToken);

                var company = Company("PII1", "PII Test Company", "شركة اختبار الخصوصية");
                context.Companies.Add(company);
                await context.SaveChangesAsync(cancellationToken);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "pii-admin",
                    DisplayName = "PII Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(cancellationToken);
                userId = user.Id;
            }

            var store = new EfPartyStore(connectionString);
            var now = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

            const string rawTaxNo1 = "TAX-JO-111111";
            const string rawNatNo1 = "NAT-9988776655";
            const string rawAddr1 = "123 Rainbow Street, Amman";
            const string rawPhone1 = "+962791234567";
            const string rawEmail1 = "alice.party@example.jo";

            var created = Required(await store.CreateAsync(
                companyId,
                userId,
                Guid.NewGuid(),
                now,
                new PartyMutation(
                    "PII-001",
                    PartyType.Customer,
                    "PII Customer",
                    "عميل خاص",
                    rawTaxNo1,
                    rawNatNo1,
                    rawAddr1,
                    rawPhone1,
                    rawEmail1,
                    null,
                    null,
                    null),
                cancellationToken));

            const string rawTaxNo2 = "TAX-JO-222222";
            const string rawNatNo2 = "NAT-1122334455";
            const string rawAddr2 = "456 Abdoun Circle, Amman";
            const string rawPhone2 = "+962777654321";
            const string rawEmail2 = "bob.party@example.jo";

            Required(await store.UpdateAsync(
                companyId,
                created.Id,
                userId,
                Guid.NewGuid(),
                now.AddSeconds(5),
                new PartyMutation(
                    created.PartyCode,
                    PartyType.Customer,
                    "PII Customer Updated",
                    "عميل خاص محدث",
                    rawTaxNo2,
                    rawNatNo2,
                    rawAddr2,
                    rawPhone2,
                    rawEmail2,
                    null,
                    null,
                    null),
                created.RowVersion,
                cancellationToken));

            await using var verification = CreateContext(connectionString);
            var events = await verification.AuditEvents
                .AsNoTracking()
                .Where(entry =>
                    entry.CompanyId == companyId &&
                    entry.EntityType == "Party" &&
                    entry.EntityId == created.Id)
                .OrderBy(entry => entry.OccurredAtUtc)
                .ToArrayAsync(cancellationToken);

            Assert.Equal(2, events.Length);

            var allAuditPayloads = new[]
            {
                events[0].AfterJson!,
                events[1].BeforeJson!,
                events[1].AfterJson!
            };

            string[] rawSecrets =
            [
                rawTaxNo1, rawNatNo1, rawAddr1, rawPhone1, rawEmail1,
                rawTaxNo2, rawNatNo2, rawAddr2, rawPhone2, rawEmail2
            ];

            foreach (var payload in allAuditPayloads)
            {
                foreach (var secret in rawSecrets)
                {
                    Assert.DoesNotContain(secret, payload, StringComparison.OrdinalIgnoreCase);
                }

                using var doc = JsonDocument.Parse(payload);
                Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("TaxRegistrationNo").GetString());
                Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("NationalOrCompanyNo").GetString());
                Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("Address").GetString());
                Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("Phone").GetString());
                Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("Email").GetString());
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task AssertCrossCompanyDefaultRejectedAsync(
        string connectionString,
        long companyId,
        long userId,
        long foreignAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        context.Parties.Add(new Party
        {
            CompanyId = companyId,
            PartyCode = "XCOMP",
            PartyType = (byte)PartyType.Customer,
            NameEn = "Cross Company",
            DefaultReceivableAccountId = foreignAccountId,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(
            () => context.SaveChangesAsync(cancellationToken));
    }

    private static async Task SeedVoucherHistoryAsync(
        string connectionString,
        long companyId,
        long userId,
        long cashAccountId,
        long partyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        context.Vouchers.Add(new Voucher
        {
            CompanyId = companyId,
            VoucherType = "R",
            VoucherDate = new DateOnly(2026, 12, 6),
            PostingDate = new DateOnly(2026, 12, 6),
            CashBankAccountId = cashAccountId,
            PrimaryPartyId = partyId,
            PaymentMethod = 1,
            Description = "Party history protection probe",
            Amount = 1.000m,
            Status = 0,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private static PartySnapshot Required(PartyStoreWriteResult result)
    {
        Assert.Equal(PartyStoreWriteStatus.Success, result.Status);
        return result.Party
               ?? throw new InvalidOperationException("Party store result did not contain a Party.");
    }

    private static PartyMutation Mutation(
        string code,
        string nameEn,
        string nameAr,
        long arAccountId,
        long apAccountId) =>
        new(
            code,
            PartyType.Both,
            nameEn,
            nameAr,
            null,
            null,
            "Amman",
            null,
            null,
            arAccountId,
            apAccountId,
            null);

    private static Company Company(string code, string nameEn, string nameAr) =>
        new()
        {
            Code = code,
            NameEn = nameEn,
            NameAr = nameAr,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static Account Account(
        long companyId,
        long userId,
        string code,
        string nameEn,
        string nameAr,
        AccountClass accountClass,
        NormalBalance normalBalance,
        bool isControl,
        bool isCash,
        ControlAccountType controlType,
        PartyRoleRequirement partyRole) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameAr,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance == NormalBalance.Debit ? "D" : "C",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = isControl,
            PartyRoleRequirement = (byte)partyRole,
            IsCashAccount = isCash,
            IsBankAccount = false,
            IsControlAccount = isControl,
            ControlAccountType = (byte)controlType,
            CreatedByUserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };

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
}
