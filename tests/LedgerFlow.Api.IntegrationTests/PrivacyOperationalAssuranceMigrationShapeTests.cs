using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacyOperationalAssuranceMigrationShapeTests
{
    [Fact]
    public void MigrationAddsIncidentAndCompletionEvidenceWithoutDeletingExistingData()
    {
        var migration = new InspectableMigration();
        var up = migration.BuildUpOperations();

        var incident = Assert.Single(up.OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "privacy" && operation.Name == "Incident"));
        Assert.Contains(incident.Columns, column => column.Name == "SeriousHarmLikely");
        Assert.Contains(incident.Columns, column => column.Name == "SubjectNotificationDueAtUtc");
        Assert.Contains(incident.Columns, column => column.Name == "AuthorityNotificationDueAtUtc");

        Assert.Contains(
            up.OfType<AddColumnOperation>(),
            operation => operation.Schema == "privacy" &&
                operation.Table == "SubjectRequest" &&
                operation.Name == "CompletionArtifactHashSha256");
        Assert.DoesNotContain(up, operation => operation is DeleteDataOperation);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);
    }

    [Fact]
    public void GeneratedTargetModelContainsOperationalPrivacyAssurance()
    {
        var model = new InspectableMigration().TargetModel;

        var incident = model.FindEntityType("LedgerFlow.Domain.Privacy.PrivacyIncident");
        Assert.NotNull(incident);
        Assert.Equal("Incident", incident.GetTableName());
        Assert.Equal("privacy", incident.GetSchema());

        var request = model.FindEntityType("LedgerFlow.Domain.Privacy.PrivacySubjectRequest");
        Assert.NotNull(request);
        Assert.NotNull(request.FindProperty("CompletionArtifactHashSha256"));

        var activity = model.FindEntityType("LedgerFlow.Domain.Privacy.PrivacyProcessingActivity");
        Assert.NotNull(activity);
        var table = StoreObjectIdentifier.Table("ProcessingActivity", "privacy");
        Assert.Contains(
            activity.GetCheckConstraints(),
            check => check.Name == "CK_PrivacyProcessingActivity_DpiaTrigger" &&
                check.GetName(table) is not null);
    }

    private sealed class InspectableMigration : AddPrivacyOperationalAssurance
    {
        public List<MigrationOperation> BuildUpOperations()
        {
            var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
            Up(builder);
            return builder.Operations;
        }
    }
}
