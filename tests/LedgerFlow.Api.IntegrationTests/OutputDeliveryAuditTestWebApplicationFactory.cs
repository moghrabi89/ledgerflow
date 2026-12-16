using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Journals;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OutputDeliveryAuditTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    public TestOutputDeliveryAuditStore OutputAuditStore { get; } = new();

    public TestOutputDeliveryPrintSource PrintSource { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountingDocumentPrintSource>();
            services.AddSingleton<IAccountingDocumentPrintSource>(PrintSource);
            services.RemoveAll<IOutputDeliveryAuditStore>();
            services.AddSingleton<IOutputDeliveryAuditStore>(OutputAuditStore);
        });
    }
}

public sealed class TestOutputDeliveryAuditStore : IOutputDeliveryAuditStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, StoredDelivery> _byDeliveryId = [];
    private readonly List<OutputDeliveryAuditWrite> _writes = [];
    private long _nextId;

    public IReadOnlyList<OutputDeliveryAuditWrite> Writes
    {
        get
        {
            lock (_gate)
            {
                return _writes.ToArray();
            }
        }
    }

    public Task<bool> HasPriorPrintAsync(
        long companyId,
        string entityType,
        long entityId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _writes.Any(write =>
                    write.CompanyId == companyId &&
                    write.EntityType == entityType &&
                    write.EntityId == entityId &&
                    write.Kind == OutputDeliveryKind.Print));
        }
    }

    public Task<OutputDeliveryAuditStoreResult> RecordAsync(
        OutputDeliveryAuditWrite write,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var material = Material(write);
            if (_byDeliveryId.TryGetValue(write.DeliveryId, out var existing))
            {
                return Task.FromResult(
                    string.Equals(existing.Material, material, StringComparison.Ordinal)
                        ? new OutputDeliveryAuditStoreResult(
                            OutputDeliveryAuditStoreStatus.Success,
                            existing.Snapshot)
                        : new OutputDeliveryAuditStoreResult(
                            OutputDeliveryAuditStoreStatus.DeliveryIdConflict,
                            null));
            }

            var isReprint = write.Kind == OutputDeliveryKind.Print &&
                _writes.Any(existingWrite =>
                    existingWrite.CompanyId == write.CompanyId &&
                    existingWrite.EntityType == write.EntityType &&
                    existingWrite.EntityId == write.EntityId &&
                    existingWrite.Kind == OutputDeliveryKind.Print);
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

            _writes.Add(write);
            var snapshot = new OutputDeliveryAuditSnapshot(
                ++_nextId,
                eventType,
                isReprint,
                write.DeliveryId,
                write.EntityType,
                write.EntityId,
                write.DocumentNo,
                write.OccurredAtUtc,
                write.TraceIdentity);
            _byDeliveryId.Add(
                write.DeliveryId,
                new StoredDelivery(material, snapshot));

            return Task.FromResult(
                new OutputDeliveryAuditStoreResult(
                    OutputDeliveryAuditStoreStatus.Success,
                    snapshot));
        }
    }

    private static string Material(OutputDeliveryAuditWrite write) =>
        string.Join(
            "|",
            write.CompanyId,
            write.UserId,
            write.EntityType,
            write.EntityId,
            write.DocumentNo,
            write.Kind,
            write.TraceIdentity,
            write.ApplicationVersion,
            write.ArtifactSha256 ?? string.Empty,
            write.ClientMachine ?? string.Empty);

    private sealed record StoredDelivery(
        string Material,
        OutputDeliveryAuditSnapshot Snapshot);
}

public sealed class TestOutputDeliveryPrintSource : IAccountingDocumentPrintSource
{
    private static readonly CompanyProfileSnapshot Company =
        new(
            1,
            "LFT",
            "LedgerFlow Test Company",
            "شركة ليدجرفلو التجريبية",
            "TAX-1",
            "COMP-1",
            "JOD",
            3,
            true,
            BitConverter.GetBytes(1L));

    private static readonly Dictionary<long, AccountSnapshot> Accounts =
        new()
        {
            [110] = Account(110, "1110", "Cash", "النقدية"),
            [120] = Account(120, "5100", "Expense", "مصروف")
        };

    private static readonly Dictionary<long, SecurityUser> Users =
        new()
        {
            [1] = User(1, "accountant1", "Accountant 1")
        };

    private static readonly JournalSnapshot Journal =
        new(
            20,
            1,
            "JV-2026-000020",
            JournalType.General,
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            1,
            12,
            "AUDIT-20",
            "Output audit integration journal",
            JournalStatus.Posted,
            100.000m,
            100.000m,
            1,
            new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc),
            1,
            new DateTime(2026, 12, 7, 9, 5, 0, DateTimeKind.Utc),
            null,
            null,
            BitConverter.GetBytes(20L),
            [
                new JournalLineSnapshot(
                    201,
                    1,
                    110,
                    null,
                    100.000m,
                    0m,
                    "Cash debit",
                    null),
                new JournalLineSnapshot(
                    202,
                    2,
                    120,
                    null,
                    0m,
                    100.000m,
                    "Expense credit",
                    null)
            ]);

    public Task<VoucherSnapshot?> GetVoucherAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<VoucherSnapshot?>(null);
    }

    public Task<JournalSnapshot?> GetJournalAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<JournalSnapshot?>(
            companyId == 1 && journalId == Journal.Id
                ? Journal with
                {
                    RowVersion = Journal.RowVersion.ToArray(),
                    Lines = Journal.Lines.Select(line => line with { }).ToArray()
                }
                : null);
    }

    public Task<AccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<AccountSnapshot?>(
            companyId == 1
                ? Accounts.GetValueOrDefault(accountId)
                : null);
    }

    public Task<PartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<PartySnapshot?>(null);
    }

    public Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<CompanyProfileSnapshot?>(
            companyId == Company.Id ? Company : null);
    }

    public Task<SecurityUser?> GetUserAsync(
        long companyId,
        long userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<SecurityUser?>(
            companyId == 1
                ? Users.GetValueOrDefault(userId)
                : null);
    }

    private static AccountSnapshot Account(
        long id,
        string code,
        string nameEn,
        string nameAr) =>
        new(
            id,
            1,
            code,
            nameEn,
            nameAr,
            null,
            AccountClass.Asset,
            NormalBalance.Debit,
            true,
            true,
            false,
            PartyRoleRequirement.None,
            false,
            false,
            false,
            ControlAccountType.None,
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
            [PermissionKeys.JournalView]);
}
