using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OrganizationalDimensionMigrationShapeTests
{
    private static readonly HashSet<string> ExpectedDimensionTables =
    [
        "Branch",
        "CostCenter",
        "Department",
        "DimensionPolicy",
        "ProfitCenter",
        "Project"
    ];

    private static readonly HashSet<string> ExpectedJournalColumns =
    [
        "BranchId",
        "CostCenterId",
        "DepartmentId",
        "ProfitCenterId",
        "ProjectId"
    ];

    [Fact]
    public void MigrationUpAndDownRemainAdditiveAndSymmetric()
    {
        var migration = new InspectableOrganizationalDimensionMigration();

        var up = migration.BuildUpOperations();
        var down = migration.BuildDownOperations();

        var createdTables = up
            .OfType<CreateTableOperation>()
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedDimensionTables, createdTables);

        var addedColumns = up
            .OfType<AddColumnOperation>()
            .Where(operation =>
                operation.Schema == "acct" &&
                operation.Table == "JournalEntryLine")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedJournalColumns, addedColumns);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var droppedTables = down
            .OfType<DropTableOperation>()
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedDimensionTables, droppedTables);

        var droppedColumns = down
            .OfType<DropColumnOperation>()
            .Where(operation =>
                operation.Schema == "acct" &&
                operation.Table == "JournalEntryLine")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedJournalColumns, droppedColumns);
        Assert.DoesNotContain(
            down.OfType<DropTableOperation>(),
            operation => !ExpectedDimensionTables.Contains(operation.Name));
    }

    [Fact]
    public void GeneratedTargetModelsRetainDimensionMetadata()
    {
        var migration = new InspectableOrganizationalDimensionMigration();
        AssertDimensionMetadata(migration.TargetModel);

        var snapshotType = typeof(AddOrganizationalDimensions).Assembly.GetType(
            "LedgerFlow.Infrastructure.Persistence.Migrations.LedgerFlowDbContextModelSnapshot",
            throwOnError: true)
            ?? throw new InvalidOperationException("LedgerFlow model snapshot type was not found.");
        var snapshot = (ModelSnapshot?)Activator.CreateInstance(snapshotType, nonPublic: true)
            ?? throw new InvalidOperationException("LedgerFlow model snapshot could not be created.");

        Assert.Equal("20261230063620_AddReportingAndBusinessIntelligencePersistence", snapshot.LastMigrationId);
        AssertDimensionMetadata(snapshot.Model);
    }

    private static void AssertDimensionMetadata(IModel model)
    {
        foreach (var entityName in ExpectedDimensionTables)
        {
            var clrEntityName = entityName == "Project"
                ? "LedgerFlow.Domain.Entities.ProjectDimension"
                : $"LedgerFlow.Domain.Entities.{entityName}";
            Assert.NotNull(model.FindEntityType(clrEntityName));
        }

        var journalLine = model.FindEntityType("LedgerFlow.Domain.Entities.JournalEntryLine");
        Assert.NotNull(journalLine);
        foreach (var propertyName in ExpectedJournalColumns)
        {
            Assert.NotNull(journalLine.FindProperty(propertyName));
        }
    }

    private sealed class InspectableOrganizationalDimensionMigration : AddOrganizationalDimensions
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
