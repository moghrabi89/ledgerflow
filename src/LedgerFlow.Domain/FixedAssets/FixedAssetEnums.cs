namespace LedgerFlow.Domain.FixedAssets;

public enum DepreciationMethod : byte
{
    StraightLine = 1,
    DecliningBalance = 2
}

public enum FixedAssetStatus : byte
{
    Draft = 0,
    Active = 1,
    FullyDepreciated = 2,
    Disposed = 3,
    Reversed = 4
}

public enum DepreciationRunStatus : byte
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

public enum AssetDisposalKind : byte
{
    Sale = 1,
    Scrapping = 2,
    Retirement = 3
}

public enum FixedAssetDisposalStatus : byte
{
    Posted = 1,
    Reversed = 2
}

public enum FixedAssetImpairmentStatus : byte
{
    Posted = 1,
    Reversed = 2
}
