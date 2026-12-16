using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Domain.Purchasing;

public enum DuplicateSupplierInvoiceDecision : byte
{
    NotDuplicate = 0,
    SameSupplierAndNumber = 1,
    ExactReplay = 2
}

public sealed record SupplierInvoiceIdentity(
    long SupplierPartyId,
    string NormalizedNumber,
    string Fingerprint);

public static class SupplierInvoiceIdentityRules
{
    public const int MaximumNumberLength = 100;

    public static string NormalizeNumber(string? supplierInvoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(supplierInvoiceNumber))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(supplierInvoiceNumber.Length);
        foreach (var character in supplierInvoiceNumber)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    public static string Fingerprint(
        long companyId,
        long supplierPartyId,
        string? supplierInvoiceNumber,
        DateOnly invoiceDate,
        string currencyCode,
        decimal grossAmount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);

        var normalized = NormalizeNumber(supplierInvoiceNumber);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Supplier invoice number is required.", nameof(supplierInvoiceNumber));
        }

        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{companyId}|{supplierPartyId}|{normalized}|{invoiceDate:yyyy-MM-dd}|{currencyCode.Trim().ToUpperInvariant()}|{grossAmount:0.000000}");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static DuplicateSupplierInvoiceDecision Evaluate(
        SupplierInvoiceIdentity candidate,
        IEnumerable<SupplierInvoiceIdentity> existing)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(existing);

        var decision = DuplicateSupplierInvoiceDecision.NotDuplicate;

        foreach (var item in existing)
        {
            if (string.Equals(item.Fingerprint, candidate.Fingerprint, StringComparison.Ordinal))
            {
                return DuplicateSupplierInvoiceDecision.ExactReplay;
            }

            if (item.SupplierPartyId == candidate.SupplierPartyId &&
                string.Equals(item.NormalizedNumber, candidate.NormalizedNumber, StringComparison.Ordinal))
            {
                decision = DuplicateSupplierInvoiceDecision.SameSupplierAndNumber;
            }
        }

        return decision;
    }
}
