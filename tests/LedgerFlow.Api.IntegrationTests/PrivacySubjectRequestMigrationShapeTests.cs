using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacySubjectRequestMigrationShapeTests
{
    private static readonly HashSet<string> ExpectedTables =
    [
        "SubjectRequest",
        "SubjectRequestTarget"
    ];

    [Fact]
    public void MigrationUpAndDownRemainScopedAndSymmetric()
    {
        var migration = new InspectablePrivacySubjectRequestMigration();

        var up = migration.BuildUpOperations();
        var down = migration.BuildDownOperations();

        var createdTables = up
            .OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "privacy")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(ExpectedTables, createdTables);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var droppedTables = down
            .OfType<DropTableOperation>()
            .Where(operation => operation.Schema == "privacy")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(ExpectedTables, droppedTables);
        Assert.DoesNotContain(
            down.OfType<DropTableOperation>(),
            operation =>
                operation.Schema != "privacy" ||
                !ExpectedTables.Contains(operation.Name));
    }

    [Fact]
    public void GeneratedTargetModelContainsControlledSubjectRequestPersistence()
    {
        var migration = new InspectablePrivacySubjectRequestMigration();
        var model = migration.TargetModel;

        var request = model.FindEntityType(
            "LedgerFlow.Domain.Privacy.PrivacySubjectRequest");
        Assert.NotNull(request);
        Assert.Equal("SubjectRequest", request.GetTableName());
        Assert.Equal("privacy", request.GetSchema());
        Assert.NotNull(request.FindProperty("RowVersion"));
        Assert.NotNull(request.FindProperty("RequestKind"));
        Assert.NotNull(request.FindProperty("DueAtUtc"));
        Assert.NotNull(request.FindProperty("CompletionReference"));

        var target = model.FindEntityType(
            "LedgerFlow.Domain.Privacy.PrivacySubjectRequestTarget");
        Assert.NotNull(target);
        Assert.Equal("SubjectRequestTarget", target.GetTableName());
        Assert.Equal("privacy", target.GetSchema());
        Assert.NotNull(target.FindProperty("PrivacyGovernedRecordId"));
        Assert.NotNull(target.FindProperty("PrivacySubjectRequestId"));
    }

    private sealed class InspectablePrivacySubjectRequestMigration
        : AddPrivacySubjectRequestWorkflow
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
