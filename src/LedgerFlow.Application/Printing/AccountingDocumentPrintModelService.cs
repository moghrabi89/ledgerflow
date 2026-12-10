using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Application.Printing;

public static class AccountingDocumentPrintIssueCodes
{
    public const string OfficialDocumentRequired = "PRINT_OFFICIAL_DOCUMENT_REQUIRED";
    public const string SourceIntegrityFault = "PRINT_SOURCE_INTEGRITY_FAULT";
    public const string CompanyProfileMissing = "PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "PRINT_COMPANY_POLICY_INVALID";
    public const string MasterDataMissing = "PRINT_MASTER_DATA_MISSING";
    public const string UserIdentityMissing = "PRINT_USER_IDENTITY_MISSING";
}

public enum AccountingDocumentPrintOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    IntegrityFault = 4
}

public sealed record AccountingDocumentPrintIssue(
    string Code,
    string Message);

public sealed record AccountingDocumentPrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions);

public sealed record DocumentPrintCompanySnapshot(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record DocumentPrintUserSnapshot(
    long UserId,
    string DisplayName);

public sealed record DocumentPrintAccountSnapshot(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr);

public sealed record DocumentPrintPartySnapshot(
    long PartyId,
    string PartyCode,
    string PartyType,
    string PartyNameEn,
    string? PartyNameAr);

public sealed record AccountingDocumentPrintContext(
    DocumentPrintCompanySnapshot Company,
    string DocumentType,
    DateTime GeneratedAtUtc,
    DocumentPrintUserSnapshot GeneratedBy,
    bool IsReprint);

public sealed record AccountingDocumentPrintLineSnapshot(
    int LineNo,
    DocumentPrintAccountSnapshot Account,
    DocumentPrintPartySnapshot? Party,
    string? Description,
    string? ReferenceNo,
    decimal Debit,
    decimal Credit);

public sealed record VoucherAllocationPrintLineSnapshot(
    int LineNo,
    DocumentPrintAccountSnapshot Account,
    DocumentPrintPartySnapshot? Party,
    string? Description,
    string? ReferenceNo,
    decimal Amount);

public sealed record VoucherDocumentPrintSnapshot(
    AccountingDocumentPrintContext Context,
    long VoucherId,
    VoucherType VoucherType,
    string VoucherNo,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    VoucherStatus Status,
    DocumentPrintAccountSnapshot CashBankAccount,
    DocumentPrintPartySnapshot? PrimaryParty,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    decimal Amount,
    long JournalEntryId,
    string JournalNo,
    DocumentPrintUserSnapshot PreparedBy,
    DateTime PreparedAtUtc,
    DocumentPrintUserSnapshot PostedBy,
    DateTime PostedAtUtc,
    IReadOnlyList<VoucherAllocationPrintLineSnapshot> Allocations,
    IReadOnlyList<AccountingDocumentPrintLineSnapshot> AccountingLines,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed record JournalDocumentPrintSnapshot(
    AccountingDocumentPrintContext Context,
    long JournalEntryId,
    string JournalNo,
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    JournalStatus Status,
    long? ReversalOfJournalEntryId,
    string? ReversalReason,
    DocumentPrintUserSnapshot PreparedBy,
    DateTime PreparedAtUtc,
    DocumentPrintUserSnapshot PostedBy,
    DateTime PostedAtUtc,
    IReadOnlyList<AccountingDocumentPrintLineSnapshot> AccountingLines,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed record AccountingDocumentPrintResult<T>(
    AccountingDocumentPrintOperationStatus Status,
    T? Value,
    IReadOnlyList<AccountingDocumentPrintIssue> Issues);

public interface IAccountingDocumentPrintSource
{
    Task<VoucherSnapshot?> GetVoucherAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken);

    Task<JournalSnapshot?> GetJournalAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken);

    Task<AccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken);

    Task<PartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken);

    Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<SecurityUser?> GetUserAsync(
        long companyId,
        long userId,
        CancellationToken cancellationToken);
}

