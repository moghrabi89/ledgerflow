namespace LedgerFlow.Domain.Treasury;

public sealed class TreasuryDomainException : Exception
{
    public TreasuryDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public TreasuryDomainException(string errorCode, string message, Exception innerException)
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
