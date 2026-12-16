using LedgerFlow.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PartyApprovalMigrationShapeTests
{
    [Fact]
    public void PartyApprovalStateMigrationAddsAndRemovesOnlyThePendingApprovalColumn()
    {
        var migration = new InspectablePartyApprovalMigration();

        var up = migration.BuildUpOperations();
        var down = migration.BuildDownOperations();

        var add = Assert.Single(up.OfType<AddColumnOperation>());
        Assert.Equal("acct", add.Schema);
        Assert.Equal("Party", add.Table);
        Assert.Equal("IsPendingApproval", add.Name);
        Assert.Equal(typeof(bool), add.ClrType);
        Assert.False(add.IsNullable);
        Assert.Equal(false, add.DefaultValue);
        Assert.DoesNotContain(up, operation => operation is DropTableOperation);
        Assert.DoesNotContain(up, operation => operation is DropColumnOperation);

        var drop = Assert.Single(down.OfType<DropColumnOperation>());
        Assert.Equal("acct", drop.Schema);
        Assert.Equal("Party", drop.Table);
        Assert.Equal("IsPendingApproval", drop.Name);
        Assert.DoesNotContain(down, operation => operation is DropTableOperation);
    }

    private sealed class InspectablePartyApprovalMigration : AddPartyApprovalState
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
