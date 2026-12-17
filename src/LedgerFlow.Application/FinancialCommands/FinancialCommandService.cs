using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Application.FinancialCommands;

public static class FinancialCommandTypes
{
    public const string PostManualJournal = "PostManualJournal";
    public const string PostReceiptVoucher = "PostReceiptVoucher";
    public const string PostPaymentVoucher = "PostPaymentVoucher";
    public const string ReverseReceiptVoucher = "ReverseReceiptVoucher";
    public const string ReversePaymentVoucher = "ReversePaymentVoucher";
    public const string ReverseJournal = "ReverseJournal";
    public const string PostFxRevaluation = "PostFxRevaluation";
    public const string ReverseFxRevaluation = "ReverseFxRevaluation";
    public const string PostTaxDocument = "PostTaxDocument";
    public const string ReverseTaxDocument = "ReverseTaxDocument";
    public const string PostSupplierDocument = "PostSupplierDocument";
    public const string ReverseSupplierDocument = "ReverseSupplierDocument";
    public const string AllocateSupplierSettlement = "AllocateSupplierSettlement";
    public const string PostCustomerDocument = "PostCustomerDocument";
    public const string ReverseCustomerDocument = "ReverseCustomerDocument";
    public const string AllocateCustomerSettlement = "AllocateCustomerSettlement";
}

public static class FinancialCommandTargetTypes
{
    public const string JournalEntry = "JournalEntry";
    public const string Voucher = "Voucher";
    public const string FxRevaluationRun = "FxRevaluationRun";
    public const string SupplierDocument = "SupplierDocument";
    public const string CustomerDocument = "CustomerDocument";
}

public static class FinancialCommandStates
{
    public const byte Pending = 0;
    public const byte Succeeded = 1;
}

public sealed record FinancialCommandSnapshot(
    Guid CommandId,
    long CompanyId,
    string CommandType,
    string TargetEntityType,
    long? TargetEntityId,
    byte[] RequestHash,
    byte Status,
    string? ResultPayloadJson,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public interface IFinancialCommandStore
{
    Task<FinancialCommandSnapshot?> GetAsync(
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken);
}

public enum FinancialCommandLookupStatus
{
    Success = 0,
    NotFound = 1,
    Incomplete = 2
}

public sealed record FinancialCommandLookupResult(
    FinancialCommandLookupStatus Status,
    FinancialCommandSnapshot? Command);

public sealed class FinancialCommandService(IFinancialCommandStore store)
{
    public async Task<FinancialCommandLookupResult> GetAsync(
        long companyId,
        long userId,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        var command = await store.GetAsync(companyId, commandId, cancellationToken);
        if (command is null || command.CreatedByUserId != userId)
        {
            return new FinancialCommandLookupResult(FinancialCommandLookupStatus.NotFound, null);
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson) ||
            command.CompletedAtUtc is null)
        {
            return new FinancialCommandLookupResult(FinancialCommandLookupStatus.Incomplete, command);
        }

        return new FinancialCommandLookupResult(FinancialCommandLookupStatus.Success, command);
    }
}

