using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LedgerFlow.Domain.EInvoicing;

public static class JoFotaraUbl21XmlBuilder
{
    public const string InvalidInvoiceUuidErrorCode = "EINV_INVALID_INVOICE_UUID";
    public const string InvalidDocumentHeaderErrorCode = "EINV_INVALID_DOCUMENT_HEADER";
    public const string InvalidSellerProfileErrorCode = "EINV_INVALID_SELLER_PROFILE";
    public const string InvalidBuyerProfileErrorCode = "EINV_INVALID_BUYER_PROFILE";
    public const string InvalidCreditNoteReferenceErrorCode = "EINV_INVALID_CREDIT_NOTE_REFERENCE";
    public const string InvoiceOriginalUuidForbiddenErrorCode = "EINV_INVOICE_ORIGINAL_UUID_FORBIDDEN";
    public const string InvalidLinesErrorCode = "EINV_INVALID_LINES";
    public const string LineQuantityPriceMismatchErrorCode = "EINV_LINE_QUANTITY_PRICE_MISMATCH";
    public const string LineAmountMismatchErrorCode = "EINV_LINE_AMOUNT_MISMATCH";
    public const string InvalidTaxCategoryErrorCode = "EINV_INVALID_TAX_CATEGORY";
    public const string TotalsMismatchErrorCode = "EINV_TOTALS_MISMATCH";

    private const string UblProfileId = "reporting:1.0";
    private const string JordanCountryCode = "JO";
    private const string JordanDinarCurrencyCode = "JOD";

