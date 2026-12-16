namespace LedgerFlow.Desktop.Services;

public sealed class NavigationService
{
    private static readonly HashSet<string> KnownDestinations =
        new(StringComparer.Ordinal)
        {
            "Home",
            "ChartOfAccounts",
            "Parties",
            "FiscalPeriods",
            "Audit",
            "CompanySettings",
            "Journals",
            "Receipts",
            "Payments"
        };

    public string CurrentDestination { get; private set; } = "Home";

    public void NavigateTo(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        var normalized = destination.Trim();
        if (!KnownDestinations.Contains(normalized))
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                destination,
                "Unknown LedgerFlow desktop destination.");
        }

        CurrentDestination = normalized;
    }
}
