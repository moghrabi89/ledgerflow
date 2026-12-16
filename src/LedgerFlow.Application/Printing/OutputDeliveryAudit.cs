using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Application.Printing;

public static class OutputDeliveryAuditEventTypes
{
    public const string PrintSubmitted = "DOCUMENT_PRINT_SUBMITTED";
    public const string ReprintSubmitted = "DOCUMENT_REPRINT_SUBMITTED";
    public const string PdfExported = "DOCUMENT_PDF_EXPORTED";
}

public static class OutputDeliveryEntityTypes
{
    public const string Voucher = "Voucher";
    public const string JournalEntry = "JournalEntry";
}

public static class OutputDeliveryAuditIssueCodes
{
    public const string InvalidRequest = "OUTPUT_DELIVERY_INVALID";
    public const string ResourceNotFound = "OUTPUT_DELIVERY_RESOURCE_NOT_FOUND";
    public const string OfficialDocumentRequired = "OUTPUT_DELIVERY_OFFICIAL_DOCUMENT_REQUIRED";
    public const string SourceIntegrityFault = "OUTPUT_DELIVERY_SOURCE_INTEGRITY_FAULT";
    public const string DeliveryIdReuseMismatch = "OUTPUT_DELIVERY_ID_REUSE_MISMATCH";
}

public enum OutputDeliveryKind
{
    Print = 0,
    PdfExport = 1
}

public enum OutputDeliveryAuditOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    ValidationFailed = 4,
    IntegrityFault = 5
}

public enum OutputDeliveryAuditStoreStatus
{
    Success = 0,
    DeliveryIdConflict = 1
}

public sealed record OutputDeliveryAuditActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid DeliveryId,
    DateTime OccurredAtUtc);

public sealed record OutputDeliveryAuditCommand(
    OutputDeliveryKind Kind,
    string TraceIdentity,
    string ApplicationVersion,
    string? ArtifactSha256,
    string? ClientMachine);

public sealed record OutputDeliveryAuditIssue(
    string Code,
    string Message);

public sealed record OutputDeliveryAuditSnapshot(
    long AuditEventId,
    string EventType,
    bool IsReprint,
    Guid DeliveryId,
    string EntityType,
    long EntityId,
    string DocumentNo,
    DateTime OccurredAtUtc,
    string TraceIdentity);

public sealed record OutputDeliveryAuditResult(
    OutputDeliveryAuditOperationStatus Status,
    OutputDeliveryAuditSnapshot? Value,
    IReadOnlyList<OutputDeliveryAuditIssue> Issues);

public sealed record OutputDeliveryAuditWrite(
    long CompanyId,
    long UserId,
    Guid DeliveryId,
    DateTime OccurredAtUtc,
    string EntityType,
    long EntityId,
    string DocumentNo,
    OutputDeliveryKind Kind,
    string TraceIdentity,
    string ApplicationVersion,
    string? ArtifactSha256,
    string? ClientMachine);

public sealed record OutputDeliveryAuditStoreResult(
    OutputDeliveryAuditStoreStatus Status,
    OutputDeliveryAuditSnapshot? Value);

public interface IOutputDeliveryAuditStore
{
    Task<bool> HasPriorPrintAsync(
        long companyId,
        string entityType,
        long entityId,
        CancellationToken cancellationToken);

    Task<OutputDeliveryAuditStoreResult> RecordAsync(
        OutputDeliveryAuditWrite write,
        CancellationToken cancellationToken);
}