    private static readonly XNamespace UblNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace ExtNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DeriveSubtypeCode(
        JoFotaraTaxpayerRegime regime,
        JoFotaraPaymentMeansCode paymentMeans)
    {
        if (!Enum.IsDefined(regime))
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                $"Seller taxpayer regime '{regime}' is not supported.");
        }

        if (!Enum.IsDefined(paymentMeans))
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                $"Payment means code '{paymentMeans}' is not supported.");
        }

        return (regime, paymentMeans) switch
        {
            (JoFotaraTaxpayerRegime.IncomeTax, JoFotaraPaymentMeansCode.Cash) => "011",
            (JoFotaraTaxpayerRegime.IncomeTax, JoFotaraPaymentMeansCode.Credit) => "021",
            (JoFotaraTaxpayerRegime.GeneralSalesTax, JoFotaraPaymentMeansCode.Cash) => "012",
            (JoFotaraTaxpayerRegime.GeneralSalesTax, JoFotaraPaymentMeansCode.Credit) => "022",
            (JoFotaraTaxpayerRegime.SpecialTax, JoFotaraPaymentMeansCode.Cash) => "013",
            (JoFotaraTaxpayerRegime.SpecialTax, JoFotaraPaymentMeansCode.Credit) => "023",
            _ => throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                $"Unsupported subtype combination for regime '{regime}' and payment means '{paymentMeans}'.")
        };
    }

    public static int GetCurrencyScale(string currencyCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);
        return string.Equals(currencyCode.Trim(), JordanDinarCurrencyCode, StringComparison.OrdinalIgnoreCase)
            ? 3
            : 2;
    }

    public static string MapBuyerSchemeCode(JoFotaraBuyerIdentifierScheme scheme) =>
        scheme switch
        {
            JoFotaraBuyerIdentifierScheme.NationalId => "NIN",
            JoFotaraBuyerIdentifierScheme.PersonalNumber => "PN",
            JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber => "TN",
            _ => throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                $"Buyer identifier scheme '{scheme}' is not supported.")
        };

    public static string MapTaxCategoryCode(JoFotaraTaxCategoryCode category) =>
        category switch
        {
            JoFotaraTaxCategoryCode.Standard => "S",
            JoFotaraTaxCategoryCode.Exempt => "Z",
            JoFotaraTaxCategoryCode.ZeroRated => "O",
            _ => throw new EInvoicingDomainException(
                InvalidTaxCategoryErrorCode,
                $"Tax category '{category}' is not supported.")
        };

    public static JoFotaraBuiltPayload Build(JoFotaraInvoiceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        ValidateHeader(input, out var documentNumber, out var currencyCode, out var scale, out var subtypeCode);
        ValidateSeller(input.Seller, out var sellerTaxNo, out var sellerActivityNo, out var sellerLegalName);
        ValidateBuyer(input.Buyer, out var buyerName, out var buyerCountryCode, out var buyerSchemeCode, out var buyerIdValue);
        ValidateDocumentTypeGuards(input, out var originalDocNo, out var creditNoteReason);
        var normalizedLines = ValidateAndNormalizeLines(input.Lines, scale);
        ValidateTotals(input, normalizedLines, scale);

        var document = BuildXmlDocument(
            input,
            documentNumber,
            currencyCode,
            scale,
            subtypeCode,
            sellerTaxNo,
            sellerActivityNo,
            sellerLegalName,
            buyerName,
            buyerCountryCode,
            buyerSchemeCode,
            buyerIdValue,
            originalDocNo,
            creditNoteReason,
            normalizedLines);

        var utf8Bytes = SerializeDeterministicUtf8(document);
        var ublXml = Utf8NoBom.GetString(utf8Bytes);
        var ublXmlBase64 = Convert.ToBase64String(utf8Bytes);
        var sha256Hex = Convert.ToHexStringLower(SHA256.HashData(utf8Bytes));

        return new JoFotaraBuiltPayload(
            input.InvoiceUuid,
            ublXml,
            ublXmlBase64,
            sha256Hex,
            subtypeCode);
    }

    private static void ValidateHeader(
        JoFotaraInvoiceInput input,
        out string documentNumber,
        out string currencyCode,
        out int scale,
        out string subtypeCode)
    {
        if (input.InvoiceUuid == Guid.Empty)
        {
            throw new EInvoicingDomainException(
                InvalidInvoiceUuidErrorCode,
                "Invoice UUID must be a non-empty GUID.");
        }

        if (string.IsNullOrWhiteSpace(input.DocumentNumber))
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                "Document number is required.");
        }

        if (input.IssueDate == default)
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                "Issue date is required.");
        }

        if (string.IsNullOrWhiteSpace(input.CurrencyCode))
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                "Currency code is required.");
        }

        currencyCode = input.CurrencyCode.Trim().ToUpperInvariant();
        if (currencyCode.Length != 3 || !currencyCode.All(char.IsAsciiLetterUpper))
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                $"Currency code '{input.CurrencyCode}' must be a 3-letter ISO 4217 code.");
        }

        if (!Enum.IsDefined(input.DocumentType))
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                $"Document type '{input.DocumentType}' is not supported.");
        }

        if (input.InvoiceCounterValue <= 0)
        {
            throw new EInvoicingDomainException(
                InvalidDocumentHeaderErrorCode,
                "Invoice counter value (ICV) must be a positive integer.");
        }

        if (input.Seller is null)
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                "Seller profile is required.");
        }

        if (input.Buyer is null)
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                "Buyer profile is required.");
        }

        documentNumber = input.DocumentNumber.Trim();
        scale = GetCurrencyScale(currencyCode);
        subtypeCode = DeriveSubtypeCode(input.Seller.TaxpayerRegime, input.PaymentMeans);
    }

    private static void ValidateSeller(
        JoFotaraSellerProfile seller,
        out string taxRegistrationNo,
        out string activityNumber,
        out string legalName)
    {
        if (string.IsNullOrWhiteSpace(seller.TaxRegistrationNo))
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                "Seller tax registration number is required.");
        }

        if (string.IsNullOrWhiteSpace(seller.ActivityNumber))
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                "Seller activity number (income source sequence) is required.");
        }

        if (string.IsNullOrWhiteSpace(seller.LegalName))
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                "Seller legal name is required.");
        }

        if (string.IsNullOrWhiteSpace(seller.CountryCode) ||
            !string.Equals(seller.CountryCode.Trim(), JordanCountryCode, StringComparison.OrdinalIgnoreCase))
        {
            throw new EInvoicingDomainException(
                InvalidSellerProfileErrorCode,
                $"Seller country code must be '{JordanCountryCode}' for Jordan e-invoicing.");
        }

        taxRegistrationNo = seller.TaxRegistrationNo.Trim();
        activityNumber = seller.ActivityNumber.Trim();
        legalName = seller.LegalName.Trim();
    }

    private static void ValidateBuyer(
        JoFotaraBuyerProfile buyer,
        out string buyerName,
        out string buyerCountryCode,
        out string? buyerSchemeCode,
        out string? buyerIdValue)
    {
        if (string.IsNullOrWhiteSpace(buyer.Name))
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                "Buyer name is required.");
        }

        if (string.IsNullOrWhiteSpace(buyer.CountryCode))
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                "Buyer country code is required.");
        }

        buyerCountryCode = buyer.CountryCode.Trim().ToUpperInvariant();
        if (buyerCountryCode.Length != 2 || !buyerCountryCode.All(char.IsAsciiLetterUpper))
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                $"Buyer country code '{buyer.CountryCode}' must be a 2-letter ISO 3166-1 alpha-2 code.");
        }

        var hasScheme = buyer.IdentifierScheme.HasValue;
        var hasValue = !string.IsNullOrWhiteSpace(buyer.IdentifierValue);

        if (hasScheme && !hasValue)
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                "Buyer identifier value is required when buyer identifier scheme is specified.");
        }

        if (!hasScheme && hasValue)
        {
            throw new EInvoicingDomainException(
                InvalidBuyerProfileErrorCode,
                "Buyer identifier scheme (NIN, PN, or TN) is required when buyer identifier value is provided.");
        }

        buyerName = buyer.Name.Trim();
        buyerSchemeCode = hasScheme ? MapBuyerSchemeCode(buyer.IdentifierScheme!.Value) : null;
        buyerIdValue = hasValue ? buyer.IdentifierValue!.Trim() : null;
    }

    private static void ValidateDocumentTypeGuards(
        JoFotaraInvoiceInput input,
        out string? originalDocumentNumber,
        out string? creditNoteReason)
    {
        if (input.DocumentType == JoFotaraDocumentTypeCode.CreditNote)
        {
            if (!input.OriginalInvoiceUuid.HasValue || input.OriginalInvoiceUuid.Value == Guid.Empty)
            {
                throw new EInvoicingDomainException(
                    InvalidCreditNoteReferenceErrorCode,
                    "Credit note (381) requires a valid non-empty original invoice UUID.");
            }

            if (string.IsNullOrWhiteSpace(input.OriginalDocumentNumber))
            {
                throw new EInvoicingDomainException(
                    InvalidCreditNoteReferenceErrorCode,
                    "Credit note (381) requires the original document number.");
            }

            if (string.IsNullOrWhiteSpace(input.CreditNoteReason))
            {
                throw new EInvoicingDomainException(
                    InvalidCreditNoteReferenceErrorCode,
                    "Credit note (381) requires a non-empty credit note reason.");
            }

            originalDocumentNumber = input.OriginalDocumentNumber.Trim();
            creditNoteReason = input.CreditNoteReason.Trim();
            return;
        }

        if (input.OriginalInvoiceUuid.HasValue)
        {
            throw new EInvoicingDomainException(
                InvoiceOriginalUuidForbiddenErrorCode,
                "Standard invoice (388) must not specify an original invoice UUID.");
        }

        originalDocumentNumber = null;
        creditNoteReason = null;
    }

    private static List<NormalizedLine> ValidateAndNormalizeLines(
        IReadOnlyList<JoFotaraInvoiceLineInput>? lines,
        int scale)
    {
        if (lines is null || lines.Count == 0)
        {
            throw new EInvoicingDomainException(
                InvalidLinesErrorCode,
                "At least one invoice line is required.");
        }

        var seenLineNumbers = new HashSet<int>();
        var normalized = new List<NormalizedLine>(lines.Count);

        foreach (var line in lines)
        {
            if (line is null)
            {
                throw new EInvoicingDomainException(
                    InvalidLinesErrorCode,
                    "Invoice lines cannot contain null entries.");
            }

            if (line.LineNumber <= 0)
            {
                throw new EInvoicingDomainException(
                    InvalidLinesErrorCode,
                    $"Line number '{line.LineNumber}' must be greater than zero.");
            }

            if (!seenLineNumbers.Add(line.LineNumber))
            {
                throw new EInvoicingDomainException(
                    InvalidLinesErrorCode,
                    $"Duplicate line number '{line.LineNumber}' is not allowed.");
            }

            if (string.IsNullOrWhiteSpace(line.Description))
            {
                throw new EInvoicingDomainException(
                    InvalidLinesErrorCode,
                    $"Line {line.LineNumber} requires a non-empty description.");
            }

            if (line.NetAmount < 0m || line.TaxAmount < 0m || line.GrossAmount < 0m)
            {
                throw new EInvoicingDomainException(
                    LineAmountMismatchErrorCode,
                    $"Line {line.LineNumber} amounts must be non-negative.");
            }

            var netRounded = RoundMoney(line.NetAmount, scale);
            var taxRounded = RoundMoney(line.TaxAmount, scale);
            var grossRounded = RoundMoney(line.GrossAmount, scale);

            if (netRounded + taxRounded != grossRounded)
            {
                throw new EInvoicingDomainException(
                    LineAmountMismatchErrorCode,
                    $"Line {line.LineNumber} violates NetAmount ({netRounded}) + TaxAmount ({taxRounded}) == GrossAmount ({grossRounded}).");
            }

            var hasQuantity = line.Quantity.HasValue;
            var hasUnitPrice = line.UnitPrice.HasValue;

            if (hasQuantity != hasUnitPrice)
            {
                throw new EInvoicingDomainException(
                    LineQuantityPriceMismatchErrorCode,
                    $"Line {line.LineNumber} must either specify both Quantity and UnitPrice or leave both null.");
            }

            decimal emittedQuantity;
            decimal emittedPriceAmount;

            if (!hasQuantity)
            {
                // Standalone line fallback when order quantity/unit price are null.
                emittedQuantity = 1.000m;
                emittedPriceAmount = netRounded;
            }
            else
            {
                if (line.Quantity!.Value <= 0m || line.UnitPrice!.Value <= 0m)
                {
                    throw new EInvoicingDomainException(
                        LineQuantityPriceMismatchErrorCode,
                        $"Line {line.LineNumber} Quantity and UnitPrice must both be greater than zero when provided.");
                }

                emittedQuantity = Math.Round(line.Quantity.Value, 3, MidpointRounding.ToEven);
                emittedPriceAmount = line.IsTaxInclusivePricing
                    ? RoundMoney(netRounded / emittedQuantity, scale)
                    : RoundMoney(line.UnitPrice.Value, scale);
            }

            var categoryCode = ValidateTaxCategory(line);

            normalized.Add(new NormalizedLine(
                line.LineNumber,
                line.Description.Trim(),
                emittedQuantity,
                emittedPriceAmount,
                netRounded,
                taxRounded,
                grossRounded,
                line.TaxRatePercent,
                line.TaxCategory,
                categoryCode,
                line.ExemptionReasonCode?.Trim(),
                line.ExemptionReasonText?.Trim()));
        }

        return normalized;
    }

    private static string ValidateTaxCategory(JoFotaraInvoiceLineInput line)
    {
        var categoryCode = MapTaxCategoryCode(line.TaxCategory);

        if (line.TaxRatePercent < 0m)
        {
            throw new EInvoicingDomainException(
                InvalidTaxCategoryErrorCode,
                $"Line {line.LineNumber} tax rate percent cannot be negative.");
        }

        if (line.TaxCategory == JoFotaraTaxCategoryCode.Standard)
        {
            if (line.TaxRatePercent <= 0m)
            {
                throw new EInvoicingDomainException(
                    InvalidTaxCategoryErrorCode,
                    $"Line {line.LineNumber} with Standard (S) tax category requires TaxRatePercent > 0.");
            }

            return categoryCode;
        }

        if (line.TaxRatePercent != 0m)
        {
            throw new EInvoicingDomainException(
                InvalidTaxCategoryErrorCode,
                $"Line {line.LineNumber} with {line.TaxCategory} ({categoryCode}) tax category requires TaxRatePercent == 0.");
        }

        if (string.IsNullOrWhiteSpace(line.ExemptionReasonCode) ||
            string.IsNullOrWhiteSpace(line.ExemptionReasonText))
        {
            throw new EInvoicingDomainException(
                InvalidTaxCategoryErrorCode,
                $"Line {line.LineNumber} with {line.TaxCategory} ({categoryCode}) tax category requires non-empty ExemptionReasonCode and ExemptionReasonText.");
        }

        return categoryCode;
    }

    private static void ValidateTotals(
        JoFotaraInvoiceInput input,
        IReadOnlyList<NormalizedLine> lines,
        int scale)
    {
        var expectedNet = RoundMoney(input.TotalNetAmount, scale);
        var expectedTax = RoundMoney(input.TotalTaxAmount, scale);
        var expectedGross = RoundMoney(input.TotalGrossAmount, scale);

        if (expectedNet + expectedTax != expectedGross)
        {
            throw new EInvoicingDomainException(
                TotalsMismatchErrorCode,
                $"Document totals violate TotalNetAmount ({expectedNet}) + TotalTaxAmount ({expectedTax}) == TotalGrossAmount ({expectedGross}).");
        }

        decimal sumNet = 0m;
        decimal sumTax = 0m;
        decimal sumGross = 0m;

        foreach (var line in lines)
        {
            sumNet += line.NetAmount;
            sumTax += line.TaxAmount;
            sumGross += line.GrossAmount;
        }

        sumNet = RoundMoney(sumNet, scale);
        sumTax = RoundMoney(sumTax, scale);
        sumGross = RoundMoney(sumGross, scale);

        if (sumNet != expectedNet || sumTax != expectedTax || sumGross != expectedGross)
        {
            throw new EInvoicingDomainException(
                TotalsMismatchErrorCode,
                $"Sum of line amounts (Net={sumNet}, Tax={sumTax}, Gross={sumGross}) does not match document totals (Net={expectedNet}, Tax={expectedTax}, Gross={expectedGross}).");
        }
    }

    private static XDocument BuildXmlDocument(
        JoFotaraInvoiceInput input,
        string documentNumber,
        string currencyCode,
        int scale,
        string subtypeCode,
        string sellerTaxNo,
        string sellerActivityNo,
        string sellerLegalName,
        string buyerName,
        string buyerCountryCode,
        string? buyerSchemeCode,
        string? buyerIdValue,
        string? originalDocumentNumber,
        string? creditNoteReason,
        IReadOnlyList<NormalizedLine> lines)
    {
        var totalNet = RoundMoney(input.TotalNetAmount, scale);
        var totalTax = RoundMoney(input.TotalTaxAmount, scale);
        var totalGross = RoundMoney(input.TotalGrossAmount, scale);

        var root = new XElement(
            UblNs + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", CacNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "cbc", CbcNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "ext", ExtNs.NamespaceName),
            new XElement(CbcNs + "ProfileID", UblProfileId),
            new XElement(CbcNs + "ID", documentNumber),
            new XElement(CbcNs + "UUID", input.InvoiceUuid.ToString("D", CultureInfo.InvariantCulture)),
            new XElement(CbcNs + "IssueDate", input.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(
                CbcNs + "InvoiceTypeCode",
                new XAttribute("name", subtypeCode),
                ((int)input.DocumentType).ToString(CultureInfo.InvariantCulture)),
            new XElement(CbcNs + "DocumentCurrencyCode", currencyCode),
            new XElement(CbcNs + "TaxCurrencyCode", currencyCode),
            new XElement(
                CacNs + "AdditionalDocumentReference",
                new XElement(CbcNs + "ID", "ICV"),
                new XElement(CbcNs + "UUID", input.InvoiceCounterValue.ToString(CultureInfo.InvariantCulture))));

        if (input.DocumentType == JoFotaraDocumentTypeCode.CreditNote)
        {
            root.Add(
                new XElement(
                    CacNs + "BillingReference",
                    new XElement(
                        CacNs + "InvoiceDocumentReference",
                        new XElement(CbcNs + "ID", originalDocumentNumber!),
                        new XElement(
                            CbcNs + "UUID",
                            input.OriginalInvoiceUuid!.Value.ToString("D", CultureInfo.InvariantCulture)))));
        }

        root.Add(BuildAccountingSupplierParty(input.Seller, sellerTaxNo, sellerLegalName));
        root.Add(BuildAccountingCustomerParty(input.Buyer, buyerName, buyerCountryCode, buyerSchemeCode, buyerIdValue));
        root.Add(BuildSellerSupplierParty(sellerActivityNo));
        root.Add(BuildPaymentMeans(input.PaymentMeans, creditNoteReason));
        root.Add(BuildDocumentTaxTotal(lines, currencyCode, scale, totalTax));
        root.Add(BuildLegalMonetaryTotal(currencyCode, scale, totalNet, totalGross));

        foreach (var line in lines)
        {
            root.Add(BuildInvoiceLine(line, currencyCode, scale));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static XElement BuildAccountingSupplierParty(
        JoFotaraSellerProfile seller,
        string sellerTaxNo,
        string sellerLegalName)
    {
        var address = new XElement(CacNs + "PostalAddress");
        AddIfNotEmpty(address, CbcNs + "CityName", seller.City);
        AddIfNotEmpty(address, CbcNs + "PostalZone", seller.PostalCode);
        AddIfNotEmpty(address, CbcNs + "CountrySubentityCode", seller.Governorate);
        address.Add(new XElement(CacNs + "Country", new XElement(CbcNs + "IdentificationCode", JordanCountryCode)));

        return new XElement(
            CacNs + "AccountingSupplierParty",
            new XElement(
                CacNs + "Party",
                address,
                new XElement(
                    CacNs + "PartyTaxScheme",
                    new XElement(CbcNs + "CompanyID", sellerTaxNo),
                    new XElement(
                        CacNs + "TaxScheme",
                        new XElement(CbcNs + "ID", "VAT"))),
                new XElement(
                    CacNs + "PartyLegalEntity",
                    new XElement(CbcNs + "RegistrationName", sellerLegalName))));
    }

    private static XElement BuildAccountingCustomerParty(
        JoFotaraBuyerProfile buyer,
        string buyerName,
        string buyerCountryCode,
        string? buyerSchemeCode,
        string? buyerIdValue)
    {
        var party = new XElement(CacNs + "Party");

        if (buyerSchemeCode is not null && buyerIdValue is not null)
        {
            party.Add(
                new XElement(
                    CacNs + "PartyIdentification",
                    new XElement(
                        CbcNs + "ID",
                        new XAttribute("schemeID", buyerSchemeCode),
                        buyerIdValue)));
        }

        var address = new XElement(CacNs + "PostalAddress");
        AddIfNotEmpty(address, CbcNs + "CityName", buyer.City);
        AddIfNotEmpty(address, CbcNs + "PostalZone", buyer.PostalCode);
        AddIfNotEmpty(address, CbcNs + "CountrySubentityCode", buyer.Governorate);
        address.Add(new XElement(CacNs + "Country", new XElement(CbcNs + "IdentificationCode", buyerCountryCode)));
        party.Add(address);

        party.Add(
            new XElement(
                CacNs + "PartyTaxScheme",
                new XElement(
                    CacNs + "TaxScheme",
                    new XElement(CbcNs + "ID", "VAT"))));

        party.Add(
            new XElement(
                CacNs + "PartyLegalEntity",
                new XElement(CbcNs + "RegistrationName", buyerName)));

        return new XElement(CacNs + "AccountingCustomerParty", party);
    }

    private static XElement BuildSellerSupplierParty(string sellerActivityNo) =>
        new(
            CacNs + "SellerSupplierParty",
            new XElement(
                CacNs + "Party",
                new XElement(
                    CacNs + "PartyIdentification",
                    new XElement(CbcNs + "ID", sellerActivityNo))));

    private static XElement BuildPaymentMeans(JoFotaraPaymentMeansCode paymentMeans, string? creditNoteReason)
    {
        var element = new XElement(
            CacNs + "PaymentMeans",
            new XElement(
                CbcNs + "PaymentMeansCode",
                new XAttribute("listID", "UN/ECE 4461"),
                ((int)paymentMeans).ToString(CultureInfo.InvariantCulture)));

        if (creditNoteReason is not null)
        {
            element.Add(new XElement(CbcNs + "InstructionNote", creditNoteReason));
        }

        return element;
    }

    private static XElement BuildDocumentTaxTotal(
        IReadOnlyList<NormalizedLine> lines,
        string currencyCode,
        int scale,
        decimal totalTax)
    {
        var taxTotal = new XElement(
            CacNs + "TaxTotal",
            new XElement(
                CbcNs + "TaxAmount",
                new XAttribute("currencyID", currencyCode),
                FormatAmount(totalTax, scale)));

        var groups = lines
            .GroupBy(line => (line.CategoryCode, line.TaxRatePercent, line.ExemptionReasonCode, line.ExemptionReasonText))
            .OrderBy(group => group.Key.CategoryCode, StringComparer.Ordinal)
            .ThenBy(group => group.Key.TaxRatePercent)
            .ThenBy(group => group.Key.ExemptionReasonCode ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(group => group.Key.ExemptionReasonText ?? string.Empty, StringComparer.Ordinal);

        foreach (var group in groups)
        {
            var taxableAmount = RoundMoney(group.Sum(line => line.NetAmount), scale);
            var taxAmount = RoundMoney(group.Sum(line => line.TaxAmount), scale);

            var taxCategory = BuildTaxCategoryElement(
                CacNs + "TaxCategory",
                group.Key.CategoryCode,
                group.Key.TaxRatePercent,
                group.Key.ExemptionReasonCode,
                group.Key.ExemptionReasonText);

            taxTotal.Add(
                new XElement(
                    CacNs + "TaxSubtotal",
                    new XElement(
                        CbcNs + "TaxableAmount",
                        new XAttribute("currencyID", currencyCode),
                        FormatAmount(taxableAmount, scale)),
                    new XElement(
                        CbcNs + "TaxAmount",
                        new XAttribute("currencyID", currencyCode),
                        FormatAmount(taxAmount, scale)),
                    taxCategory));
        }

        return taxTotal;
    }

    private static XElement BuildLegalMonetaryTotal(
        string currencyCode,
        int scale,
        decimal totalNet,
        decimal totalGross) =>
        new(
            CacNs + "LegalMonetaryTotal",
            new XElement(
                CbcNs + "TaxExclusiveAmount",
                new XAttribute("currencyID", currencyCode),
                FormatAmount(totalNet, scale)),
            new XElement(
                CbcNs + "TaxInclusiveAmount",
                new XAttribute("currencyID", currencyCode),
                FormatAmount(totalGross, scale)),
            new XElement(
                CbcNs + "PayableAmount",
                new XAttribute("currencyID", currencyCode),
                FormatAmount(totalGross, scale)));

    private static XElement BuildInvoiceLine(NormalizedLine line, string currencyCode, int scale) =>
        new(
            CacNs + "InvoiceLine",
            new XElement(CbcNs + "ID", line.LineNumber.ToString(CultureInfo.InvariantCulture)),
            new XElement(
                CbcNs + "InvoicedQuantity",
                new XAttribute("unitCode", "PCE"),
                FormatQuantity(line.EmittedQuantity)),
            new XElement(
                CbcNs + "LineExtensionAmount",
                new XAttribute("currencyID", currencyCode),
                FormatAmount(line.NetAmount, scale)),
            new XElement(
                CacNs + "TaxTotal",
                new XElement(
                    CbcNs + "TaxAmount",
                    new XAttribute("currencyID", currencyCode),
                    FormatAmount(line.TaxAmount, scale)),
                new XElement(
                    CbcNs + "RoundingAmount",
                    new XAttribute("currencyID", currencyCode),
                    FormatAmount(line.GrossAmount, scale)),
                new XElement(
                    CacNs + "TaxSubtotal",
                    new XElement(
                        CbcNs + "TaxableAmount",
                        new XAttribute("currencyID", currencyCode),
                        FormatAmount(line.NetAmount, scale)),
                    new XElement(
                        CbcNs + "TaxAmount",
                        new XAttribute("currencyID", currencyCode),
                        FormatAmount(line.TaxAmount, scale)),
                    BuildTaxCategoryElement(
                        CacNs + "TaxCategory",
                        line.CategoryCode,
                        line.TaxRatePercent,
                        line.ExemptionReasonCode,
                        line.ExemptionReasonText))),
            new XElement(
                CacNs + "Item",
                new XElement(CbcNs + "Name", line.Description),
                BuildTaxCategoryElement(
                    CacNs + "ClassifiedTaxCategory",
                    line.CategoryCode,
                    line.TaxRatePercent,
                    line.ExemptionReasonCode,
                    line.ExemptionReasonText)),
            new XElement(
                CacNs + "Price",
                new XElement(
                    CbcNs + "PriceAmount",
                    new XAttribute("currencyID", currencyCode),
                    FormatAmount(line.EmittedPriceAmount, scale))));

    private static XElement BuildTaxCategoryElement(
        XName elementName,
        string categoryCode,
        decimal taxRatePercent,
        string? exemptionReasonCode,
        string? exemptionReasonText)
    {
        var element = new XElement(
            elementName,
            new XElement(
                CbcNs + "ID",
                new XAttribute("schemeAgencyID", "6"),
                new XAttribute("schemeID", "UN/ECE 5305"),
                categoryCode),
            new XElement(CbcNs + "Percent", FormatPercent(taxRatePercent)));

        if (!string.IsNullOrWhiteSpace(exemptionReasonCode))
        {
            element.Add(new XElement(CbcNs + "TaxExemptionReasonCode", exemptionReasonCode));
        }

        if (!string.IsNullOrWhiteSpace(exemptionReasonText))
        {
            element.Add(new XElement(CbcNs + "TaxExemptionReason", exemptionReasonText));
        }

        element.Add(
            new XElement(
                CacNs + "TaxScheme",
                new XElement(
                    CbcNs + "ID",
                    new XAttribute("schemeAgencyID", "6"),
                    new XAttribute("schemeID", "UN/ECE 5153"),
                    "VAT")));

        return element;
    }

    private static void AddIfNotEmpty(XElement parent, XName name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parent.Add(new XElement(name, value.Trim()));
        }
    }

    private static byte[] SerializeDeterministicUtf8(XDocument document)
    {
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            NewLineChars = "\n",
            OmitXmlDeclaration = false
        };

        using (var writer = XmlWriter.Create(stream, settings))
        {
            document.Save(writer);
        }

        return stream.ToArray();
    }

    private static decimal RoundMoney(decimal value, int scale) =>
        Math.Round(value, scale, MidpointRounding.ToEven);

    private static string FormatAmount(decimal value, int scale) =>
        value.ToString($"F{scale}", CultureInfo.InvariantCulture);

    private static string FormatQuantity(decimal value) =>
        value.ToString("F3", CultureInfo.InvariantCulture);

    private static string FormatPercent(decimal value) =>
        Math.Round(value, 2, MidpointRounding.ToEven).ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record NormalizedLine(
        int LineNumber,
        string Description,
        decimal EmittedQuantity,
        decimal EmittedPriceAmount,
        decimal NetAmount,
        decimal TaxAmount,
        decimal GrossAmount,
        decimal TaxRatePercent,
        JoFotaraTaxCategoryCode TaxCategory,
        string CategoryCode,
        string? ExemptionReasonCode,
        string? ExemptionReasonText);
}
