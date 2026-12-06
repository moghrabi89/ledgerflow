namespace LedgerFlow.Desktop.Services;

public sealed class NavigationService
{
    public string CurrentDestination { get; private set; } = "Home";

    public void NavigateTo(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        CurrentDestination = destination;
    }
}
