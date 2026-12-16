using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DocumentEvidenceMigrationShapeTests
{
    [Fact]
    public void MigrationCreatesAndRollsBackOnlyDocumentEvidenceTables()
    {
        var migration = new InspectableDocumentEvidenceMigration();
        var up = migration.BuildUpOperations();
        var created = up
            .OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "docs")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Evidence",
                "EvidenceVersion"
            },
            created);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var down = migration.BuildDownOperations();
        var dropped = down
            .OfType<DropTableOperation>()
            .Where(operation => operation.Schema == "docs")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(created, dropped);
    }

    [Fact]
    public void TargetModelContainsDocumentEvidenceAndVersion()
    {
        var migration = new InspectableDocumentEvidenceMigration();

        Assert.NotNull(
            migration.TargetModel.FindEntityType(
                "LedgerFlow.Domain.Documents.DocumentEvidence"));
        Assert.NotNull(
            migration.TargetModel.FindEntityType(
                "LedgerFlow.Domain.Documents.DocumentEvidenceVersion"));
    }

    private sealed class InspectableDocumentEvidenceMigration
        : AddDocumentEvidencePersistence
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
