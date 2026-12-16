using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Currencies;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Currencies;

public sealed class EfFxAdministrationStore(string? connectionString) : IFxAdministrationStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<CurrencyAdministrationSnapshot>> ListCurrenciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await context.CurrencyMasters
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId)
            .OrderBy(item => item.Code)
            .Select(item => new CurrencyAdministrationSnapshot(
                item.Code,
                item.Scale,
                item.IsActive,
                item.RowVersion))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> CreateCurrencyAsync(
        FxAdministrationActor actor,
        CurrencyDefinition currency,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var companyExists = await context.Companies
            .AsNoTracking()
            .AnyAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (!companyExists)
        {
            return NotFound<CurrencyAdministrationSnapshot>("Company was not found.");
        }

        var existing = await context.CurrencyMasters
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[Currency] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Code] = {currency.Code}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return Conflict<CurrencyAdministrationSnapshot>(
                "CURRENCY_CODE_CONFLICT",
                "The currency code already exists for the authenticated company.");
        }

        var entity = new CurrencyMaster
        {
            CompanyId = actor.CompanyId,
            Code = currency.Code,
            Scale = currency.Scale,
            IsActive = true,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.CurrencyMasters.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "CURRENCY_CREATED",
            EntityType = "Currency",
            EntityId = entity.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                entity.Code,
                entity.Scale,
                entity.IsActive
            })
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(ToSnapshot(entity));
    }

    public async Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> SetCurrencyStateAsync(
        FxAdministrationActor actor,
        SetCurrencyStateAdministrationCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<CurrencyAdministrationSnapshot>("Company was not found.");
        }

        var currency = await context.CurrencyMasters
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Code == command.Code,
                cancellationToken);
        if (currency is null)
        {
            return NotFound<CurrencyAdministrationSnapshot>("Currency was not found.");
        }

        if (!currency.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Concurrency<CurrencyAdministrationSnapshot>(
                "Currency changed after it was loaded. Reload and retry.");
        }

        if (!command.IsActive &&
            string.Equals(company.BaseCurrencyCode, currency.Code, StringComparison.Ordinal))
        {
            return Validation<CurrencyAdministrationSnapshot>(
                "The company base currency cannot be deactivated.");
        }

        if (currency.IsActive == command.IsActive)
        {
            await transaction.CommitAsync(cancellationToken);
            return Success(ToSnapshot(currency));
        }

        var before = currency.IsActive;
        context.Entry(currency).Property(item => item.RowVersion).OriginalValue =
            command.ExpectedRowVersion;
        currency.IsActive = command.IsActive;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Concurrency<CurrencyAdministrationSnapshot>(
                "Currency changed during the state update.");
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "CURRENCY_STATE_CHANGED",
            EntityType = "Currency",
            EntityId = currency.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = JsonSerializer.Serialize(new { currency.Code, IsActive = before }),
            AfterJson = JsonSerializer.Serialize(new { currency.Code, currency.IsActive })
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(ToSnapshot(currency));
    }

    public async Task<IReadOnlyList<ExchangeRateAdministrationSnapshot>> ListExchangeRatesAsync(
        long companyId,
        string? transactionCurrencyCode,
        DateOnly? effectiveFrom,
        DateOnly? effectiveTo,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var query = context.ExchangeRateRecords
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (transactionCurrencyCode is not null)
        {
            query = query.Where(item =>
                item.TransactionCurrencyCode == transactionCurrencyCode);
        }

        if (effectiveFrom is not null)
        {
            query = query.Where(item => item.EffectiveDate >= effectiveFrom);
        }

        if (effectiveTo is not null)
        {
            query = query.Where(item => item.EffectiveDate <= effectiveTo);
        }

        return await query
            .OrderByDescending(item => item.EffectiveDate)
            .ThenByDescending(item => item.Id)
            .Take(limit)
            .Select(item => new ExchangeRateAdministrationSnapshot(
                item.Id,
                item.TransactionCurrencyCode,
                item.BaseCurrencyCode,
                item.Rate,
                item.EffectiveDate,
                item.Source,
                item.SourceReference,
                item.CreatedAtUtc,
                item.RowVersion))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<FxAdministrationResult<ExchangeRateAdministrationSnapshot>> RecordExchangeRateAsync(
        FxAdministrationActor actor,
        ExchangeRateQuote quote,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<ExchangeRateAdministrationSnapshot>("Company was not found.");
        }

        if (!string.Equals(company.BaseCurrencyCode, quote.BaseCurrencyCode, StringComparison.Ordinal))
        {
            return Validation<ExchangeRateAdministrationSnapshot>(
                "Exchange-rate base currency must match the authenticated company base currency.");
        }

        var currencies = await context.CurrencyMasters
            .AsNoTracking()
            .Where(item =>
                item.CompanyId == actor.CompanyId &&
                (item.Code == quote.TransactionCurrencyCode ||
                 item.Code == quote.BaseCurrencyCode))
            .ToArrayAsync(cancellationToken);
        if (currencies.Length != 2 || currencies.Any(item => !item.IsActive))
        {
            return Validation<ExchangeRateAdministrationSnapshot>(
                "Both exchange-rate currencies must exist and be active for the authenticated company.");
        }

        var normalizedReference = NormalizeOptional(quote.SourceReference);
        var existing = await context.ExchangeRateRecords
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[ExchangeRate] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [TransactionCurrencyCode] = {quote.TransactionCurrencyCode}
                   AND [BaseCurrencyCode] = {quote.BaseCurrencyCode}
                   AND [EffectiveDate] = {quote.EffectiveDate}
                   AND [Source] = {quote.Source}
                   AND (([SourceReference] IS NULL AND {normalizedReference} IS NULL)
                        OR [SourceReference] = {normalizedReference})
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            if (existing.Rate == quote.Rate)
            {
                await transaction.CommitAsync(cancellationToken);
                return Success(ToSnapshot(existing));
            }

            return Conflict<ExchangeRateAdministrationSnapshot>(
                "EXCHANGE_RATE_IDENTITY_CONFLICT",
                "The same exchange-rate provenance identity already exists with a different rate.");
        }

        var entity = new ExchangeRateRecord
        {
            CompanyId = actor.CompanyId,
            TransactionCurrencyCode = quote.TransactionCurrencyCode,
            BaseCurrencyCode = quote.BaseCurrencyCode,
            Rate = quote.Rate,
            EffectiveDate = quote.EffectiveDate,
            Source = quote.Source,
            SourceReference = normalizedReference,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.ExchangeRateRecords.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "EXCHANGE_RATE_RECORDED",
            EntityType = "ExchangeRate",
            EntityId = entity.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                entity.TransactionCurrencyCode,
                entity.BaseCurrencyCode,
                entity.Rate,
                entity.EffectiveDate,
                entity.Source,
                entity.SourceReference
            })
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(ToSnapshot(entity));
    }

    public async Task<FxRevaluationPage> ListRevaluationRunsAsync(
        long companyId,
        long? beforeId,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var query = context.FxRevaluationRuns
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (beforeId is not null)
        {
            query = query.Where(item => item.Id < beforeId);
        }

        var runs = await query
            .OrderByDescending(item => item.Id)
            .Take(pageSize + 1)
            .ToArrayAsync(cancellationToken);

        var hasMore = runs.Length > pageSize;
        var pageRuns = hasMore ? runs[..pageSize] : runs;
        var snapshots = await BuildRunSnapshotsAsync(context, pageRuns, cancellationToken);
        return new FxRevaluationPage(
            snapshots,
            hasMore ? pageRuns[^1].Id : null);
    }

    public async Task<FxRevaluationRunAdministrationSnapshot?> GetRevaluationRunAsync(
        long companyId,
        long runId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var run = await context.FxRevaluationRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == companyId && item.Id == runId,
                cancellationToken);
        if (run is null)
        {
            return null;
        }

        return (await BuildRunSnapshotsAsync(context, [run], cancellationToken))[0];
    }

    private static async Task<IReadOnlyList<FxRevaluationRunAdministrationSnapshot>> BuildRunSnapshotsAsync(
        LedgerFlowDbContext context,
        FxRevaluationRun[] runs,
        CancellationToken cancellationToken)
    {
        if (runs.Length == 0)
        {
            return [];
        }

        var runIds = runs.Select(item => item.Id).ToArray();
        var lines = await context.FxRevaluationLines
            .AsNoTracking()
            .Where(item => runIds.Contains(item.FxRevaluationRunId))
            .OrderBy(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var journalIds = runs
            .SelectMany(item => new[] { item.JournalEntryId, item.ReversalJournalEntryId })
            .Where(item => item.HasValue)
            .Select(item => item!.Value)
            .Distinct()
            .ToArray();
        var journalNumbers = journalIds.Length == 0
            ? new Dictionary<long, string?>()
            : await context.JournalEntries
                .AsNoTracking()
                .Where(item => journalIds.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.JournalNo, cancellationToken);

        return runs.Select(run =>
        {
            var runLines = lines
                .Where(line => line.FxRevaluationRunId == run.Id)
                .Select(line => new FxRevaluationLineSnapshot(
                    line.SourceJournalLineCurrencyFactId,
                    (FxExposureKind)line.ExposureKind,
                    line.OpenTransactionAmount,
                    line.PriorBaseCarryingAmount,
                    line.RevaluedBaseAmount,
                    line.SignedGainLossAmount,
                    line.IsActiveEffect))
                .ToArray();
            return new FxRevaluationRunAdministrationSnapshot(
                run.Id,
                run.RunKey,
                run.RevaluationDate,
                run.PostingDate,
                run.TransactionCurrencyCode,
                run.BaseCurrencyCode,
                run.Rate,
                run.RateEffectiveDate,
                run.RateSource,
                run.RateSourceReference,
                run.ExchangeRateRecordId,
                run.UnrealizedGainAccountId,
                run.UnrealizedLossAccountId,
                (FxRevaluationRunStatus)run.Status,
                run.JournalEntryId,
                run.JournalEntryId is { } journalId &&
                    journalNumbers.TryGetValue(journalId, out var journalNo)
                        ? journalNo
                        : null,
                run.ReversalJournalEntryId,
                run.ReversalJournalEntryId is { } reversalId &&
                    journalNumbers.TryGetValue(reversalId, out var reversalNo)
                        ? reversalNo
                        : null,
                run.CreatedByUserId,
                run.CreatedAtUtc,
                run.ReversedByUserId,
                run.ReversedAtUtc,
                run.RowVersion,
                runLines);
        }).ToArray();
    }

    private static CurrencyAdministrationSnapshot ToSnapshot(CurrencyMaster item) =>
        new(item.Code, item.Scale, item.IsActive, item.RowVersion.ToArray());

    private static ExchangeRateAdministrationSnapshot ToSnapshot(ExchangeRateRecord item) =>
        new(
            item.Id,
            item.TransactionCurrencyCode,
            item.BaseCurrencyCode,
            item.Rate,
            item.EffectiveDate,
            item.Source,
            item.SourceReference,
            item.CreatedAtUtc,
            item.RowVersion.ToArray());

    private static FxAdministrationResult<T> Success<T>(T value) =>
        new(FxAdministrationStatus.Success, value, []);

    private static FxAdministrationResult<T> NotFound<T>(string message) =>
        new(
            FxAdministrationStatus.NotFound,
            default,
            [new FxAdministrationIssue("RESOURCE_NOT_FOUND", message)]);

    private static FxAdministrationResult<T> Conflict<T>(string code, string message) =>
        new(
            FxAdministrationStatus.Conflict,
            default,
            [new FxAdministrationIssue(code, message)]);

    private static FxAdministrationResult<T> Concurrency<T>(string message) =>
        new(
            FxAdministrationStatus.ConcurrencyConflict,
            default,
            [new FxAdministrationIssue("CONCURRENCY_CONFLICT", message)]);

    private static FxAdministrationResult<T> Validation<T>(string message) =>
        new(
            FxAdministrationStatus.ValidationFailed,
            default,
            [new FxAdministrationIssue("VALIDATION_FAILED", message)]);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow SQL Server connection string is required.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
