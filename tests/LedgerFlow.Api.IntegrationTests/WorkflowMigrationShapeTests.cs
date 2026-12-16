using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class WorkflowMigrationShapeTests
{
    private static readonly HashSet<string> ExpectedWorkflowTables =
    [
        "ApprovalRoute",
        "ApprovalRouteStep",
        "Delegation",
        "Policy",
        "Workflow",
        "WorkflowStep"
    ];

    [Fact]
    public void WorkflowMigrationIsAdditiveAndRollbackIsScoped()
    {
        var migration = new InspectableWorkflowMigration();

        var up = migration.BuildUpOperations();
        var down = migration.BuildDownOperations();

        var createdTables = up
            .OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "wf")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedWorkflowTables, createdTables);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var droppedTables = down
            .OfType<DropTableOperation>()
            .Where(operation => operation.Schema == "wf")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedWorkflowTables, droppedTables);
        Assert.DoesNotContain(
            down.OfType<DropTableOperation>(),
            operation =>
                operation.Schema != "wf" ||
                !ExpectedWorkflowTables.Contains(operation.Name));
    }

    private sealed class InspectableWorkflowMigration
        : AddWorkflowApprovalFoundation
    {
        public List<MigrationOperation> BuildUpOperations()
        {
            var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
            Up(builder);
            return builder.Operations;
        }

        public List<MigrationOperation> BuildDownOperations()
        {
            var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
            Down(builder);
            return builder.Operations;
        }
    }
}
