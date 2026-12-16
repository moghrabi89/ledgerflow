using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Domain.Purchasing;

public enum DuplicateInvoiceDecision : byte
{
    NotDuplicate = 0,
    SameSupplierAndNumber = 1,
    SameFingerprint = 2
}

public sealed record SupplierInvoiceIdentity(
    long SupplierPartyId,
    string NormalizedNumber,
    string Fingerprint);

public static class SupplierInvoiceFingerprint
{
    public static string NormalizeNumber(string? invoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(invoiceNumber.Length);
        foreach (var character in invoiceNumber)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    public static string Compute(
        long companyId,
        long supplierPartyId,
        string? invoiceNumber,
        DateOnly invoiceDate,
        string currencyCode,
        decimal grossAmount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);

        var normalized = NormalizeNumber(invoiceNumber);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Supplier invoice number is required.", nameof(invoiceNumber));
        }

        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{companyId}|{supplierPartyId}|{normalized}|{invoiceDate:yyyy-MM-dd}|{currencyCode.Trim().ToUpperInvariant()}|{grossAmount:0.000000}");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static DuplicateInvoiceDecision Evaluate(
        SupplierInvoiceIdentity candidate,
        IEnumerable<SupplierInvoiceIdentity> existing)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(existing);

        var decision = DuplicateInvoiceDecision.NotDuplicate;

        foreach (var item in existing)
        {
            if (string.Equals(item.Fingerprint, candidate.Fingerprint, StringComparison.Ordinal))
            {
                return DuplicateInvoiceDecision.SameFingerprint;
            }

            if (item.SupplierPartyId == candidate.SupplierPartyId &&
                string.Equals(item.NormalizedNumber, candidate.NormalizedNumber, StringComparison.Ordinal))
            {
                decision = DuplicateInvoiceDecision.SameSupplierAndNumber;
            }
        }

        return decision;
    }
}
