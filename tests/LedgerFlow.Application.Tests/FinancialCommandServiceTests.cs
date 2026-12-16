using LedgerFlow.Application.FinancialCommands;

namespace LedgerFlow.Application.Tests;

public sealed class FinancialCommandServiceTests
{
    [Fact]
    public void ManualJournalPostHashIsCanonicalAndMaterialSensitive()
    {
        var rowVersion = BitConverter.GetBytes(42L);

        var first = FinancialCommandRequestHash.ForManualJournalPost(1001, rowVersion);
        var repeat = FinancialCommandRequestHash.ForManualJournalPost(1001, rowVersion.ToArray());
        var differentJournal = FinancialCommandRequestHash.ForManualJournalPost(1002, rowVersion);
        var differentRowVersion = FinancialCommandRequestHash.ForManualJournalPost(1001, BitConverter.GetBytes(43L));

        Assert.Equal(first, repeat);
        Assert.Equal(32, first.Length);
        Assert.NotEqual(first, differentJournal);
        Assert.NotEqual(first, differentRowVersion);
    }

    [Fact]
    public async Task CommandOutcomeIsScopedToCreatingUser()
    {
        var commandId = Guid.Parse("07b42dfd-ab3d-4f8f-a0f7-e03011f97719");
        var store = new StubStore(new FinancialCommandSnapshot(
            commandId,
            1,
            FinancialCommandTypes.PostManualJournal,
            FinancialCommandTargetTypes.JournalEntry,
            1001,
            new byte[32],
            FinancialCommandStates.Succeeded,
            "{\"journalEntryId\":1001}",
            10,
            new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 6, 17, 0, 1, DateTimeKind.Utc)));
        var service = new FinancialCommandService(store);

        var own = await service.GetAsync(1, 10, commandId, TestContext.Current.CancellationToken);
        var otherUser = await service.GetAsync(1, 11, commandId, TestContext.Current.CancellationToken);

        Assert.Equal(FinancialCommandLookupStatus.Success, own.Status);
        Assert.Equal(FinancialCommandLookupStatus.NotFound, otherUser.Status);
    }

    private sealed class StubStore(FinancialCommandSnapshot command) : IFinancialCommandStore
    {
        public Task<FinancialCommandSnapshot?> GetAsync(
            long companyId,
            Guid commandId,
            CancellationToken cancellationToken) =>
            Task.FromResult<FinancialCommandSnapshot?>(
                command.CompanyId == companyId && command.CommandId == commandId
                    ? command
                    : null);
    }
}
