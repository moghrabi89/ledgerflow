namespace LedgerFlow.Contracts;

public sealed record SystemVersionResponse(
    string Product,
    string ApiVersion,
    string ServerVersion,
    string MinimumDesktopVersion,
    string ExpectedSchemaVersion,
    string AppliedSchemaVersion,
    bool SchemaCompatible,
    bool MaintenanceMode);