public static class FinancialCommandRequestHash
{
    public static byte[] ForManualJournalPost(long journalId, byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Manual Journal posting requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.PostManualJournal,
            "|",
            FinancialCommandTargetTypes.JournalEntry,
            "|",
            journalId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForReceiptVoucherPost(long voucherId, byte[] rowVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(voucherId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Receipt Voucher posting requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.PostReceiptVoucher,
            "|",
            FinancialCommandTargetTypes.Voucher,
            "|",
            voucherId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForPaymentVoucherPost(long voucherId, byte[] rowVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(voucherId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Payment Voucher posting requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.PostPaymentVoucher,
            "|",
            FinancialCommandTargetTypes.Voucher,
            "|",
            voucherId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForReceiptVoucherReversal(
        long voucherId,
        byte[] rowVersion,
        DateOnly postingDate,
        string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(voucherId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Receipt Voucher reversal requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Receipt Voucher reversal reason is required.", nameof(reason));
        }

        var normalizedReason = reason.Trim();
        var encodedReason = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedReason));
        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.ReverseReceiptVoucher,
            "|",
            FinancialCommandTargetTypes.Voucher,
            "|",
            voucherId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            encodedReason);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForPaymentVoucherReversal(
        long voucherId,
        byte[] rowVersion,
        DateOnly postingDate,
        string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(voucherId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Payment Voucher reversal requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Payment Voucher reversal reason is required.", nameof(reason));
        }

        var normalizedReason = reason.Trim();
        var encodedReason = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedReason));
        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.ReversePaymentVoucher,
            "|",
            FinancialCommandTargetTypes.Voucher,
            "|",
            voucherId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            encodedReason);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForJournalReversal(
        long journalId,
        DateOnly postingDate,
        string reason,
        byte[]? rowVersion = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(journalId, 1);

        if (rowVersion is not null && rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Journal reversal rowversion must be an 8-byte SQL Server rowversion token when supplied.",
                nameof(rowVersion));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Journal reversal reason is required.", nameof(reason));
        }

        var normalizedReason = reason.Trim();
        var encodedReason = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedReason));
        var material = rowVersion is null
            ? string.Concat(
                "LedgerFlow|FinancialCommand|v1|",
                FinancialCommandTypes.ReverseJournal,
                "|",
                FinancialCommandTargetTypes.JournalEntry,
                "|",
                journalId.ToString(CultureInfo.InvariantCulture),
                "|",
                postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "|",
                encodedReason)
            : string.Concat(
                "LedgerFlow|FinancialCommand|v1|",
                FinancialCommandTypes.ReverseJournal,
                "|",
                FinancialCommandTargetTypes.JournalEntry,
                "|",
                journalId.ToString(CultureInfo.InvariantCulture),
                "|",
                postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "|",
                encodedReason,
                "|",
                Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForSupplierDocumentPost(
        long supplierDocumentId,
        DateOnly postingDate,
        byte[] rowVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(supplierDocumentId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Supplier document posting requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.PostSupplierDocument,
            "|",
            FinancialCommandTargetTypes.SupplierDocument,
            "|",
            supplierDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForSupplierDocumentReversal(
        long supplierDocumentId,
        byte[] rowVersion,
        DateOnly postingDate,
        string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(supplierDocumentId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Supplier document reversal requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Supplier document reversal reason is required.", nameof(reason));
        }

        var normalizedReason = reason.Trim();
        var encodedReason = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedReason));
        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.ReverseSupplierDocument,
            "|",
            FinancialCommandTargetTypes.SupplierDocument,
            "|",
            supplierDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            encodedReason);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForSupplierSettlementAllocation(
        long supplierDocumentId,
        byte sourceKind,
        long sourceId,
        decimal amount,
        DateOnly allocationDate,
        byte[]? expectedRowVersion = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(supplierDocumentId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceId, 1);
        if (expectedRowVersion is not null && expectedRowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Supplier settlement allocation rowversion must be an 8-byte SQL Server rowversion token when supplied.",
                nameof(expectedRowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.AllocateSupplierSettlement,
            "|",
            FinancialCommandTargetTypes.SupplierDocument,
            "|",
            supplierDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            sourceKind.ToString(CultureInfo.InvariantCulture),
            "|",
            sourceId.ToString(CultureInfo.InvariantCulture),
            "|",
            amount.ToString("0.############################", CultureInfo.InvariantCulture),
            "|",
            allocationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            expectedRowVersion is not null ? Convert.ToHexString(expectedRowVersion) : string.Empty);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForCustomerDocumentPost(
        long customerDocumentId,
        DateOnly postingDate,
        byte[] rowVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(customerDocumentId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Customer document posting requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.PostCustomerDocument,
            "|",
            FinancialCommandTargetTypes.CustomerDocument,
            "|",
            customerDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForCustomerDocumentReversal(
        long customerDocumentId,
        byte[] rowVersion,
        DateOnly postingDate,
        string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(customerDocumentId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Customer document reversal requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Customer document reversal reason is required.", nameof(reason));
        }

        var normalizedReason = reason.Trim();
        var encodedReason = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedReason));
        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.ReverseCustomerDocument,
            "|",
            FinancialCommandTargetTypes.CustomerDocument,
            "|",
            customerDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            encodedReason);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    public static byte[] ForCustomerSettlementAllocation(
        long targetCustomerDocumentId,
        byte sourceKind,
        long sourceId,
        decimal amount,
        DateOnly allocationDate,
        byte[]? expectedRowVersion = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetCustomerDocumentId, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceId, 1);
        if (expectedRowVersion is not null && expectedRowVersion.Length != 8)
        {
            throw new ArgumentException(
                "Customer settlement allocation rowversion must be an 8-byte SQL Server rowversion token when supplied.",
                nameof(expectedRowVersion));
        }

        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|",
            FinancialCommandTypes.AllocateCustomerSettlement,
            "|",
            FinancialCommandTargetTypes.CustomerDocument,
            "|",
            targetCustomerDocumentId.ToString(CultureInfo.InvariantCulture),
            "|",
            sourceKind.ToString(CultureInfo.InvariantCulture),
            "|",
            sourceId.ToString(CultureInfo.InvariantCulture),
            "|",
            amount.ToString("0.############################", CultureInfo.InvariantCulture),
            "|",
            allocationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            expectedRowVersion is not null ? Convert.ToHexString(expectedRowVersion) : string.Empty);

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }
}
