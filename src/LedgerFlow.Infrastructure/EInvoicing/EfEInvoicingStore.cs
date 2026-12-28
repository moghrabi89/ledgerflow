using System.Data;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.EInvoicing;

public sealed class EfEInvoicingStore : IEInvoicingStore
{
    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfEInvoicingStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfEInvoicingStore(DbContextOptions<LedgerFlowDbContext> options)
        : this(() => new LedgerFlowDbContext(options))
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    private EfEInvoicingStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    public async Task<EInvoiceCompanyConfigurationRecord?> GetCompanyConfigAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.EInvoiceCompanyConfigurations
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.CompanyId == companyId, cancellationToken);
    }

    public async Task<EInvoiceCompanyConfigurationRecord> UpsertCompanyConfigAsync(
        EInvoiceCompanyConfigurationRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = await context.EInvoiceCompanyConfigurations
            .SingleOrDefaultAsync(c => c.CompanyId == record.CompanyId, cancellationToken);

        if (existing is null)
        {
            context.EInvoiceCompanyConfigurations.Add(record);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }

        existing.EnvironmentKey = record.EnvironmentKey;
        existing.EndpointUrl = record.EndpointUrl;
        existing.CredentialKey = record.CredentialKey;
        existing.IsEnabled = record.IsEnabled;
        existing.IsSandboxVerified = record.IsSandboxVerified;
        existing.IstdGuideReference = record.IstdGuideReference;
        existing.IstdGuideVerifiedOnUtc = record.IstdGuideVerifiedOnUtc;
        existing.ProfessionalReviewReference = record.ProfessionalReviewReference;
        existing.ProfessionalReviewValidUntilUtc = record.ProfessionalReviewValidUntilUtc;
        existing.ActivationState = record.ActivationState;
        existing.ActivityNumber = record.ActivityNumber;
        existing.SellerCity = record.SellerCity;
        existing.SellerPostalCode = record.SellerPostalCode;
        existing.SellerGovernorate = record.SellerGovernorate;
        existing.SellerCountryCode = record.SellerCountryCode;
        existing.JoFotaraTaxpayerRegime = record.JoFotaraTaxpayerRegime;
        existing.UpdatedAtUtc = record.UpdatedAtUtc;
        existing.UpdatedByUserId = record.UpdatedByUserId;

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return existing;
    }

    public async Task<EInvoiceSubmissionRecord?> GetSubmissionByIdAsync(
        long companyId,
        long submissionId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.EInvoiceSubmissions
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.CompanyId == companyId && s.Id == submissionId, cancellationToken);
    }

    public async Task<EInvoiceSubmissionRecord?> GetAcceptedSubmissionForDocumentAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.EInvoiceSubmissions
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId &&
                s.CustomerDocumentId == customerDocumentId &&
                s.Status == (int)EInvoiceSubmissionStatus.Accepted)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<EInvoiceSubmissionRecord?> GetLatestSubmissionForDocumentAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.EInvoiceSubmissions
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.CustomerDocumentId == customerDocumentId)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<EInvoiceSubmissionRecord> Items, int TotalCount)> GetQueuePageAsync(
        long companyId,
        EInvoiceQueueQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();
        var filtered = context.EInvoiceSubmissions
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId);

        if (query.Status.HasValue)
        {
            var statusInt = (int)query.Status.Value;
            filtered = filtered.Where(s => s.Status == statusInt);
        }

        if (query.CustomerDocumentId.HasValue)
        {
            var docId = query.CustomerDocumentId.Value;
            filtered = filtered.Where(s => s.CustomerDocumentId == docId);
        }

        var totalCount = await filtered.CountAsync(cancellationToken);
        var items = await filtered
            .OrderByDescending(s => s.CreatedAtUtc)
            .ThenByDescending(s => s.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToArrayAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<EInvoiceSubmissionRecord>> GetDueSubmissionsAsync(
        int maxBatchSize,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var pending = (int)EInvoiceSubmissionStatus.Pending;
        var retry = (int)EInvoiceSubmissionStatus.Retry;

        return await context.EInvoiceSubmissions
            .AsNoTracking()
            .Where(s => s.Status == pending || s.Status == retry)
            .OrderBy(s => s.UpdatedAtUtc)
            .ThenBy(s => s.Id)
            .Take(maxBatchSize)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<EInvoiceSubmissionRecord> CreateSubmissionAsync(
        EInvoiceSubmissionRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.EInvoiceSubmissions.Add(record);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<EInvoiceSubmissionRecord> UpdateSubmissionAsync(
        EInvoiceSubmissionRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = await context.EInvoiceSubmissions
            .SingleOrDefaultAsync(
                s => s.CompanyId == record.CompanyId && s.Id == record.Id,
                cancellationToken);
        if (existing is null)
        {
            throw new EInvoicingDomainException(
                EInvoicingService.SubmissionNotFoundErrorCode,
                $"E-invoice submission {record.Id} was not found.");
        }

        if (record.RowVersion.Length > 0 && !existing.RowVersion.SequenceEqual(record.RowVersion))
        {
            throw new DbUpdateConcurrencyException(
                $"E-invoice submission {record.Id} was modified concurrently.");
        }

        existing.OutboxMessageId = record.OutboxMessageId;
        existing.SubtypeCode = record.SubtypeCode;
        existing.Status = record.Status;
        existing.PayloadSha256Hex = record.PayloadSha256Hex;
        existing.CreditNoteReason = record.CreditNoteReason;
        existing.OriginalInvoiceUuid = record.OriginalInvoiceUuid;
        existing.QrCode = record.QrCode;
        existing.SignedXmlSha256Hex = record.SignedXmlSha256Hex;
        existing.SignedXmlEvidenceId = record.SignedXmlEvidenceId;
        existing.LastHttpStatusCode = record.LastHttpStatusCode;
        existing.LastErrorCode = record.LastErrorCode;
        existing.LastSafeMessage = record.LastSafeMessage;
        existing.AttemptCount = record.AttemptCount;
        existing.SubmittedAtUtc = record.SubmittedAtUtc;
        existing.AcceptedAtUtc = record.AcceptedAtUtc;
        existing.UpdatedAtUtc = record.UpdatedAtUtc;

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return existing;
    }

    public async Task<EInvoiceDocumentContext?> LoadCustomerDocumentContextAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var document = await context.CustomerDocuments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                d => d.CompanyId == companyId && d.Id == customerDocumentId,
                cancellationToken);
        if (document is null)
        {
            return null;
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken);
        if (company is null)
        {
            return null;
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == document.CustomerPartyId,
                cancellationToken);
        if (party is null)
        {
            return null;
        }

        var companyConfig = await context.EInvoiceCompanyConfigurations
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .OrderByDescending(c => c.UpdatedAtUtc)
            .ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var partyFiscalProfile = await context.EInvoicePartyFiscalProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.PartyId == party.Id,
                cancellationToken);

        var lines = await context.CustomerDocumentLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.CustomerDocumentId == customerDocumentId)
            .OrderBy(l => l.LineNo)
            .ToArrayAsync(cancellationToken);

        var taxCodeIds = lines.Select(l => l.TaxCodeId).Distinct().ToArray();
        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(t => t.CompanyId == companyId && taxCodeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        var taxCodeMappings = await context.EInvoiceTaxCodeMappings
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && taxCodeIds.Contains(m.TaxCodeId))
            .ToDictionaryAsync(m => m.TaxCodeId, cancellationToken);

        var rateVersions = (await context.TaxRateVersions
                .AsNoTracking()
                .Where(r => r.CompanyId == companyId && taxCodeIds.Contains(r.TaxCodeId))
                .ToArrayAsync(cancellationToken))
            .GroupBy(r => r.TaxCodeId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        string? originalDocumentNumber = null;
        DateOnly? originalDocumentDate = null;
        Guid? originalInvoiceUuid = null;
        if (document.OriginalCustomerDocumentId is { } originalId)
        {
            var originalDoc = await context.CustomerDocuments
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Id == originalId)
                .Select(d => new { d.DocumentNumber, d.DocumentDate })
                .SingleOrDefaultAsync(cancellationToken);

            originalDocumentNumber = originalDoc?.DocumentNumber;
            originalDocumentDate = originalDoc?.DocumentDate;

            originalInvoiceUuid = await context.EInvoiceSubmissions
                .AsNoTracking()
                .Where(s => s.CompanyId == companyId &&
                    s.CustomerDocumentId == originalId &&
                    s.Status == (int)EInvoiceSubmissionStatus.Accepted)
                .OrderByDescending(s => s.Id)
                .Select(s => (Guid?)s.InvoiceUuid)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var seller = new JoFotaraSellerProfile(
            company.TaxRegistrationNo ?? string.Empty,
            companyConfig?.ActivityNumber ?? string.Empty,
            company.NameEn,
            companyConfig?.SellerCity ?? string.Empty,
            companyConfig?.SellerPostalCode ?? string.Empty,
            companyConfig?.SellerGovernorate ?? string.Empty,
            string.IsNullOrWhiteSpace(companyConfig?.SellerCountryCode) ? "JO" : companyConfig.SellerCountryCode,
            companyConfig?.JoFotaraTaxpayerRegime.HasValue == true
                ? (JoFotaraTaxpayerRegime)companyConfig.JoFotaraTaxpayerRegime.Value
                : JoFotaraTaxpayerRegime.GeneralSalesTax);

        var buyer = new JoFotaraBuyerProfile(
            party.NameEn,
            partyFiscalProfile?.BuyerIdentifierScheme.HasValue == true
                ? (JoFotaraBuyerIdentifierScheme)partyFiscalProfile.BuyerIdentifierScheme.Value
                : null,
            partyFiscalProfile?.BuyerIdentifierValue,
            partyFiscalProfile?.BuyerCity,
            partyFiscalProfile?.BuyerPostalCode,
            partyFiscalProfile?.BuyerGovernorate,
            string.IsNullOrWhiteSpace(partyFiscalProfile?.BuyerCountryCode) ? "JO" : partyFiscalProfile.BuyerCountryCode);

        var isCreditOrReturn = document.Kind == (byte)CustomerDocumentKind.CreditNote ||
            document.Kind == (byte)CustomerDocumentKind.SalesReturn;
        var effectiveTaxDate = isCreditOrReturn && originalDocumentDate.HasValue
            ? originalDocumentDate.Value
            : document.DocumentDate;

        var lineData = new List<EInvoiceDocumentLineData>(lines.Length);
        foreach (var line in lines)
        {
            taxCodes.TryGetValue(line.TaxCodeId, out var taxCode);
            taxCodeMappings.TryGetValue(line.TaxCodeId, out var taxCodeMapping);
            var ratePercent = ResolveEffectiveRatePercent(
                rateVersions.TryGetValue(line.TaxCodeId, out var versions) ? versions : [],
                effectiveTaxDate);

            var category = ResolveTaxCategory(taxCode, taxCodeMapping, ratePercent);
            lineData.Add(new EInvoiceDocumentLineData(
                line.LineNo,
                line.Description ?? $"Line {line.LineNo}",
                line.Quantity,
                line.UnitPrice,
                line.Amount,
                line.TaxCodeId,
                ratePercent,
                category,
                taxCodeMapping?.JoFotaraExemptionReasonCode,
                taxCodeMapping?.JoFotaraExemptionReasonText));
        }

        return new EInvoiceDocumentContext(
            document.CompanyId,
            document.Id,
            document.DocumentNumber,
            document.DocumentDate,
            document.CurrencyCode,
            document.Kind,
            document.Settlement,
            document.PricingBasis,
            document.Status,
            document.GrossAmount,
            document.OriginalCustomerDocumentId,
            originalDocumentNumber,
            originalInvoiceUuid,
            seller,
            buyer,
            lineData);
    }

    private static decimal ResolveEffectiveRatePercent(
        TaxRateVersionRecord[] versions,
        DateOnly documentDate)
    {
        var activeStatus = (byte)TaxRuleVersionStatus.Active;
        var active = versions
            .Where(v =>
                v.Status == activeStatus &&
                v.EffectiveFrom <= documentDate &&
                (!v.EffectiveTo.HasValue || v.EffectiveTo.Value >= documentDate))
            .OrderByDescending(v => v.Version)
            .FirstOrDefault();

        return active?.RatePercent ?? 0m;
    }

    private static JoFotaraTaxCategoryCode ResolveTaxCategory(
        TaxCodeRecord? taxCode,
        EInvoiceTaxCodeMappingRecord? taxCodeMapping,
        decimal ratePercent)
    {
        if (taxCodeMapping?.JoFotaraTaxCategory is { } configured)
        {
            return (JoFotaraTaxCategoryCode)configured;
        }

        if (taxCode is not null)
        {
            var treatment = (TaxTreatment)taxCode.Treatment;
            if (treatment == TaxTreatment.Exempt)
            {
                return JoFotaraTaxCategoryCode.Exempt;
            }

            if (treatment == TaxTreatment.ZeroRated)
            {
                return JoFotaraTaxCategoryCode.ZeroRated;
            }
        }

        return ratePercent > 0m
            ? JoFotaraTaxCategoryCode.Standard
            : JoFotaraTaxCategoryCode.ZeroRated;
    }
}
