using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacyProcessingGovernanceMigrationShapeTests
{
    private static readonly HashSet<string> ExpectedTables =
    [
        "NoticeVersion",
        "ProcessingActivity",
        "ConsentRecord"
    ];

    [Fact]
    public void MigrationUpAndDownRemainScopedAndSymmetric()
    {
        var migration = new InspectableMigration();
        var up = migration.BuildUpOperations();
        var down = migration.BuildDownOperations();

        var created = up
            .OfType<CreateTableOperation>()
            .Where(operation => operation.Schema == "privacy")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedTables, created);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);

        var dropped = down
            .OfType<DropTableOperation>()
            .Where(operation => operation.Schema == "privacy")
            .Select(operation => operation.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedTables, dropped);
    }

    [Fact]
    public void GeneratedTargetModelContainsGovernanceRegistryMetadata()
    {
        var model = new InspectableMigration().TargetModel;

        var notice = model.FindEntityType(
            "LedgerFlow.Domain.Privacy.PrivacyNoticeVersion");
        Assert.NotNull(notice);
        Assert.Equal("NoticeVersion", notice.GetTableName());
        Assert.Equal("privacy", notice.GetSchema());
        Assert.NotNull(notice.FindProperty("ContentHashSha256"));

        var activity = model.FindEntityType(
            "LedgerFlow.Domain.Privacy.PrivacyProcessingActivity");
        Assert.NotNull(activity);
        Assert.Equal("ProcessingActivity", activity.GetTableName());
        Assert.NotNull(activity.FindProperty("LegalBasisKey"));
        Assert.NotNull(activity.FindProperty("DpiaStatus"));
        Assert.NotNull(activity.FindProperty("ControllerName"));

        var consent = model.FindEntityType(
            "LedgerFlow.Domain.Privacy.PrivacyConsentRecord");
        Assert.NotNull(consent);
        Assert.Equal("ConsentRecord", consent.GetTableName());
        Assert.NotNull(consent.FindProperty("EvidenceReference"));
        Assert.NotNull(consent.FindProperty("WithdrawnAtUtc"));
    }

    private sealed class InspectableMigration : AddPrivacyProcessingGovernanceRegistry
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
