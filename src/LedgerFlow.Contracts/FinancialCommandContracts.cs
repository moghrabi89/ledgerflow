using System.Text.Json;

namespace LedgerFlow.Contracts;

public sealed record FinancialCommandOutcomeResponse(
    Guid CommandId,
    string CommandType,
    string Status,
    string TargetEntityType,
    long? TargetEntityId,
    JsonElement Result,
    DateTime CompletedAtUtc);
