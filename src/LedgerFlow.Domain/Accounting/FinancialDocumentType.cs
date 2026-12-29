namespace LedgerFlow.Domain.Accounting;

public enum FinancialDocumentType : byte
{
    ManualJournal = 1,
    ReceiptVoucher = 2,
    PaymentVoucher = 3,
    OpeningBalance = 4,
    Reversal = 5,
    FxRevaluation = 6,
    TaxDocument = 7,
    TreasuryTransfer = 8,
    TreasuryAdjustment = 9,
    ChequeClearing = 10,
    InventoryReceipt = 11,
    InventoryIssue = 12,
    InventoryTransfer = 13,
    InventoryAdjustment = 14,
    FixedAssetCapitalization = 15,
    FixedAssetDepreciation = 16,
    FixedAssetDisposal = 17,
    FixedAssetAdjustment = 18,
    YearEndClose = 19,
    PayrollRun = 20
}
