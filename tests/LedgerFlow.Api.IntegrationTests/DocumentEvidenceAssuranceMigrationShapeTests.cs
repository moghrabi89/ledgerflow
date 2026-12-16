using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DocumentEvidenceAssuranceMigrationShapeTests
{
    [Fact]
    public void MigrationAddsOnlyDocumentAssuranceMetadataAndRollsItBack()
    {
        var migration = new InspectableDocumentEvidenceAssuranceMigration();
        var up = migration.BuildUpOperations();

        var evidenceColumns = up
            .OfType<AddColumnOperation>()
            .Where(operation =>
                operation.Schema == "docs" &&
                operation.Table == "Evidence")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "DeletedAtUtc",
                "DeletionReason",
                "DeletionRequestedAtUtc",
                "DeletionRequestedByUserId"
            },
            evidenceColumns);

        var versionColumns = up
            .OfType<AddColumnOperation>()
            .Where(operation =>
                operation.Schema == "docs" &&
                operation.Table == "EvidenceVersion")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "MalwareScanEngine",
                "MalwareScanSignatureVersion",
                "MalwareScanStatus",
                "MalwareScannedAtUtc"
            },
            versionColumns);

        Assert.Contains(
            up.OfType<AddCheckConstraintOperation>(),
            operation =>
                operation.Name == "CK_DocumentEvidence_DeletionState" &&
                operation.Schema == "docs" &&
                operation.Table == "Evidence");
        Assert.Contains(
            up.OfType<AddCheckConstraintOperation>(),
            operation =>
                operation.Name == "CK_DocumentEvidenceVersion_MalwareScan" &&
                operation.Schema == "docs" &&
                operation.Table == "EvidenceVersion");
        Assert.Contains(
            up.OfType<AddForeignKeyOperation>(),
            operation =>
                operation.Name == "FK_Evidence_User_CompanyId_DeletionRequestedByUserId");
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var down = migration.BuildDownOperations();
        var droppedColumns = down
            .OfType<DropColumnOperation>()
            .Where(operation => operation.Schema == "docs")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            evidenceColumns.Concat(versionColumns).ToHashSet(StringComparer.Ordinal),
            droppedColumns);
        Assert.DoesNotContain(down, operation => operation is DropTableOperation);
    }

    [Fact]
    public void TargetModelContainsScanEvidenceAndControlledDeletionState()
    {
        var migration = new InspectableDocumentEvidenceAssuranceMigration();

        var evidence = migration.TargetModel.FindEntityType(
            "LedgerFlow.Domain.Documents.DocumentEvidence");
        Assert.NotNull(evidence);
        Assert.NotNull(evidence.FindProperty("DeletionRequestedAtUtc"));
        Assert.NotNull(evidence.FindProperty("DeletionRequestedByUserId"));
        Assert.NotNull(evidence.FindProperty("DeletionReason"));
        Assert.NotNull(evidence.FindProperty("DeletedAtUtc"));

        var version = migration.TargetModel.FindEntityType(
            "LedgerFlow.Domain.Documents.DocumentEvidenceVersion");
        Assert.NotNull(version);
        Assert.NotNull(version.FindProperty("MalwareScanStatus"));
        Assert.NotNull(version.FindProperty("MalwareScanEngine"));
        Assert.NotNull(version.FindProperty("MalwareScanSignatureVersion"));
        Assert.NotNull(version.FindProperty("MalwareScannedAtUtc"));
    }

    private sealed class InspectableDocumentEvidenceAssuranceMigration
        : AddDocumentEvidenceAssurance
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
