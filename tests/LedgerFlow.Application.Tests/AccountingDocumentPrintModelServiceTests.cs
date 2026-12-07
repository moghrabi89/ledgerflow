using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Application.Tests;

public sealed class AccountingDocumentPrintModelServiceTests
{
    private static readonly DateTime GeneratedAtUtc =
        new(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ReceiptSnapshotUsesStoredJournalTotalsWithoutTemplateSideRecalculation()
    {
        var source = Source();
        var service = new AccountingDocumentPrintModelService(
            source,
            new FixedTimeProvider(GeneratedAtUtc));
        var actor = new AccountingDocumentPrintActor(
            1,
            3,
            new HashSet<string>(StringComparer.Ordinal)
            {
                PermissionKeys.ReceiptPrint
            });

        var result = await service.ReceiptAsync(
            actor,
            10,
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountingDocumentPrintOperationStatus.Success, result.Status);
        var snapshot = Assert.IsType<VoucherDocumentPrintSnapshot>(result.Value);
        Assert.Equal("RV-2026-000001", snapshot.VoucherNo);
        Assert.Equal(500.000m, snapshot.Amount);
        Assert.Equal(500.000m, snapshot.TotalDebit);
        Assert.Equal(500.000m, snapshot.TotalCredit);
        Assert.Equal(1.000m, snapshot.AccountingLines[0].Debit);
        Assert.Equal(1.000m, snapshot.AccountingLines[1].Credit);
        Assert.Equal("Cash", snapshot.CashBankAccount.AccountNameEn);
        Assert.Equal("النقدية", snapshot.CashBankAccount.AccountNameAr);
        Assert.Equal("Al Noor Trading", snapshot.PrimaryParty?.PartyNameEn);
        Assert.Equal("Prepared User", snapshot.PreparedBy.DisplayName);
        Assert.Equal("Posted User", snapshot.PostedBy.DisplayName);
        Assert.Equal("Print User", snapshot.Context.GeneratedBy.DisplayName);
        Assert.Equal(GeneratedAtUtc, snapshot.Context.GeneratedAtUtc);
        Assert.False(snapshot.Context.IsReprint);
    }

    [Fact]
    public async Task DraftVoucherAndMissingPrintPermissionAreRejected()
    {
        var source = Source();
        var service = new AccountingDocumentPrintModelService(
            source,
            new FixedTimeProvider(GeneratedAtUtc));

        var forbidden = await service.ReceiptAsync(
            new AccountingDocumentPrintActor(
                1,
                3,
                new HashSet<string>(StringComparer.Ordinal)),
            10,
            TestContext.Current.CancellationToken);
        Assert.Equal(AccountingDocumentPrintOperationStatus.Forbidden, forbidden.Status);

        source.Vouchers[10] = source.Vouchers[10] with
        {
            VoucherNo = null,
            Status = VoucherStatus.Draft,
            JournalEntryId = null,
            PostedByUserId = null,
            PostedAtUtc = null
        };

        var draft = await service.ReceiptAsync(
            new AccountingDocumentPrintActor(
                1,
                3,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReceiptPrint
                }),
            10,
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountingDocumentPrintOperationStatus.Conflict, draft.Status);
        Assert.Contains(
            draft.Issues,
            issue => issue.Code == AccountingDocumentPrintIssueCodes.OfficialDocumentRequired);
    }

