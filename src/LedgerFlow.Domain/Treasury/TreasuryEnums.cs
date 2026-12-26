namespace LedgerFlow.Domain.Treasury;

public enum TreasuryAccountKind : byte
{
    BankAccount = 1,
    Cashbox = 2,
    PettyCashFund = 3
}

public enum ChequeDirection : byte
{
    Issued = 1,
    Received = 2
}

public enum ChequeStatus : byte
{
    Registered = 1,
    Deposited = 2,
    Cleared = 3,
    Bounced = 4,
    Cancelled = 5,
    Replaced = 6
}

public enum TreasuryTransferStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3
}

public enum BankReconciliationStatus : byte
{
    InProgress = 1,
    Finalized = 2,
    Reversed = 3
}

public enum BankStatementLineStatus : byte
{
    Unmatched = 1,
    Matched = 2,
    Adjusted = 3
}

public enum TreasuryAdjustmentKind : byte
{
    BankCharge = 1,
    BankInterest = 2,
    PettyCashReplenishment = 3
}