public sealed class AccountingDocumentPrintSource(
    IVoucherDraftStore voucherStore,
    IJournalStore journalStore,
    IAccountStore accountStore,
    IPartyStore partyStore,
    CompanySettingsService companySettingsService,
    IUserIdentityStore userIdentityStore) : IAccountingDocumentPrintSource
{
    public Task<VoucherSnapshot?> GetVoucherAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken) =>
        voucherStore.GetAsync(companyId, voucherId, cancellationToken);

    public Task<JournalSnapshot?> GetJournalAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken) =>
        journalStore.GetAsync(companyId, journalId, cancellationToken);

    public Task<AccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken) =>
        accountStore.GetAsync(companyId, accountId, cancellationToken);

    public Task<PartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken) =>
        partyStore.GetAsync(companyId, partyId, cancellationToken);

    public Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        companySettingsService.GetCompanyAsync(companyId, cancellationToken);

    public async Task<SecurityUser?> GetUserAsync(
        long companyId,
        long userId,
        CancellationToken cancellationToken)
    {
        var user = await userIdentityStore.FindByIdAsync(userId, cancellationToken);
        return user?.CompanyId == companyId ? user : null;
    }
}

public sealed class AccountingDocumentPrintModelService(
    IAccountingDocumentPrintSource source,
    TimeProvider timeProvider,
    IOutputDeliveryAuditStore? outputAuditStore = null)
{
    public Task<AccountingDocumentPrintResult<VoucherDocumentPrintSnapshot>> ReceiptAsync(
        AccountingDocumentPrintActor actor,
        long voucherId,
        CancellationToken cancellationToken) =>
        VoucherAsync(
            actor,
            voucherId,
            VoucherType.Receipt,
            PermissionKeys.ReceiptPrint,
            cancellationToken);

    public Task<AccountingDocumentPrintResult<VoucherDocumentPrintSnapshot>> PaymentAsync(
        AccountingDocumentPrintActor actor,
        long voucherId,
        CancellationToken cancellationToken) =>
        VoucherAsync(
            actor,
            voucherId,
            VoucherType.Payment,
            PermissionKeys.PaymentPrint,
            cancellationToken);

    public async Task<AccountingDocumentPrintResult<JournalDocumentPrintSnapshot>> JournalAsync(
        AccountingDocumentPrintActor actor,
        long journalId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(PermissionKeys.JournalView))
        {
            return Forbidden<JournalDocumentPrintSnapshot>();
        }

        var journal = await source.GetJournalAsync(actor.CompanyId, journalId, cancellationToken);
        if (journal is null)
        {
            return NotFound<JournalDocumentPrintSnapshot>();
        }

        if (journal.Status == JournalStatus.Draft)
        {
            return Conflict<JournalDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.OfficialDocumentRequired,
                "Official Journal output is available only after posting.");
        }

        if (string.IsNullOrWhiteSpace(journal.JournalNo) ||
            journal.PostedByUserId is null ||
            journal.PostedAtUtc is null ||
            journal.Lines.Count == 0 ||
            journal.TotalDebit != journal.TotalCredit)
        {
            return IntegrityFault<JournalDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                "The stored Journal is incomplete or unbalanced for official output.");
        }

        if (journal.JournalType == JournalType.Reversal &&
            (journal.ReversalOfJournalEntryId is null ||
             string.IsNullOrWhiteSpace(journal.ReversalReason)))
        {
            return IntegrityFault<JournalDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                "The reversal Journal is missing its original-Journal identity or reversal reason.");
        }

        var isReprint = outputAuditStore is not null &&
            await outputAuditStore.HasPriorPrintAsync(
                actor.CompanyId,
                OutputDeliveryEntityTypes.JournalEntry,
                journal.Id,
                cancellationToken);
        var contextResult = await ResolveContextAsync(
            actor,
            journal.JournalType == JournalType.Reversal ? "ReversalJournal" : "JournalVoucher",
            isReprint,
            cancellationToken);
        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<JournalDocumentPrintSnapshot>(
                contextResult.Issue?.Code ?? AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                contextResult.Issue?.Message ?? "The document print context is unavailable.");
        }

        var preparedBy = await ResolveUserAsync(
            actor.CompanyId,
            journal.CreatedByUserId,
            cancellationToken);
        var postedBy = await ResolveUserAsync(
            actor.CompanyId,
            journal.PostedByUserId.Value,
            cancellationToken);
        if (preparedBy is null || postedBy is null)
        {
            return IntegrityFault<JournalDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.UserIdentityMissing,
                "The Journal prepared/posted user identity is unavailable.");
        }

        var masterData = await ResolveMasterDataAsync(
            actor.CompanyId,
            journal.Lines.Select(line => line.AccountId),
            journal.Lines.Where(line => line.PartyId.HasValue).Select(line => line.PartyId!.Value),
            cancellationToken);
        if (masterData.Issue is not null)
        {
            return IntegrityFault<JournalDocumentPrintSnapshot>(
                masterData.Issue.Code,
                masterData.Issue.Message);
        }

        var accountingLines = journal.Lines
            .OrderBy(line => line.LineNo)
            .Select(line => ToPrintLine(line, masterData))
            .ToArray();

        var snapshot = new JournalDocumentPrintSnapshot(
            contextResult.Context,
            journal.Id,
            journal.JournalNo!,
            journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.ReferenceNo,
            journal.Description,
            journal.Status,
            journal.ReversalOfJournalEntryId,
            journal.ReversalReason,
            preparedBy,
            journal.CreatedAtUtc,
            postedBy,
            journal.PostedAtUtc.Value,
            accountingLines,
            journal.TotalDebit,
            journal.TotalCredit);

        return Success(snapshot);
    }

    private async Task<AccountingDocumentPrintResult<VoucherDocumentPrintSnapshot>> VoucherAsync(
        AccountingDocumentPrintActor actor,
        long voucherId,
        VoucherType expectedType,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(requiredPermission))
        {
            return Forbidden<VoucherDocumentPrintSnapshot>();
        }

        var voucher = await source.GetVoucherAsync(actor.CompanyId, voucherId, cancellationToken);
        if (voucher is null || voucher.VoucherType != expectedType)
        {
            return NotFound<VoucherDocumentPrintSnapshot>();
        }

        if (voucher.Status == VoucherStatus.Draft)
        {
            return Conflict<VoucherDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.OfficialDocumentRequired,
                "Official Voucher output is available only after posting.");
        }

        if (string.IsNullOrWhiteSpace(voucher.VoucherNo) ||
            voucher.JournalEntryId is null ||
            voucher.PostedByUserId is null ||
            voucher.PostedAtUtc is null ||
            voucher.Lines.Count == 0)
        {
            return IntegrityFault<VoucherDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                "The stored Voucher is missing official posting identity.");
        }

        var journal = await source.GetJournalAsync(
            actor.CompanyId,
            voucher.JournalEntryId.Value,
            cancellationToken);
        var expectedJournalType = expectedType == VoucherType.Receipt
            ? JournalType.Receipt
            : JournalType.Payment;

        if (journal is null ||
            journal.JournalType != expectedJournalType ||
            journal.Status == JournalStatus.Draft ||
            string.IsNullOrWhiteSpace(journal.JournalNo) ||
            !string.Equals(journal.JournalNo, voucher.VoucherNo, StringComparison.Ordinal) ||
            journal.Lines.Count == 0 ||
            journal.TotalDebit != voucher.Amount ||
            journal.TotalCredit != voucher.Amount)
        {
            return IntegrityFault<VoucherDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                "The Voucher-linked Journal is missing or inconsistent with the official Voucher.");
        }

        var documentType = expectedType == VoucherType.Receipt
            ? "ReceiptVoucher"
            : "PaymentVoucher";
        var isReprint = outputAuditStore is not null &&
            await outputAuditStore.HasPriorPrintAsync(
                actor.CompanyId,
                OutputDeliveryEntityTypes.Voucher,
                voucher.Id,
                cancellationToken);
        var contextResult = await ResolveContextAsync(
            actor,
            documentType,
            isReprint,
            cancellationToken);
        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<VoucherDocumentPrintSnapshot>(
                contextResult.Issue?.Code ?? AccountingDocumentPrintIssueCodes.SourceIntegrityFault,
                contextResult.Issue?.Message ?? "The document print context is unavailable.");
        }

        var preparedBy = await ResolveUserAsync(
            actor.CompanyId,
            voucher.CreatedByUserId,
            cancellationToken);
        var postedBy = await ResolveUserAsync(
            actor.CompanyId,
            voucher.PostedByUserId.Value,
            cancellationToken);
        if (preparedBy is null || postedBy is null)
        {
            return IntegrityFault<VoucherDocumentPrintSnapshot>(
                AccountingDocumentPrintIssueCodes.UserIdentityMissing,
                "The Voucher prepared/posted user identity is unavailable.");
        }

        var accountIds = voucher.Lines
            .Select(line => line.AccountId)
            .Append(voucher.CashBankAccountId)
            .Concat(journal.Lines.Select(line => line.AccountId));
        var partyIds = voucher.Lines
            .Where(line => line.PartyId.HasValue)
            .Select(line => line.PartyId!.Value)
            .Concat(journal.Lines.Where(line => line.PartyId.HasValue).Select(line => line.PartyId!.Value));

        if (voucher.PrimaryPartyId is { } primaryPartyId)
        {
            partyIds = partyIds.Append(primaryPartyId);
        }

        var masterData = await ResolveMasterDataAsync(
            actor.CompanyId,
            accountIds,
            partyIds,
            cancellationToken);
        if (masterData.Issue is not null)
        {
            return IntegrityFault<VoucherDocumentPrintSnapshot>(
                masterData.Issue.Code,
                masterData.Issue.Message);
        }

        var cashBankAccount = masterData.Accounts[voucher.CashBankAccountId];
        var primaryParty = voucher.PrimaryPartyId is { } partyId
            ? masterData.Parties[partyId]
            : null;

        var allocations = voucher.Lines
            .OrderBy(line => line.LineNo)
            .Select(line => new VoucherAllocationPrintLineSnapshot(
                line.LineNo,
                masterData.Accounts[line.AccountId],
                line.PartyId is { } allocationPartyId
                    ? masterData.Parties[allocationPartyId]
                    : null,
                line.Description,
                line.ReferenceNo,
                line.Amount))
            .ToArray();

        var accountingLines = journal.Lines
            .OrderBy(line => line.LineNo)
            .Select(line => ToPrintLine(line, masterData))
            .ToArray();

        var snapshot = new VoucherDocumentPrintSnapshot(
            contextResult.Context,
            voucher.Id,
            voucher.VoucherType,
            voucher.VoucherNo!,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.Status,
            cashBankAccount,
            primaryParty,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            voucher.PaymentMethod.ToString(),
            voucher.Description,
            voucher.Amount,
            journal.Id,
            journal.JournalNo!,
            preparedBy,
            voucher.CreatedAtUtc,
            postedBy,
            voucher.PostedAtUtc.Value,
            allocations,
            accountingLines,
            journal.TotalDebit,
            journal.TotalCredit);

        return Success(snapshot);
    }

    private async Task<ContextResolution> ResolveContextAsync(
        AccountingDocumentPrintActor actor,
        string documentType,
        bool isReprint,
        CancellationToken cancellationToken)
    {
        var company = await source.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return new ContextResolution(
                null,
                new AccountingDocumentPrintIssue(
                    AccountingDocumentPrintIssueCodes.CompanyProfileMissing,
                    "The authenticated company profile is unavailable for document output."));
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return new ContextResolution(
                null,
                new AccountingDocumentPrintIssue(
                    AccountingDocumentPrintIssueCodes.CompanyPolicyInvalid,
                    "The company output policy is not the approved JOD three-decimal policy."));
        }

        var generatedBy = await ResolveUserAsync(
            actor.CompanyId,
            actor.UserId,
            cancellationToken);
        if (generatedBy is null)
        {
            return new ContextResolution(
                null,
                new AccountingDocumentPrintIssue(
                    AccountingDocumentPrintIssueCodes.UserIdentityMissing,
                    "The print-request user identity is unavailable."));
        }

        var companySnapshot = new DocumentPrintCompanySnapshot(
            company.Id,
            company.Code,
            company.NameEn,
            company.NameAr,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            company.ReportHeaderEn,
            company.ReportHeaderAr,
            company.ReportLogoAssetName);

        return new ContextResolution(
            new AccountingDocumentPrintContext(
                companySnapshot,
                documentType,
                timeProvider.GetUtcNow().UtcDateTime,
                generatedBy,
                isReprint),
            null);
    }

    private async Task<MasterDataResolution> ResolveMasterDataAsync(
        long companyId,
        IEnumerable<long> accountIds,
        IEnumerable<long> partyIds,
        CancellationToken cancellationToken)
    {
        var accounts = new Dictionary<long, DocumentPrintAccountSnapshot>();
        foreach (var accountId in accountIds.Distinct())
        {
            var account = await source.GetAccountAsync(companyId, accountId, cancellationToken);
            if (account is null)
            {
                return MasterDataResolution.Failure(
                    $"Account {accountId} is unavailable for official document output.");
            }

            accounts.Add(
                accountId,
                new DocumentPrintAccountSnapshot(
                    account.Id,
                    account.Code,
                    account.NameEn,
                    account.NameAr));
        }

        var parties = new Dictionary<long, DocumentPrintPartySnapshot>();
        foreach (var partyId in partyIds.Distinct())
        {
            var party = await source.GetPartyAsync(companyId, partyId, cancellationToken);
            if (party is null)
            {
                return MasterDataResolution.Failure(
                    $"Party {partyId} is unavailable for official document output.");
            }

            parties.Add(
                partyId,
                new DocumentPrintPartySnapshot(
                    party.Id,
                    party.PartyCode,
                    party.PartyType.ToString(),
                    party.NameEn,
                    party.NameAr));
        }

        return MasterDataResolution.Success(accounts, parties);
    }

    private async Task<DocumentPrintUserSnapshot?> ResolveUserAsync(
        long companyId,
        long userId,
        CancellationToken cancellationToken)
    {
        var user = await source.GetUserAsync(companyId, userId, cancellationToken);
        return user is null
            ? null
            : new DocumentPrintUserSnapshot(user.Id, user.DisplayName);
    }

    private static AccountingDocumentPrintLineSnapshot ToPrintLine(
        JournalLineSnapshot line,
        MasterDataResolution masterData) =>
        new(
            line.LineNo,
            masterData.Accounts[line.AccountId],
            line.PartyId is { } partyId ? masterData.Parties[partyId] : null,
            line.Description,
            line.ReferenceNo,
            line.Debit,
            line.Credit);

    private static AccountingDocumentPrintResult<T> Success<T>(T value) =>
        new(AccountingDocumentPrintOperationStatus.Success, value, []);

    private static AccountingDocumentPrintResult<T> Forbidden<T>() =>
        new(AccountingDocumentPrintOperationStatus.Forbidden, default, []);

    private static AccountingDocumentPrintResult<T> NotFound<T>() =>
        new(AccountingDocumentPrintOperationStatus.NotFound, default, []);

    private static AccountingDocumentPrintResult<T> Conflict<T>(
        string code,
        string message) =>
        new(
            AccountingDocumentPrintOperationStatus.Conflict,
            default,
            [new AccountingDocumentPrintIssue(code, message)]);

    private static AccountingDocumentPrintResult<T> IntegrityFault<T>(
        string code,
        string message) =>
        new(
            AccountingDocumentPrintOperationStatus.IntegrityFault,
            default,
            [new AccountingDocumentPrintIssue(code, message)]);

    private sealed record ContextResolution(
        AccountingDocumentPrintContext? Context,
        AccountingDocumentPrintIssue? Issue);

    private sealed record MasterDataResolution(
        IReadOnlyDictionary<long, DocumentPrintAccountSnapshot> Accounts,
        IReadOnlyDictionary<long, DocumentPrintPartySnapshot> Parties,
        AccountingDocumentPrintIssue? Issue)
    {
        public static MasterDataResolution Success(
            IReadOnlyDictionary<long, DocumentPrintAccountSnapshot> accounts,
            IReadOnlyDictionary<long, DocumentPrintPartySnapshot> parties) =>
            new(accounts, parties, null);

        public static MasterDataResolution Failure(string message) =>
            new(
                new Dictionary<long, DocumentPrintAccountSnapshot>(),
                new Dictionary<long, DocumentPrintPartySnapshot>(),
                new AccountingDocumentPrintIssue(
                    AccountingDocumentPrintIssueCodes.MasterDataMissing,
                    message));
    }
}