    [Fact]
    public async Task ReversalJournalPreservesOriginalIdentityAndReason()
    {
        var source = Source();
        source.Journals[30] = new JournalSnapshot(
            30,
            1,
            "RX-2026-000001",
            JournalType.Reversal,
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            1,
            12,
            "JV-2026-000100",
            "Reverse adjustment",
            JournalStatus.Posted,
            100.000m,
            100.000m,
            1,
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            2,
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            25,
            "Incorrect account classification",
            BitConverter.GetBytes(9L),
            [
                new JournalLineSnapshot(
                    301,
                    1,
                    110,
                    null,
                    0m,
                    100.000m,
                    "Reverse cash",
                    null),
                new JournalLineSnapshot(
                    302,
                    2,
                    120,
                    500,
                    100.000m,
                    0m,
                    "Reverse AR",
                    null)
            ]);

        var service = new AccountingDocumentPrintModelService(
            source,
            new FixedTimeProvider(GeneratedAtUtc));
        var result = await service.JournalAsync(
            new AccountingDocumentPrintActor(
                1,
                3,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.JournalView
                }),
            30,
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountingDocumentPrintOperationStatus.Success, result.Status);
        var snapshot = Assert.IsType<JournalDocumentPrintSnapshot>(result.Value);
        Assert.Equal(JournalType.Reversal, snapshot.JournalType);
        Assert.Equal(25, snapshot.ReversalOfJournalEntryId);
        Assert.Equal("Incorrect account classification", snapshot.ReversalReason);
        Assert.Equal(100.000m, snapshot.TotalDebit);
        Assert.Equal(100.000m, snapshot.TotalCredit);
    }

    [Fact]
    public async Task MissingMasterDataFailsClosed()
    {
        var source = Source();
        source.Accounts.Remove(120);
        var service = new AccountingDocumentPrintModelService(
            source,
            new FixedTimeProvider(GeneratedAtUtc));

        var result = await service.ReceiptAsync(
            new AccountingDocumentPrintActor(
                1,
                3,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReceiptPrint
                }),
            10,
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountingDocumentPrintOperationStatus.IntegrityFault, result.Status);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == AccountingDocumentPrintIssueCodes.MasterDataMissing);
    }

    [Fact]
    public async Task PriorSuccessfulPrintMarksTheNextOfficialSnapshotAsReprint()
    {
        var source = Source();
        var auditStore = new TestOutputDeliveryAuditStore
        {
            PriorPrint = true
        };
        var service = new AccountingDocumentPrintModelService(
            source,
            new FixedTimeProvider(GeneratedAtUtc),
            auditStore);

        var result = await service.ReceiptAsync(
            new AccountingDocumentPrintActor(
                1,
                3,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReceiptPrint
                }),
            10,
            TestContext.Current.CancellationToken);

        Assert.Equal(AccountingDocumentPrintOperationStatus.Success, result.Status);
        var snapshot = Assert.IsType<VoucherDocumentPrintSnapshot>(result.Value);
        Assert.True(snapshot.Context.IsReprint);
        Assert.Equal("RV-2026-000001", snapshot.VoucherNo);
        Assert.Equal(500.000m, snapshot.Amount);
        Assert.Equal(500.000m, snapshot.TotalDebit);
        Assert.Equal(500.000m, snapshot.TotalCredit);
    }

    [Fact]
    public async Task OutputDeliveryAuditRequiresExactStoredIdentityAndDedicatedPermission()
    {
        var source = Source();
        var auditStore = new TestOutputDeliveryAuditStore();
        var service = new OutputDeliveryAuditService(source, auditStore);
        var actor = new OutputDeliveryAuditActor(
            1,
            3,
            new HashSet<string>(StringComparer.Ordinal)
            {
                PermissionKeys.ReceiptPrint
            },
            Guid.Parse("73f1ca54-c3d0-43f5-8753-74090a1d22cd"),
            GeneratedAtUtc);

        var success = await service.RecordVoucherAsync(
            actor,
            10,
            new OutputDeliveryAuditCommand(
                OutputDeliveryKind.Print,
                "Voucher:10:RV-2026-000001",
                "0.1.0",
                null,
                "TEST-PC"),
            TestContext.Current.CancellationToken);

        Assert.Equal(OutputDeliveryAuditOperationStatus.Success, success.Status);
        Assert.NotNull(success.Value);
        Assert.False(success.Value.IsReprint);
        Assert.Equal(OutputDeliveryAuditEventTypes.PrintSubmitted, success.Value.EventType);
        Assert.Single(auditStore.Writes);

        var wrongTrace = await service.RecordVoucherAsync(
            actor with { DeliveryId = Guid.NewGuid() },
            10,
            new OutputDeliveryAuditCommand(
                OutputDeliveryKind.Print,
                "Voucher:999:RV-2026-999999",
                "0.1.0",
                null,
                "TEST-PC"),
            TestContext.Current.CancellationToken);
        Assert.Equal(OutputDeliveryAuditOperationStatus.ValidationFailed, wrongTrace.Status);
        Assert.Single(auditStore.Writes);

        var forbidden = await service.RecordVoucherAsync(
            actor with
            {
                DeliveryId = Guid.NewGuid(),
                Permissions = new HashSet<string>(StringComparer.Ordinal)
            },
            10,
            new OutputDeliveryAuditCommand(
                OutputDeliveryKind.Print,
                "Voucher:10:RV-2026-000001",
                "0.1.0",
                null,
                "TEST-PC"),
            TestContext.Current.CancellationToken);
        Assert.Equal(OutputDeliveryAuditOperationStatus.Forbidden, forbidden.Status);
        Assert.Single(auditStore.Writes);
    }

    private static TestPrintSource Source()
    {
        var source = new TestPrintSource
        {
            Company = new CompanyProfileSnapshot(
                1,
                "LFT",
                "LedgerFlow Test Company",
                "شركة ليدجرفلو التجريبية",
                "TAX-1",
                "COMP-1",
                "JOD",
                3,
                true,
                BitConverter.GetBytes(1L))
        };

        source.Accounts[110] = Account(
            110,
            "1110",
            "Cash",
            "النقدية",
            AccountClass.Asset,
            NormalBalance.Debit,
            isCash: true);
        source.Accounts[120] = Account(
            120,
            "1120",
            "Accounts Receivable",
            "الذمم المدينة",
            AccountClass.Asset,
            NormalBalance.Debit,
            isControl: true);

        source.Parties[500] = new PartySnapshot(
            500,
            1,
            "C0001",
            PartyType.Customer,
            "Al Noor Trading",
            "شركة النور للتجارة",
            null,
            null,
            null,
            null,
            null,
            120,
            null,
            true,
            null,
            BitConverter.GetBytes(1L));

        source.Users[1] = User(1, "prepared", "Prepared User");
        source.Users[2] = User(2, "posted", "Posted User");
        source.Users[3] = User(3, "printer", "Print User");

        source.Vouchers[10] = new VoucherSnapshot(
            10,
            1,
            VoucherType.Receipt,
            "RV-2026-000001",
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            110,
            500,
            "Al Noor Trading",
            "REC-10",
            PaymentMethod.BankTransfer,
            "Customer receipt",
            500.000m,
            VoucherStatus.Posted,
            20,
            1,
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            2,
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            BitConverter.GetBytes(2L),
            [
                new VoucherLineSnapshot(
                    101,
                    1,
                    120,
                    500,
                    500.000m,
                    "Customer allocation",
                    "INV-1")
            ]);

        source.Journals[20] = new JournalSnapshot(
            20,
            1,
            "RV-2026-000001",
            JournalType.Receipt,
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            1,
            12,
            "REC-10",
            "Receipt journal",
            JournalStatus.Posted,
            500.000m,
            500.000m,
            1,
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            2,
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            null,
            null,
            BitConverter.GetBytes(3L),
            [
                new JournalLineSnapshot(
                    201,
                    1,
                    110,
                    null,
                    1.000m,
                    0m,
                    "Cash debit supplied by server",
                    null),
                new JournalLineSnapshot(
                    202,
                    2,
                    120,
                    500,
                    0m,
                    1.000m,
                    "AR credit supplied by server",
                    null)
            ]);

        return source;
    }

    private static AccountSnapshot Account(
        long id,
        string code,
        string nameEn,
        string nameAr,
        AccountClass accountClass,
        NormalBalance normalBalance,
        bool isCash = false,
        bool isControl = false) =>
        new(
            id,
            1,
            code,
            nameEn,
            nameAr,
            null,
            accountClass,
            normalBalance,
            true,
            true,
            isControl,
            isControl ? PartyRoleRequirement.CustomerOrBoth : PartyRoleRequirement.None,
            isCash,
            false,
            isControl,
            isControl ? ControlAccountType.AccountsReceivable : ControlAccountType.None,
            BitConverter.GetBytes(id));

    private static SecurityUser User(
        long id,
        string username,
        string displayName) =>
        new(
            id,
            1,
            username,
            displayName,
            "unused",
            true,
            0,
            null,
            []);

    private sealed class TestOutputDeliveryAuditStore : IOutputDeliveryAuditStore
    {
        private readonly Dictionary<Guid, OutputDeliveryAuditSnapshot> _byDeliveryId = [];

        public bool PriorPrint { get; init; }

        public List<OutputDeliveryAuditWrite> Writes { get; } = [];

        public Task<bool> HasPriorPrintAsync(
            long companyId,
            string entityType,
            long entityId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                PriorPrint ||
                Writes.Any(write =>
                    write.CompanyId == companyId &&
                    write.EntityType == entityType &&
                    write.EntityId == entityId &&
                    write.Kind == OutputDeliveryKind.Print));
        }

        public Task<OutputDeliveryAuditStoreResult> RecordAsync(
            OutputDeliveryAuditWrite write,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_byDeliveryId.TryGetValue(write.DeliveryId, out var existing))
            {
                return Task.FromResult(
                    existing.EntityType == write.EntityType &&
                    existing.EntityId == write.EntityId &&
                    existing.TraceIdentity == write.TraceIdentity
                        ? new OutputDeliveryAuditStoreResult(
                            OutputDeliveryAuditStoreStatus.Success,
                            existing)
                        : new OutputDeliveryAuditStoreResult(
                            OutputDeliveryAuditStoreStatus.DeliveryIdConflict,
                            null));
            }

            var isReprint = write.Kind == OutputDeliveryKind.Print &&
                (PriorPrint ||
                 Writes.Any(existingWrite =>
                     existingWrite.CompanyId == write.CompanyId &&
                     existingWrite.EntityType == write.EntityType &&
                     existingWrite.EntityId == write.EntityId &&
                     existingWrite.Kind == OutputDeliveryKind.Print));
            var eventType = write.Kind switch
            {
                OutputDeliveryKind.Print when isReprint =>
                    OutputDeliveryAuditEventTypes.ReprintSubmitted,
                OutputDeliveryKind.Print =>
                    OutputDeliveryAuditEventTypes.PrintSubmitted,
                OutputDeliveryKind.PdfExport =>
                    OutputDeliveryAuditEventTypes.PdfExported,
                _ => throw new ArgumentOutOfRangeException(nameof(write))
            };

            Writes.Add(write);
            var snapshot = new OutputDeliveryAuditSnapshot(
                Writes.Count,
                eventType,
                isReprint,
                write.DeliveryId,
                write.EntityType,
                write.EntityId,
                write.DocumentNo,
                write.OccurredAtUtc,
                write.TraceIdentity);
            _byDeliveryId.Add(write.DeliveryId, snapshot);

            return Task.FromResult(
                new OutputDeliveryAuditStoreResult(
                    OutputDeliveryAuditStoreStatus.Success,
                    snapshot));
        }
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(utcNow, TimeSpan.Zero);
    }

    private sealed class TestPrintSource : IAccountingDocumentPrintSource
    {
        public CompanyProfileSnapshot? Company { get; set; }

        public Dictionary<long, VoucherSnapshot> Vouchers { get; } = [];

        public Dictionary<long, JournalSnapshot> Journals { get; } = [];

        public Dictionary<long, AccountSnapshot> Accounts { get; } = [];

        public Dictionary<long, PartySnapshot> Parties { get; } = [];

        public Dictionary<long, SecurityUser> Users { get; } = [];

        public Task<VoucherSnapshot?> GetVoucherAsync(
            long companyId,
            long voucherId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Vouchers.TryGetValue(voucherId, out var voucher) &&
                voucher.CompanyId == companyId
                    ? voucher
                    : null);
        }

        public Task<JournalSnapshot?> GetJournalAsync(
            long companyId,
            long journalId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Journals.TryGetValue(journalId, out var journal) &&
                journal.CompanyId == companyId
                    ? journal
                    : null);
        }

        public Task<AccountSnapshot?> GetAccountAsync(
            long companyId,
            long accountId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Accounts.TryGetValue(accountId, out var account) &&
                account.CompanyId == companyId
                    ? account
                    : null);
        }

        public Task<PartySnapshot?> GetPartyAsync(
            long companyId,
            long partyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Parties.TryGetValue(partyId, out var party) &&
                party.CompanyId == companyId
                    ? party
                    : null);
        }

        public Task<CompanyProfileSnapshot?> GetCompanyAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Company?.Id == companyId ? Company : null);
        }

        public Task<SecurityUser?> GetUserAsync(
            long companyId,
            long userId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                Users.TryGetValue(userId, out var user) &&
                user.CompanyId == companyId
                    ? user
                    : null);
        }
    }
}
