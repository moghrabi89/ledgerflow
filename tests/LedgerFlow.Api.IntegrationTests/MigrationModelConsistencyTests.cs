using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class MigrationModelConsistencyTests
{
    private const string ModelOnlyConnectionString =
        "Server=localhost;Database=LedgerFlowModelOnly;Integrated Security=true;TrustServerCertificate=True";

    [Fact]
    public void LatestMigrationTargetModelMatchesTheModelSnapshotAndTheRuntimeModel()
    {
        using var context = new LedgerFlowDbContext(
            new DbContextOptionsBuilder<LedgerFlowDbContext>()
                .UseSqlServer(ModelOnlyConnectionString)
                .Options);
        var migrationsAssembly = context.GetService<IMigrationsAssembly>();
        var initializer = context.GetService<IModelRuntimeInitializer>();
        var differ = context.GetService<IMigrationsModelDiffer>();

        var latestMigrationId = migrationsAssembly.Migrations.Keys
            .Order(StringComparer.Ordinal)
            .Last();
        var latestMigration = migrationsAssembly.CreateMigration(
            migrationsAssembly.Migrations[latestMigrationId],
            context.Database.ProviderName
                ?? throw new InvalidOperationException("The SQL Server provider name is unavailable."));
        var snapshot = migrationsAssembly.ModelSnapshot
            ?? throw new InvalidOperationException("The LedgerFlow model snapshot was not found.");

        var targetModel = Initialize(
            initializer,
            latestMigration.TargetModel
                ?? throw new InvalidOperationException("The latest migration has no target model."));
        var snapshotModel = Initialize(initializer, snapshot.Model);
        var runtimeModel = context.GetService<IDesignTimeModel>().Model;

        Assert.False(
            differ.HasDifferences(targetModel.GetRelationalModel(), snapshotModel.GetRelationalModel()),
            $"The target model of {latestMigrationId} differs from the model snapshot.");
        Assert.False(
            differ.HasDifferences(snapshotModel.GetRelationalModel(), runtimeModel.GetRelationalModel()),
            "The model snapshot differs from the runtime model.");
        Assert.Empty(differ.GetDifferences(targetModel.GetRelationalModel(), runtimeModel.GetRelationalModel()));
    }

    private static IModel Initialize(IModelRuntimeInitializer initializer, IModel model)
    {
        if (model is IMutableModel mutableModel)
        {
            model = mutableModel.FinalizeModel();
        }

        return initializer.Initialize(model, designTime: true, validationLogger: null);
    }
}
