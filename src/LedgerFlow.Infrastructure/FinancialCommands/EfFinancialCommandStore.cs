using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FinancialCommands;

public sealed class EfFinancialCommandStore(string? connectionString) : IFinancialCommandStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<FinancialCommandSnapshot?> GetAsync(
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var command = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.CommandId == commandId,
                cancellationToken);

        return command is null
            ? null
            : new FinancialCommandSnapshot(
                command.CommandId,
                command.CompanyId,
                command.CommandType,
                command.TargetEntityType,
                command.TargetEntityId,
                command.RequestHash.ToArray(),
                command.Status,
                command.ResultPayloadJson,
                command.CreatedByUserId,
                command.CreatedAtUtc,
                command.CompletedAtUtc);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow database connection string is not configured.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
