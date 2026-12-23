namespace LedgerFlow.Domain.EInvoicing;

public enum EInvoiceSubmissionStatus : byte
{
    Pending = 1,
    Accepted = 2,
    Rejected = 3,
    Retry = 4,
    ManualReview = 5
}

public enum JoFotaraTaxpayerRegime : byte
{
    GeneralSalesTax = 1,
    IncomeTax = 2,
    SpecialTax = 3
}

public enum JoFotaraBuyerIdentifierScheme : byte
{
    NationalId = 1,
    PersonalNumber = 2,
    TaxIdentificationNumber = 3
}

public enum JoFotaraTaxCategoryCode : byte
{
    Standard = 1,
    ZeroRated = 2,
    Exempt = 3
}

public enum JoFotaraDocumentTypeCode
{
    CreditNote = 381,
    Invoice = 388
}

public enum JoFotaraPaymentMeansCode : byte
{
    Cash = 10,
    Credit = 30
}

public enum EInvoiceActivationState : byte
{
    Disabled = 0,
    SandboxReady = 1,
    ProductionActivated = 2
}
