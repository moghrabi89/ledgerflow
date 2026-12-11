using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class IntegrationPersistenceMigrationShapeTests
{
    [Fact]
    public void MigrationCreatesAndRollsBackOnlyIntegrationStateTables()
    {
        var migration = new InspectableIntegrationPersistenceMigration();
        var up = migration.BuildUpOperations();
        var created = up
            .OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "integration")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "InboxMessage",
                "OutboxMessage",
                "DeliveryAttempt",
                "AuditRecord"
            },
            created);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var uniqueIndexes = up
            .OfType<CreateIndexOperation>()
            .Where(operation => operation.IsUnique)
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(
            "IX_InboxMessage_CompanyId_SystemKey_IdentityKeySha256",
            uniqueIndexes);
        Assert.Contains(
            "IX_OutboxMessage_CompanyId_SystemKey_IdempotencyKeySha256",
            uniqueIndexes);
        Assert.Contains(
            "IX_DeliveryAttempt_CompanyId_OutboxMessageId_AttemptNumber",
            uniqueIndexes);

        var down = migration.BuildDownOperations();
        var dropped = down
            .OfType<DropTableOperation>()
            .Where(operation => operation.Schema == "integration")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(created, dropped);
    }

    private sealed class InspectableIntegrationPersistenceMigration
        : AddIntegrationPersistenceFoundation
    {
        public List<MigrationOperation> BuildUpOperations()
        {
            var builder = new MigrationBuilder(
                "Microsoft.EntityFrameworkCore.SqlServer");
            Up(builder);
            return builder.Operations;
        }

        public List<MigrationOperation> BuildDownOperations()
        {
            var builder = new MigrationBuilder(
                "Microsoft.EntityFrameworkCore.SqlServer");
            Down(builder);
            return builder.Operations;
        }
    }
}
