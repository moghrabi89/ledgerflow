using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Domain.Sales;

public enum DuplicateCustomerDocumentDecision : byte
{
    NotDuplicate = 0,
    SameCustomerKindAndNumber = 1,
    ExactReplay = 2
}

public sealed record CustomerDocumentIdentity(
    long CustomerPartyId,
    CustomerDocumentKind Kind,
    string NormalizedNumber,
    string Fingerprint);

public static class CustomerDocumentIdentityRules
{
    public const int MaximumNumberLength = 100;

    public static string NormalizeNumber(string? documentNumber)
    {
        if (string.IsNullOrWhiteSpace(documentNumber))
        {
            return string.Empty;
        }

        var trimmed = documentNumber.Trim();
        var builder = new StringBuilder(trimmed.Length);
        var inWhitespace = false;

        foreach (var character in trimmed)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!inWhitespace)
                {
                    builder.Append(' ');
                    inWhitespace = true;
                }
            }
            else
            {
                builder.Append(char.ToUpperInvariant(character));
                inWhitespace = false;
            }
        }

        return builder.ToString();
    }

    public static string Fingerprint(
        long companyId,
        long customerPartyId,
        CustomerDocumentKind kind,
        string? documentNumber,
        DateOnly documentDate,
        string currencyCode,
        decimal grossTotal)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Customer document kind is not supported.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);

        var normalized = NormalizeNumber(documentNumber);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Customer document number is required.", nameof(documentNumber));
        }

        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{companyId}|{customerPartyId}|{(byte)kind}|{normalized}|{documentDate:yyyy-MM-dd}|{currencyCode.Trim().ToUpperInvariant()}|{grossTotal:0.000000}");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static DuplicateCustomerDocumentDecision Evaluate(
        CustomerDocumentIdentity candidate,
        IEnumerable<CustomerDocumentIdentity> existing)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(existing);

        var decision = DuplicateCustomerDocumentDecision.NotDuplicate;

        foreach (var item in existing)
        {
            if (string.Equals(item.Fingerprint, candidate.Fingerprint, StringComparison.Ordinal))
            {
                return DuplicateCustomerDocumentDecision.ExactReplay;
            }

            if (item.CustomerPartyId == candidate.CustomerPartyId &&
                item.Kind == candidate.Kind &&
                string.Equals(item.NormalizedNumber, candidate.NormalizedNumber, StringComparison.Ordinal))
            {
                decision = DuplicateCustomerDocumentDecision.SameCustomerKindAndNumber;
            }
        }

        return decision;
    }
}
