using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Domain.Tests.EInvoicing;

public sealed class JoFotaraUbl21XmlBuilderTests
{
    private static readonly XNamespace UblNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    [Fact]
    public void BuildIsDeterministicAndProducesUtf8WithoutBomAndMatchingSha256()
    {
        var input = CreateValidInvoiceInput();

        var first = JoFotaraUbl21XmlBuilder.Build(input);
        var second = JoFotaraUbl21XmlBuilder.Build(input);

        Assert.Equal(first.InvoiceUuid, second.InvoiceUuid);
        Assert.Equal(first.UblXml, second.UblXml);
        Assert.Equal(first.UblXmlBase64, second.UblXmlBase64);
        Assert.Equal(first.PayloadSha256Hex, second.PayloadSha256Hex);
        Assert.Equal(first.SubtypeCode, second.SubtypeCode);

        var decodedBytes = Convert.FromBase64String(first.UblXmlBase64);
        Assert.False(decodedBytes.Length >= 3 && decodedBytes[0] == 0xEF && decodedBytes[1] == 0xBB && decodedBytes[2] == 0xBF);
        Assert.Equal(first.UblXml, Encoding.UTF8.GetString(decodedBytes));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(decodedBytes)), first.PayloadSha256Hex);
    }

    [Theory]
    [InlineData(JoFotaraTaxpayerRegime.IncomeTax, JoFotaraPaymentMeansCode.Cash, "011")]
    [InlineData(JoFotaraTaxpayerRegime.IncomeTax, JoFotaraPaymentMeansCode.Credit, "021")]
    [InlineData(JoFotaraTaxpayerRegime.GeneralSalesTax, JoFotaraPaymentMeansCode.Cash, "012")]
    [InlineData(JoFotaraTaxpayerRegime.GeneralSalesTax, JoFotaraPaymentMeansCode.Credit, "022")]
    [InlineData(JoFotaraTaxpayerRegime.SpecialTax, JoFotaraPaymentMeansCode.Cash, "013")]
    [InlineData(JoFotaraTaxpayerRegime.SpecialTax, JoFotaraPaymentMeansCode.Credit, "023")]
    public void SubtypeCodeIsDeterministicallyDerivedFromRegimeAndPaymentMeans(
        JoFotaraTaxpayerRegime regime,
        JoFotaraPaymentMeansCode paymentMeans,
        string expectedSubtype)
    {
        Assert.Equal(expectedSubtype, JoFotaraUbl21XmlBuilder.DeriveSubtypeCode(regime, paymentMeans));

        var input = CreateValidInvoiceInput() with
        {
            PaymentMeans = paymentMeans,
            Seller = CreateValidSeller() with { TaxpayerRegime = regime }
        };

        var built = JoFotaraUbl21XmlBuilder.Build(input);
        Assert.Equal(expectedSubtype, built.SubtypeCode);

        var doc = XDocument.Parse(built.UblXml);
        var typeCodeElement = doc.Root!.Element(CbcNs + "InvoiceTypeCode");
        Assert.NotNull(typeCodeElement);
        Assert.Equal("388", typeCodeElement.Value);
        Assert.Equal(expectedSubtype, typeCodeElement.Attribute("name")?.Value);
    }

    [Theory]
    [InlineData("", "1234567", "Acme Trading LLC", "JO")]
    [InlineData("12345678", "", "Acme Trading LLC", "JO")]
    [InlineData("12345678", "1234567", "", "JO")]
    [InlineData("12345678", "1234567", "Acme Trading LLC", "US")]
    public void BuildRejectsInvalidSellerProfile(
        string taxNo,
        string activityNo,
        string legalName,
        string countryCode)
    {
        var input = CreateValidInvoiceInput() with
        {
            Seller = new JoFotaraSellerProfile(
                taxNo,
                activityNo,
                legalName,
                "Amman",
                "11118",
                "JO-AM",
                countryCode,
                JoFotaraTaxpayerRegime.GeneralSalesTax)
        };

        var ex = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(input));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidSellerProfileErrorCode, ex.ErrorCode);
    }

    [Theory]
    [InlineData(JoFotaraBuyerIdentifierScheme.NationalId, "9901012345", "NIN")]
    [InlineData(JoFotaraBuyerIdentifierScheme.PersonalNumber, "P12345678", "PN")]
    [InlineData(JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber, "100200300", "TN")]
    public void BuildEmitsBuyerSchemeIdAndIdentifierValue(
        JoFotaraBuyerIdentifierScheme scheme,
        string identifierValue,
        string expectedSchemeCode)
    {
        var input = CreateValidInvoiceInput() with
        {
            Buyer = new JoFotaraBuyerProfile(
                "Buyer Co",
                scheme,
                identifierValue,
                "Amman",
                "11181",
                "JO-AM",
                "JO")
        };

        var built = JoFotaraUbl21XmlBuilder.Build(input);
        var doc = XDocument.Parse(built.UblXml);
        var buyerId = doc.Root!
            .Element(CacNs + "AccountingCustomerParty")!
            .Element(CacNs + "Party")!
            .Element(CacNs + "PartyIdentification")!
            .Element(CbcNs + "ID");

        Assert.NotNull(buyerId);
        Assert.Equal(expectedSchemeCode, buyerId.Attribute("schemeID")?.Value);
        Assert.Equal(identifierValue, buyerId.Value);
    }

    [Fact]
    public void BuildRejectsMismatchedBuyerSchemeAndIdentifierValue()
    {
        var schemeWithoutValue = CreateValidInvoiceInput() with
        {
            Buyer = new JoFotaraBuyerProfile("Buyer Co", JoFotaraBuyerIdentifierScheme.NationalId, " ", null, null, null, "JO")
        };

        var valueWithoutScheme = CreateValidInvoiceInput() with
        {
            Buyer = new JoFotaraBuyerProfile("Buyer Co", null, "9901012345", null, null, null, "JO")
        };

        var ex1 = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(schemeWithoutValue));
        var ex2 = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(valueWithoutScheme));

        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidBuyerProfileErrorCode, ex1.ErrorCode);
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidBuyerProfileErrorCode, ex2.ErrorCode);
    }

    [Fact]
    public void StandaloneLineWithNullQuantityAndUnitPriceFallsBackToQuantityOneAndNetPrice()
    {
        var standaloneLine = new JoFotaraInvoiceLineInput(
            LineNumber: 1,
            Description: "Standalone Consulting Service",
            Quantity: null,
            UnitPrice: null,
            NetAmount: 250.500m,
            TaxAmount: 40.080m,
            GrossAmount: 290.580m,
            TaxRatePercent: 16m,
            TaxCategory: JoFotaraTaxCategoryCode.Standard,
            ExemptionReasonCode: null,
            ExemptionReasonText: null,
            IsTaxInclusivePricing: false);

        var input = CreateValidInvoiceInput() with
        {
            TotalNetAmount = 250.500m,
            TotalTaxAmount = 40.080m,
            TotalGrossAmount = 290.580m,
            Lines = [standaloneLine]
        };

        var built = JoFotaraUbl21XmlBuilder.Build(input);
        var doc = XDocument.Parse(built.UblXml);
        var invoiceLine = doc.Root!.Element(CacNs + "InvoiceLine")!;

        Assert.Equal("1.000", invoiceLine.Element(CbcNs + "InvoicedQuantity")!.Value);
        Assert.Equal("250.500", invoiceLine.Element(CacNs + "Price")!.Element(CbcNs + "PriceAmount")!.Value);
        Assert.Equal("250.500", invoiceLine.Element(CbcNs + "LineExtensionAmount")!.Value);
    }

    [Fact]
    public void BuildRejectsPartialOrNonPositiveQuantityAndUnitPrice()
    {
        var onlyQuantity = CreateValidLine() with { Quantity = 2m, UnitPrice = null };
        var onlyPrice = CreateValidLine() with { Quantity = null, UnitPrice = 50m };
        var zeroQuantity = CreateValidLine() with { Quantity = 0m, UnitPrice = 50m };
        var negativePrice = CreateValidLine() with { Quantity = 2m, UnitPrice = -10m };

        foreach (var badLine in new[] { onlyQuantity, onlyPrice, zeroQuantity, negativePrice })
        {
            var input = CreateValidInvoiceInput() with { Lines = [badLine] };
            var ex = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(input));
            Assert.Equal(JoFotaraUbl21XmlBuilder.LineQuantityPriceMismatchErrorCode, ex.ErrorCode);
        }
    }

    [Fact]
    public void TaxInclusivePricingEmitsTaxExclusiveLineExtensionAndSeparateTaxTotalWithCurrencyScale()
    {
        var inclusiveLine = new JoFotaraInvoiceLineInput(
            LineNumber: 1,
            Description: "Retail Item (Tax Inclusive)",
            Quantity: 2m,
            UnitPrice: 58.000m,
            NetAmount: 100.000m,
            TaxAmount: 16.000m,
            GrossAmount: 116.000m,
            TaxRatePercent: 16m,
            TaxCategory: JoFotaraTaxCategoryCode.Standard,
            ExemptionReasonCode: null,
            ExemptionReasonText: null,
            IsTaxInclusivePricing: true);

        var jodInput = CreateValidInvoiceInput() with
        {
            CurrencyCode = "JOD",
            TotalNetAmount = 100.000m,
            TotalTaxAmount = 16.000m,
            TotalGrossAmount = 116.000m,
            Lines = [inclusiveLine]
        };

        var jodBuilt = JoFotaraUbl21XmlBuilder.Build(jodInput);
        var jodDoc = XDocument.Parse(jodBuilt.UblXml);
        var jodLine = jodDoc.Root!.Element(CacNs + "InvoiceLine")!;

        Assert.Equal("100.000", jodLine.Element(CbcNs + "LineExtensionAmount")!.Value);
        Assert.Equal("16.000", jodLine.Element(CacNs + "TaxTotal")!.Element(CbcNs + "TaxAmount")!.Value);
        Assert.Equal("50.000", jodLine.Element(CacNs + "Price")!.Element(CbcNs + "PriceAmount")!.Value);

        var usdInput = jodInput with { CurrencyCode = "USD" };
        var usdBuilt = JoFotaraUbl21XmlBuilder.Build(usdInput);
        var usdDoc = XDocument.Parse(usdBuilt.UblXml);
        var usdLine = usdDoc.Root!.Element(CacNs + "InvoiceLine")!;

        Assert.Equal("100.00", usdLine.Element(CbcNs + "LineExtensionAmount")!.Value);
        Assert.Equal("16.00", usdLine.Element(CacNs + "TaxTotal")!.Element(CbcNs + "TaxAmount")!.Value);
        Assert.Equal("50.00", usdLine.Element(CacNs + "Price")!.Element(CbcNs + "PriceAmount")!.Value);
    }

    [Fact]
    public void TaxCategoryGuardsEnforceStandardZeroRatedAndExemptRules()
    {
        var standardZeroRate = CreateValidLine() with
        {
            TaxCategory = JoFotaraTaxCategoryCode.Standard,
            TaxRatePercent = 0m,
            TaxAmount = 0m,
            GrossAmount = 100m
        };

        var exStandard = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(
            CreateValidInvoiceInput() with
            {
                TotalNetAmount = 100m,
                TotalTaxAmount = 0m,
                TotalGrossAmount = 100m,
                Lines = [standardZeroRate]
            }));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidTaxCategoryErrorCode, exStandard.ErrorCode);

        var zeroRatedNonZeroRate = CreateValidLine() with
        {
            TaxCategory = JoFotaraTaxCategoryCode.ZeroRated,
            TaxRatePercent = 4m,
            ExemptionReasonCode = "ZERO_EXPORT",
            ExemptionReasonText = "Exported goods"
        };

        var exZeroRate = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(
            CreateValidInvoiceInput() with { Lines = [zeroRatedNonZeroRate] }));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidTaxCategoryErrorCode, exZeroRate.ErrorCode);

        var exemptMissingReason = CreateValidLine() with
        {
            TaxCategory = JoFotaraTaxCategoryCode.Exempt,
            TaxRatePercent = 0m,
            TaxAmount = 0m,
            GrossAmount = 100m,
            ExemptionReasonCode = "EXEMPT_EDU",
            ExemptionReasonText = null
        };

        var exExempt = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(
            CreateValidInvoiceInput() with
            {
                TotalNetAmount = 100m,
                TotalTaxAmount = 0m,
                TotalGrossAmount = 100m,
                Lines = [exemptMissingReason]
            }));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidTaxCategoryErrorCode, exExempt.ErrorCode);

        var validZeroAndExempt = CreateValidInvoiceInput() with
        {
            TotalNetAmount = 200.000m,
            TotalTaxAmount = 0.000m,
            TotalGrossAmount = 200.000m,
            Lines =
            [
                new JoFotaraInvoiceLineInput(
                    1, "Export Service", 1m, 100m, 100m, 0m, 100m, 0m,
                    JoFotaraTaxCategoryCode.ZeroRated, "VATEX-JO-Z", "Export zero-rated", false),
                new JoFotaraInvoiceLineInput(
                    2, "Medical Supply", 1m, 100m, 100m, 0m, 100m, 0m,
                    JoFotaraTaxCategoryCode.Exempt, "VATEX-JO-O", "Statutory exemption", false)
            ]
        };

        var built = JoFotaraUbl21XmlBuilder.Build(validZeroAndExempt);
        var doc = XDocument.Parse(built.UblXml);
        var categoryIds = doc.Descendants(CacNs + "ClassifiedTaxCategory")
            .Select(category => category.Element(CbcNs + "ID")!.Value)
            .ToArray();

        Assert.Equal("S", JoFotaraUbl21XmlBuilder.MapTaxCategoryCode(JoFotaraTaxCategoryCode.Standard));
        Assert.Equal("Z", JoFotaraUbl21XmlBuilder.MapTaxCategoryCode(JoFotaraTaxCategoryCode.Exempt));
        Assert.Equal("O", JoFotaraUbl21XmlBuilder.MapTaxCategoryCode(JoFotaraTaxCategoryCode.ZeroRated));
        Assert.Equal(["O", "Z"], categoryIds);
        Assert.Contains("VATEX-JO-Z", built.UblXml, StringComparison.Ordinal);
        Assert.Contains("Statutory exemption", built.UblXml, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildEmitsInvoiceCounterValueAdditionalDocumentReferenceAndRejectsNonPositiveIcv()
    {
        var defaultBuilt = JoFotaraUbl21XmlBuilder.Build(CreateValidInvoiceInput());
        var defaultDoc = XDocument.Parse(defaultBuilt.UblXml);
        var defaultIcvRef = defaultDoc.Root!.Element(CacNs + "AdditionalDocumentReference");
        Assert.NotNull(defaultIcvRef);
        Assert.Equal("ICV", defaultIcvRef.Element(CbcNs + "ID")?.Value);
        Assert.Equal("1", defaultIcvRef.Element(CbcNs + "UUID")?.Value);

        var customBuilt = JoFotaraUbl21XmlBuilder.Build(CreateValidInvoiceInput() with { InvoiceCounterValue = 4207 });
        var customDoc = XDocument.Parse(customBuilt.UblXml);
        var customIcvRef = customDoc.Root!.Element(CacNs + "AdditionalDocumentReference");
        Assert.NotNull(customIcvRef);
        Assert.Equal("ICV", customIcvRef.Element(CbcNs + "ID")?.Value);
        Assert.Equal("4207", customIcvRef.Element(CbcNs + "UUID")?.Value);

        var ex = Assert.Throws<EInvoicingDomainException>(() =>
            JoFotaraUbl21XmlBuilder.Build(CreateValidInvoiceInput() with { InvoiceCounterValue = 0 }));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidDocumentHeaderErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void CreditNoteRequiresOriginalReferenceAndReasonAndStandardInvoiceRejectsOriginalUuid()
    {
        var originalUuid = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var creditNoteMissingUuid = CreateValidInvoiceInput() with
        {
            DocumentType = JoFotaraDocumentTypeCode.CreditNote,
            OriginalInvoiceUuid = null,
            OriginalDocumentNumber = "INV-2026-0001",
            CreditNoteReason = "Returned defective units"
        };

        var exMissingUuid = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(creditNoteMissingUuid));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidCreditNoteReferenceErrorCode, exMissingUuid.ErrorCode);

        var creditNoteMissingReason = creditNoteMissingUuid with
        {
            OriginalInvoiceUuid = originalUuid,
            CreditNoteReason = " "
        };

        var exMissingReason = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(creditNoteMissingReason));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvalidCreditNoteReferenceErrorCode, exMissingReason.ErrorCode);

        var standardInvoiceWithOriginalUuid = CreateValidInvoiceInput() with
        {
            DocumentType = JoFotaraDocumentTypeCode.Invoice,
            OriginalInvoiceUuid = originalUuid
        };

        var exForbidden = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(standardInvoiceWithOriginalUuid));
        Assert.Equal(JoFotaraUbl21XmlBuilder.InvoiceOriginalUuidForbiddenErrorCode, exForbidden.ErrorCode);

        var validCreditNote = creditNoteMissingUuid with
        {
            OriginalInvoiceUuid = originalUuid
        };

        var built = JoFotaraUbl21XmlBuilder.Build(validCreditNote);
        var doc = XDocument.Parse(built.UblXml);

        Assert.Equal("381", doc.Root!.Element(CbcNs + "InvoiceTypeCode")!.Value);
        var billingRef = doc.Root!.Element(CacNs + "BillingReference")!.Element(CacNs + "InvoiceDocumentReference")!;
        Assert.Equal("INV-2026-0001", billingRef.Element(CbcNs + "ID")!.Value);
        Assert.Equal(originalUuid.ToString("D"), billingRef.Element(CbcNs + "UUID")!.Value);
        Assert.Equal(
            "Returned defective units",
            doc.Root!.Element(CacNs + "PaymentMeans")!.Element(CbcNs + "InstructionNote")!.Value);
    }

    [Fact]
    public void BuildRejectsLineAndDocumentTotalsMismatch()
    {
        var badLine = CreateValidLine() with { GrossAmount = 117.000m };
        var badLineInput = CreateValidInvoiceInput() with { Lines = [badLine] };

        var exLine = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(badLineInput));
        Assert.Equal(JoFotaraUbl21XmlBuilder.LineAmountMismatchErrorCode, exLine.ErrorCode);

        var badTotalsInput = CreateValidInvoiceInput() with { TotalGrossAmount = 117.000m };
        var exTotals = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(badTotalsInput));
        Assert.Equal(JoFotaraUbl21XmlBuilder.TotalsMismatchErrorCode, exTotals.ErrorCode);

        var sumMismatchInput = CreateValidInvoiceInput() with
        {
            TotalNetAmount = 200.000m,
            TotalTaxAmount = 32.000m,
            TotalGrossAmount = 232.000m
        };
        var exSum = Assert.Throws<EInvoicingDomainException>(() => JoFotaraUbl21XmlBuilder.Build(sumMismatchInput));
        Assert.Equal(JoFotaraUbl21XmlBuilder.TotalsMismatchErrorCode, exSum.ErrorCode);
    }

    private static JoFotaraSellerProfile CreateValidSeller() =>
        new(
            TaxRegistrationNo: "12345678",
            ActivityNumber: "9876543",
            LegalName: "LedgerFlow Jordan Trading LLC",
            City: "Amman",
            PostalCode: "11118",
            Governorate: "JO-AM",
            CountryCode: "JO",
            TaxpayerRegime: JoFotaraTaxpayerRegime.GeneralSalesTax);

    private static JoFotaraBuyerProfile CreateValidBuyer() =>
        new(
            Name: "Al-Amal Retail Est.",
            IdentifierScheme: JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber,
            IdentifierValue: "87654321",
            City: "Amman",
            PostalCode: "11181",
            Governorate: "JO-AM",
            CountryCode: "JO");

    private static JoFotaraInvoiceLineInput CreateValidLine() =>
        new(
            LineNumber: 1,
            Description: "Accounting Software License",
            Quantity: 2m,
            UnitPrice: 50.000m,
            NetAmount: 100.000m,
            TaxAmount: 16.000m,
            GrossAmount: 116.000m,
            TaxRatePercent: 16m,
            TaxCategory: JoFotaraTaxCategoryCode.Standard,
            ExemptionReasonCode: null,
            ExemptionReasonText: null,
            IsTaxInclusivePricing: false);

    private static JoFotaraInvoiceInput CreateValidInvoiceInput() =>
        new(
            InvoiceUuid: Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            DocumentNumber: "INV-2026-0042",
            IssueDate: new DateOnly(2026, 6, 15),
            CurrencyCode: "JOD",
            DocumentType: JoFotaraDocumentTypeCode.Invoice,
            PaymentMeans: JoFotaraPaymentMeansCode.Credit,
            Seller: CreateValidSeller(),
            Buyer: CreateValidBuyer(),
            OriginalInvoiceUuid: null,
            OriginalDocumentNumber: null,
            CreditNoteReason: null,
            TotalNetAmount: 100.000m,
            TotalTaxAmount: 16.000m,
            TotalGrossAmount: 116.000m,
            Lines: [CreateValidLine()]);
}
