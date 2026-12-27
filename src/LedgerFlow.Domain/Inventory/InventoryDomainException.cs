namespace LedgerFlow.Domain.Inventory;

public sealed class InventoryDomainException : Exception
{
    public InventoryDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public InventoryDomainException(string errorCode, string message, Exception innerException)
        : base(ValidateMessage(message), innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public string ErrorCode { get; }

    private static string ValidateMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return message;
    }
}
