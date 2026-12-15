using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Taxes;

public sealed class EfTaxComplianceStore(string? connectionString) : ITaxComplianceStore
{
    public const string TaxPeriodEntityType = "TaxPeriod";
    public const string TaxActivationEntityType = "TaxRegimeActivation";

    private static readonly JsonSerializerOptions AuditJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;

    public async Task<TaxComplianceResult<TaxPeriodSnapshot>> CreatePeriodAsync(
        TaxDocumentActor actor,
        CreateTaxPeriodCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = (await context.TaxPeriods
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[TaxPeriod] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {actor.CompanyId}
                     """)
                .AsNoTracking()
                .ToArrayAsync(cancellationToken))
            .Select(TaxCompliancePersistence.ToPeriodDefinition)
            .ToArray();
        var errors = TaxPeriodRules.ValidateNew(command.StartDate, command.EndDate, existing);
        if (errors.Count > 0)
        {
            return new TaxComplianceResult<TaxPeriodSnapshot>(
                TaxComplianceOperationStatus.ValidationFailed,
                null,
                errors
                    .Select(error => new TaxComplianceIssue(
                        error.Contains("overlap", StringComparison.Ordinal)
                            ? TaxComplianceIssueCodes.TaxPeriodOverlap
                            : TaxComplianceIssueCodes.ValidationFailed,
                        error))
                    .ToArray());
        }

        var period = new TaxPeriodRecord
        {
            CompanyId = actor.CompanyId,
            StartDate = command.StartDate,
            EndDate = command.EndDate,
            Status = (byte)TaxPeriodStatus.Open,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.TaxPeriods.Add(period);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(Audit(
            actor,
            "TAX_PERIOD_CREATED",
            TaxPeriodEntityType,
            period.Id,
            null,
            null,
            new { period.StartDate, period.EndDate, status = TaxPeriodStatus.Open.ToString() }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(ToSnapshot(period));
    }

    public async Task<TaxComplianceResult<TaxPeriodSnapshot>> ChangePeriodStatusAsync(
        TaxDocumentActor actor,
        long taxPeriodId,
        ChangeTaxPeriodStatusCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var period = await context.TaxPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[TaxPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {taxPeriodId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return Failure<TaxPeriodSnapshot>(
                TaxComplianceOperationStatus.NotFound,
                TaxComplianceIssueCodes.ResourceNotFound,
                "The tax period was not found in the authenticated company.");
        }

        if (!period.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure<TaxPeriodSnapshot>(
                TaxComplianceOperationStatus.ConcurrencyConflict,
                TaxComplianceIssueCodes.ConcurrencyConflict,
                "Tax period rowversion is stale.");
        }

        var current = (TaxPeriodStatus)period.Status;
        if (!TaxPeriodRules.CanTransition(current, command.TargetStatus))
        {
            return Failure<TaxPeriodSnapshot>(
                TaxComplianceOperationStatus.LifecycleConflict,
                TaxComplianceIssueCodes.TaxPeriodTransitionInvalid,
                $"A {current} tax period cannot change to {command.TargetStatus}.");
        }

        if (command.TargetStatus == TaxPeriodStatus.Filed)
        {
            var reconciliation = await TaxCompliancePersistence.ReconcileAsync(
                context,
                actor.CompanyId,
                period.StartDate,
                period.EndDate,
                cancellationToken);
            if (!reconciliation.IsBalanced)
            {
                var differing = reconciliation.Accounts
                    .Where(account => !account.IsBalanced)
                    .Select(account => account.AccountCode.Length > 0
                        ? account.AccountCode
                        : account.AccountId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return Failure<TaxPeriodSnapshot>(
                    TaxComplianceOperationStatus.LifecycleConflict,
                    TaxComplianceIssueCodes.TaxReconciliationUnbalanced,
                    "A tax period can be filed only when its tax subledger reconciles to the posted tax-control accounts. Differing accounts: " +
                    string.Join(", ", differing) + ".");
            }
        }

        var reason = command.Reason.Trim();
        context.Entry(period).Property(item => item.RowVersion).OriginalValue = command.ExpectedRowVersion;
        period.Status = (byte)command.TargetStatus;
        period.StatusChangedByUserId = actor.UserId;
        period.StatusChangedAtUtc = actor.OccurredAtUtc;
        period.StatusReason = reason;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<TaxPeriodSnapshot>(
                TaxComplianceOperationStatus.ConcurrencyConflict,
                TaxComplianceIssueCodes.ConcurrencyConflict,
                "Tax period rowversion changed during the status change.");
        }

        context.AuditEvents.Add(Audit(
            actor,
            "TAX_PERIOD_STATUS_CHANGED",
            TaxPeriodEntityType,
            period.Id,
            reason,
            new { status = current.ToString() },
            new { period.StartDate, period.EndDate, status = command.TargetStatus.ToString() }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(ToSnapshot(period));
    }

    public async Task<IReadOnlyList<TaxPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var periods = await context.TaxPeriods
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId)
            .OrderBy(item => item.StartDate)
            .ToArrayAsync(cancellationToken);
        return periods.Select(record => ToSnapshot(record)).ToArray();
    }

    public async Task<TaxComplianceResult<TaxActivationSnapshot>> SetActivationAsync(
        TaxDocumentActor actor,
        SetTaxActivationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var activation = await context.TaxRegimeActivations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[TaxRegimeActivation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (activation is null && command.ExpectedRowVersion is not null)
        {
            return Failure<TaxActivationSnapshot>(
                TaxComplianceOperationStatus.ConcurrencyConflict,
                TaxComplianceIssueCodes.ConcurrencyConflict,
                "No tax activation exists for the supplied rowversion.");
        }

        if (activation is not null &&
            (command.ExpectedRowVersion is null || !activation.RowVersion.SequenceEqual(command.ExpectedRowVersion)))
        {
            return Failure<TaxActivationSnapshot>(
                TaxComplianceOperationStatus.ConcurrencyConflict,
                TaxComplianceIssueCodes.ConcurrencyConflict,
                "Tax activation rowversion is missing or stale.");
        }

        var definition = TaxComplianceService.ToDefinition(command);
        object? before = activation is null ? null : AuditState(TaxCompliancePersistence.ToActivationDefinition(activation));
        if (activation is null)
        {
            activation = new TaxRegimeActivationRecord { CompanyId = actor.CompanyId };
            context.TaxRegimeActivations.Add(activation);
        }
        else
        {
            context.Entry(activation).Property(item => item.RowVersion).OriginalValue = command.ExpectedRowVersion!;
        }

        activation.IsActive = definition.IsActive;
        activation.AuthorityReference = definition.AuthorityReference;
        activation.AuthorityVerifiedOn = definition.AuthorityVerifiedOn;
        activation.ProfessionalReviewReference = definition.ProfessionalReviewReference;
        activation.ReviewValidUntil = definition.ReviewValidUntil;
        activation.UpdatedByUserId = actor.UserId;
        activation.UpdatedAtUtc = actor.OccurredAtUtc;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<TaxActivationSnapshot>(
                TaxComplianceOperationStatus.ConcurrencyConflict,
                TaxComplianceIssueCodes.ConcurrencyConflict,
                "Tax activation rowversion changed during the update.");
        }

        context.AuditEvents.Add(Audit(
            actor,
            "TAX_ACTIVATION_CHANGED",
            TaxActivationEntityType,
            activation.Id,
            command.Reason.Trim(),
            before,
            AuditState(definition)));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TaxComplianceResult<TaxActivationSnapshot>(
            TaxComplianceOperationStatus.Success,
            ToSnapshot(activation),
            []);
    }

    public async Task<TaxActivationSnapshot?> GetActivationAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var activation = await context.TaxRegimeActivations
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId, cancellationToken);
        return activation is null ? null : ToSnapshot(activation);
    }

    public async Task<TaxSubledgerSummary> GetSubledgerAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var postedStatus = (byte)JournalStatus.Posted;
        var rows = await (
                from fact in context.JournalLineTaxFacts.AsNoTracking()
                join line in context.JournalEntryLines.AsNoTracking()
                    on new { fact.CompanyId, Id = fact.JournalEntryLineId } equals new { line.CompanyId, line.Id }
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId } equals new { journal.CompanyId, journal.Id }
                join code in context.TaxCodes.AsNoTracking()
                    on new { fact.CompanyId, Id = fact.TaxCodeId } equals new { code.CompanyId, code.Id }
                where fact.CompanyId == companyId &&
                      journal.Status == postedStatus &&
                      journal.PostingDate >= fromDate &&
                      journal.PostingDate <= toDate
                select new
                {
                    fact.Id,
                    JournalEntryId = journal.Id,
                    journal.JournalNo,
                    journal.PostingDate,
                    fact.TaxPointDate,
                    TaxCode = code.Code,
                    code.Direction,
                    code.Treatment,
                    fact.AdjustmentKind,
                    IsReversal = fact.ReversalOfTaxFactId != null,
                    fact.CurrencyCode,
                    fact.NetAmount,
                    fact.TaxAmount,
                    fact.RecoverableTaxAmount,
                    fact.NonRecoverableTaxAmount
                })
            .ToArrayAsync(cancellationToken);

        return TaxSubledger.Build(
            fromDate,
            toDate,
            rows
                .Select(row => new TaxSubledgerEntry(
                    row.Id,
                    row.JournalEntryId,
                    row.JournalNo ?? string.Empty,
                    row.PostingDate,
                    row.TaxPointDate,
                    row.TaxCode,
                    (TaxFlowDirection)row.Direction,
                    (TaxTreatment)row.Treatment,
                    (TaxAdjustmentKind)row.AdjustmentKind,
                    row.IsReversal,
                    row.CurrencyCode,
                    row.NetAmount,
                    row.TaxAmount,
                    row.RecoverableTaxAmount,
                    row.NonRecoverableTaxAmount))
                .ToArray());
    }

    public async Task<TaxReconciliationReport> GetReconciliationAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await TaxCompliancePersistence.ReconcileAsync(
            context,
            companyId,
            fromDate,
            toDate,
            cancellationToken);
    }

    private static object AuditState(TaxActivationDefinition definition) =>
        new
        {
            definition.IsActive,
            definition.AuthorityReference,
            definition.AuthorityVerifiedOn,
            definition.ProfessionalReviewReference,
            definition.ReviewValidUntil
        };

    private static AuditEvent Audit(
        TaxDocumentActor actor,
        string eventType,
        string entityType,
        long entityId,
        string? reason,
        object? before,
        object after) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, AuditJsonOptions),
            AfterJson = JsonSerializer.Serialize(after, AuditJsonOptions)
        };

    private static TaxPeriodSnapshot ToSnapshot(TaxPeriodRecord record) =>
        new(
            record.Id,
            record.StartDate,
            record.EndDate,
            (TaxPeriodStatus)record.Status,
            record.StatusChangedByUserId,
            record.StatusChangedAtUtc,
            record.StatusReason,
            record.RowVersion.ToArray());

    private static TaxActivationSnapshot ToSnapshot(TaxRegimeActivationRecord record) =>
        new(
            record.IsActive,
            record.AuthorityReference,
            record.AuthorityVerifiedOn,
            record.ProfessionalReviewReference,
            record.ReviewValidUntil,
            record.UpdatedByUserId,
            record.UpdatedAtUtc,
            record.RowVersion.ToArray());

    private static TaxComplianceResult<TaxPeriodSnapshot> Success(TaxPeriodSnapshot snapshot) =>
        new(TaxComplianceOperationStatus.Success, snapshot, []);

    private static TaxComplianceResult<T> Failure<T>(
        TaxComplianceOperationStatus status,
        string code,
        string message)
        where T : class =>
        new(status, null, [new TaxComplianceIssue(code, message)]);

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow SQL Server connection string is required.");
        }

        return new LedgerFlowDbContext(
            new DbContextOptionsBuilder<LedgerFlowDbContext>()
                .UseSqlServer(_connectionString)
                .Options);
    }
}
