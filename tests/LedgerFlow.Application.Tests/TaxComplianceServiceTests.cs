using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Tests;

public sealed class TaxComplianceServiceTests
{
    private static readonly TaxDocumentActor Actor = new(10, 20, Guid.Parse("8b2b7d4a-0d1f-4c3e-9e43-5a1b8d6c1001"), new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc));
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 1];
    private static readonly byte[] ShortRowVersion = [1, 2];
    private static readonly byte[] SingleByteRowVersion = [1];

    [Fact]
    public async Task ValidCommandsReachTheStoreAndInvalidCommandsAreRejectedFirst()
    {
        var store = new RecordingStore();
        var service = new TaxComplianceService(store);

        Assert.Equal(TaxComplianceOperationStatus.Success, (await service.CreatePeriodAsync(Actor, new CreateTaxPeriodCommand(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)), CancellationToken.None)).Status);
        Assert.Equal(TaxComplianceOperationStatus.Success, (await service.ChangePeriodStatusAsync(Actor, 5, new ChangeTaxPeriodStatusCommand(TaxPeriodStatus.Closed, RowVersion, "Return prepared"), CancellationToken.None)).Status);
        Assert.Equal(TaxComplianceOperationStatus.Success, (await service.SetActivationAsync(Actor, Activation(), CancellationToken.None)).Status);
        Assert.Equal(TaxComplianceOperationStatus.Success, (await service.GetSubledgerAsync(10, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), CancellationToken.None)).Status);
        Assert.True((await service.GetReconciliationAsync(10, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), CancellationToken.None)).Value!.IsBalanced);
        Assert.Equal(5, store.Calls);

        var period = await service.CreatePeriodAsync(Actor, new CreateTaxPeriodCommand(new DateOnly(2026, 9, 30), new DateOnly(2026, 9, 1)), CancellationToken.None);
        Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, period.Status);

        var change = await service.ChangePeriodStatusAsync(Actor, 0, new ChangeTaxPeriodStatusCommand((TaxPeriodStatus)9, ShortRowVersion, " "), CancellationToken.None);
        Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, change.Status);
        Assert.Equal(4, change.Issues.Count);

        var activation = await service.SetActivationAsync(
            Actor,
            Activation() with { AuthorityReference = " ", ExpectedRowVersion = SingleByteRowVersion, Reason = new string('R', TaxComplianceService.MaximumReasonLength + 1) },
            CancellationToken.None);
        Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, activation.Status);
        Assert.Equal(3, activation.Issues.Count);

        var subledger = await service.GetSubledgerAsync(10, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 2), CancellationToken.None);
        Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, subledger.Status);
        var reconciliation = await service.GetReconciliationAsync(10, new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1), CancellationToken.None);
        Assert.Equal(TaxComplianceOperationStatus.ValidationFailed, reconciliation.Status);

        Assert.Equal(5, store.Calls);
        Assert.All(
            period.Issues.Concat(change.Issues).Concat(activation.Issues).Concat(subledger.Issues),
            issue => Assert.Equal(TaxComplianceIssueCodes.ValidationFailed, issue.Code));
    }

    [Fact]
    public void SubledgerRangeAndActivationDefinitionAreNormalized()
    {
        Assert.Empty(TaxComplianceService.ValidateSubledgerRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        Assert.Single(TaxComplianceService.ValidateSubledgerRange(default, new DateOnly(2026, 12, 31)));
        Assert.Single(TaxComplianceService.ValidateSubledgerRange(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1)));
        Assert.Single(TaxComplianceService.ValidateSubledgerRange(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2)));

        var definition = TaxComplianceService.ToDefinition(Activation() with { AuthorityReference = " ISTD-1 ", ProfessionalReviewReference = " PR-1 " });
        Assert.Equal("ISTD-1", definition.AuthorityReference);
        Assert.Equal("PR-1", definition.ProfessionalReviewReference);
        Assert.True(definition.IsActive);
    }

    private static SetTaxActivationCommand Activation() =>
        new(
            true,
            "ISTD-SYNTHETIC",
            new DateOnly(2026, 1, 1),
            "PR-TAX-SYNTHETIC",
            new DateOnly(2026, 12, 31),
            null,
            "Initial activation");

    private sealed class RecordingStore : ITaxComplianceStore
    {
        public int Calls { get; private set; }

        public Task<TaxComplianceResult<TaxPeriodSnapshot>> CreatePeriodAsync(TaxDocumentActor actor, CreateTaxPeriodCommand command, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Success(Period(command.StartDate, command.EndDate, TaxPeriodStatus.Open)));
        }

        public Task<TaxComplianceResult<TaxPeriodSnapshot>> ChangePeriodStatusAsync(TaxDocumentActor actor, long taxPeriodId, ChangeTaxPeriodStatusCommand command, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Success(Period(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), command.TargetStatus)));
        }

        public Task<IReadOnlyList<TaxPeriodSnapshot>> ListPeriodsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaxPeriodSnapshot>>([]);

        public Task<TaxComplianceResult<TaxActivationSnapshot>> SetActivationAsync(TaxDocumentActor actor, SetTaxActivationCommand command, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new TaxComplianceResult<TaxActivationSnapshot>(
                TaxComplianceOperationStatus.Success,
                new TaxActivationSnapshot(command.IsActive, command.AuthorityReference, command.AuthorityVerifiedOn, command.ProfessionalReviewReference, command.ReviewValidUntil, actor.UserId, actor.OccurredAtUtc, RowVersion),
                []));
        }

        public Task<TaxActivationSnapshot?> GetActivationAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<TaxActivationSnapshot?>(null);

        public Task<TaxReconciliationReport> GetReconciliationAsync(long companyId, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new TaxReconciliationReport(fromDate, toDate, true, []));
        }

        public Task<TaxSubledgerSummary> GetSubledgerAsync(long companyId, DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(TaxSubledger.Build(fromDate, toDate, []));
        }

        private static TaxPeriodSnapshot Period(DateOnly start, DateOnly end, TaxPeriodStatus status) =>
            new(5, start, end, status, null, null, null, RowVersion);

        private static TaxComplianceResult<TaxPeriodSnapshot> Success(TaxPeriodSnapshot snapshot) =>
            new(TaxComplianceOperationStatus.Success, snapshot, []);
    }
}
