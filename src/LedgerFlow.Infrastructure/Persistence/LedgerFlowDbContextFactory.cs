using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LedgerFlow.Infrastructure.Persistence;

public sealed class LedgerFlowDbContextFactory : IDesignTimeDbContextFactory<LedgerFlowDbContext>
{
    public LedgerFlowDbContext CreateDbContext(string[] args)
    {
        _ = args;

        var connectionString =
            Environment.GetEnvironmentVariable("LEDGERFLOW_DESIGN_CONNECTION")
            ?? "Server=localhost;Database=LedgerFlowDesign;Integrated Security=True;Encrypt=True;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }
}