public sealed class OutputDeliveryAuditService(
    IAccountingDocumentPrintSource source,
    IOutputDeliveryAuditStore store)
{
    public async Task<OutputDeliveryAuditResult> RecordVoucherAsync(
        OutputDeliveryAuditActor actor,
        long voucherId,
        OutputDeliveryAuditCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var validation = ValidateCommand(command);
        if (validation is not null)
        {
            return Invalid(validation);
        }

        var voucher = await source.GetVoucherAsync(
            actor.CompanyId,
            voucherId,
            cancellationToken);
        if (voucher is null)
        {
            return NotFound();
        }

        var requiredPermission = voucher.VoucherType switch
        {
            VoucherType.Receipt => PermissionKeys.ReceiptPrint,
            VoucherType.Payment => PermissionKeys.PaymentPrint,
            _ => null
        };
        if (requiredPermission is null)
        {
            return IntegrityFault(
                "The Voucher type is not eligible for official output delivery.");
        }

        if (!actor.Permissions.Contains(requiredPermission))
        {
            return Forbidden();
        }

        if (voucher.Status == VoucherStatus.Draft)
        {
            return Conflict(
                OutputDeliveryAuditIssueCodes.OfficialDocumentRequired,
                "Output delivery may be audited only for an official posted/reversed Voucher.");
        }

        if (string.IsNullOrWhiteSpace(voucher.VoucherNo))
        {
            return IntegrityFault(
                "The Voucher has no official document number for output audit.");
        }

        var traceIdentity = string.Create(
            CultureInfo.InvariantCulture,
            $"Voucher:{voucher.Id}:{voucher.VoucherNo}");
        if (!string.Equals(command.TraceIdentity, traceIdentity, StringComparison.Ordinal))
        {
            return Invalid(
                new OutputDeliveryAuditIssue(
                    OutputDeliveryAuditIssueCodes.InvalidRequest,
                    "TraceIdentity does not match the authoritative Voucher identity."));
        }

        return await PersistAsync(
            actor,
            command,
            OutputDeliveryEntityTypes.Voucher,
            voucher.Id,
            voucher.VoucherNo,
            cancellationToken);
    }

    public async Task<OutputDeliveryAuditResult> RecordJournalAsync(
        OutputDeliveryAuditActor actor,
        long journalId,
        OutputDeliveryAuditCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var validation = ValidateCommand(command);
        if (validation is not null)
        {
            return Invalid(validation);
        }

        if (!actor.Permissions.Contains(PermissionKeys.JournalView))
        {
            return Forbidden();
        }

        var journal = await source.GetJournalAsync(
            actor.CompanyId,
            journalId,
            cancellationToken);
        if (journal is null)
        {
            return NotFound();
        }

        if (journal.Status == JournalStatus.Draft)
        {
            return Conflict(
                OutputDeliveryAuditIssueCodes.OfficialDocumentRequired,
                "Output delivery may be audited only for an official posted/reversal Journal.");
        }

        if (string.IsNullOrWhiteSpace(journal.JournalNo))
        {
            return IntegrityFault(
                "The Journal has no official document number for output audit.");
        }

        var traceIdentity = string.Create(
            CultureInfo.InvariantCulture,
            $"Journal:{journal.Id}:{journal.JournalNo}");
        if (!string.Equals(command.TraceIdentity, traceIdentity, StringComparison.Ordinal))
        {
            return Invalid(
                new OutputDeliveryAuditIssue(
                    OutputDeliveryAuditIssueCodes.InvalidRequest,
                    "TraceIdentity does not match the authoritative Journal identity."));
        }

        return await PersistAsync(
            actor,
            command,
            OutputDeliveryEntityTypes.JournalEntry,
            journal.Id,
            journal.JournalNo,
            cancellationToken);
    }

    private async Task<OutputDeliveryAuditResult> PersistAsync(
        OutputDeliveryAuditActor actor,
        OutputDeliveryAuditCommand command,
        string entityType,
        long entityId,
        string documentNo,
        CancellationToken cancellationToken)
    {
        var persisted = await store.RecordAsync(
            new OutputDeliveryAuditWrite(
                actor.CompanyId,
                actor.UserId,
                actor.DeliveryId,
                actor.OccurredAtUtc,
                entityType,
                entityId,
                documentNo,
                command.Kind,
                command.TraceIdentity,
                command.ApplicationVersion,
                NormalizeHash(command.ArtifactSha256),
                command.ClientMachine),
            cancellationToken);

        if (persisted.Status == OutputDeliveryAuditStoreStatus.DeliveryIdConflict)
        {
            return Conflict(
                OutputDeliveryAuditIssueCodes.DeliveryIdReuseMismatch,
                "DeliveryId was previously used for different output-delivery material.");
        }

        return persisted.Value is null
            ? IntegrityFault("The output-delivery audit store returned no durable result.")
            : new OutputDeliveryAuditResult(
                OutputDeliveryAuditOperationStatus.Success,
                persisted.Value,
                []);
    }

    private static OutputDeliveryAuditIssue? ValidateCommand(
        OutputDeliveryAuditCommand command)
    {
        if (!Enum.IsDefined(command.Kind))
        {
            return InvalidIssue("Output delivery kind is invalid.");
        }

        if (string.IsNullOrWhiteSpace(command.TraceIdentity) ||
            command.TraceIdentity.Length > 240)
        {
            return InvalidIssue("TraceIdentity is required and must be at most 240 characters.");
        }

        if (string.IsNullOrWhiteSpace(command.ApplicationVersion) ||
            command.ApplicationVersion.Length > 64)
        {
            return InvalidIssue("ApplicationVersion is required and must be at most 64 characters.");
        }

        if (command.ClientMachine?.Length > 128)
        {
            return InvalidIssue("ClientMachine must be at most 128 characters.");
        }

        var hash = NormalizeHash(command.ArtifactSha256);
        if (command.Kind == OutputDeliveryKind.Print && hash is not null)
        {
            return InvalidIssue("Print delivery must not claim a PDF artifact hash.");
        }

        if (command.Kind == OutputDeliveryKind.PdfExport &&
            (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit)))
        {
            return InvalidIssue("PDF export requires a 64-character SHA-256 artifact hash.");
        }

        return null;
    }

    private static string? NormalizeHash(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim().ToUpperInvariant();

    private static OutputDeliveryAuditIssue InvalidIssue(string message) =>
        new(OutputDeliveryAuditIssueCodes.InvalidRequest, message);

    private static OutputDeliveryAuditResult Forbidden() =>
        new(OutputDeliveryAuditOperationStatus.Forbidden, null, []);

    private static OutputDeliveryAuditResult NotFound() =>
        new(
            OutputDeliveryAuditOperationStatus.NotFound,
            null,
            [new OutputDeliveryAuditIssue(
                OutputDeliveryAuditIssueCodes.ResourceNotFound,
                "The accounting document is not available in the authenticated company.")]);

    private static OutputDeliveryAuditResult Invalid(OutputDeliveryAuditIssue issue) =>
        new(OutputDeliveryAuditOperationStatus.ValidationFailed, null, [issue]);

    private static OutputDeliveryAuditResult Conflict(
        string code,
        string message) =>
        new(
            OutputDeliveryAuditOperationStatus.Conflict,
            null,
            [new OutputDeliveryAuditIssue(code, message)]);

    private static OutputDeliveryAuditResult IntegrityFault(string message) =>
        new(
            OutputDeliveryAuditOperationStatus.IntegrityFault,
            null,
            [new OutputDeliveryAuditIssue(
                OutputDeliveryAuditIssueCodes.SourceIntegrityFault,
                message)]);
}
