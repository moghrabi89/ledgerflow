using System.Data;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Taxes;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Purchasing;

public sealed class EfSupplierDocumentStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : ISupplierDocumentStore
{
    public const string PostedEventType = "SUPPLIER_DOCUMENT_POSTED";
    public const string ReversedEventType = "SUPPLIER_DOCUMENT_REVERSED";

    private readonly string? _connectionString = connectionString;
    private readonly EfTaxDocumentStore _taxPosting = new(connectionString, faultInjector);

    public async Task<SupplierDocumentSnapshot?> GetAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var record = await context.SupplierDocuments
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == documentId, cancellationToken);
        return record is null ? null : ToSnapshot(record);
    }

    public async Task<IReadOnlyList<SupplierDocumentSnapshot>> ListAsync(
        long companyId,
        long? supplierPartyId,
        SupplierDocumentStatus? status,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var query = context.SupplierDocuments
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (supplierPartyId.HasValue)
        {
            query = query.Where(item => item.SupplierPartyId == supplierPartyId.Value);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(item => item.Status == statusByte);
        }

        var records = await query
            .OrderByDescending(item => item.InvoiceDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .ToArrayAsync(cancellationToken);
        return records.Select(ToSnapshot).ToArray();
    }

    public async Task<SupplierDocumentResult<SupplierDocumentSnapshot>> CreateDraftAsync(
        PurchasingActor actor,
        CreateSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return Failure<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.NotFound,
                SupplierDocumentIssueCodes.ResourceNotFound,
                "The authenticated company was not found.");
        }

        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Code == company.BaseCurrencyCode,
                cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return Failure<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                SupplierDocumentIssueCodes.ConfigurationInvalid,
                "The company base currency must exist and be active before supplier documents can be recorded.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Id == command.SupplierPartyId,
                cancellationToken);
        if (party is null ||
            !party.IsActive ||
            party.IsPendingApproval ||
            !SupplierPurchasingRules.IsSupplierRole((PartyType)party.PartyType))
        {
            return Failure<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                SupplierDocumentIssueCodes.SupplierInvalid,
                "The supplier must be an active, approved Supplier or Both Party of the authenticated company.");
        }

        var netDays = 0;
        if (command.Settlement == PurchaseSettlementTerms.Credit)
        {
            var profile = await context.SupplierPurchasingProfiles
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id && item.IsActive,
                    cancellationToken);
            if (profile is null)
            {
                return Failure<SupplierDocumentSnapshot>(
                    SupplierDocumentOperationStatus.ValidationFailed,
                    SupplierDocumentIssueCodes.PurchasingTermsRequired,
                    "A credit purchase requires an active purchasing profile with payment terms for the supplier.");
            }

            netDays = profile.PaymentTermsNetDays;
        }

        DateOnly? originalInvoiceDate = null;
        SupplierDocumentRecord? originalDocument = null;
        if (command.OriginalSupplierDocumentId is { } originalId)
        {
            var original = await context.SupplierDocuments
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.CompanyId == actor.CompanyId && item.Id == originalId,
                    cancellationToken);
            if (original is null ||
                original.SupplierPartyId != party.Id ||
                original.Kind != (byte)SupplierDocumentKind.Invoice ||
                original.Status != (byte)SupplierDocumentStatus.Posted ||
                original.InvoiceDate > command.InvoiceDate ||
                original.PurchaseOrderId != command.PurchaseOrderId)
            {
                return Failure<SupplierDocumentSnapshot>(
                    SupplierDocumentOperationStatus.ValidationFailed,
                    SupplierDocumentIssueCodes.OriginalDocumentInvalid,
                    "An adjustment must reference a posted invoice of the same supplier and order, dated on or before it.");
            }

            originalInvoiceDate = original.InvoiceDate;
            originalDocument = original;
        }

        PurchaseOrderRecord? order = null;
        var orderLines = new Dictionary<long, PurchaseOrderLineRecord>();
        if (command.PurchaseOrderId is { } orderId)
        {
            order = await context.PurchaseOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == orderId, cancellationToken);
            if (order is null ||
                order.SupplierPartyId != party.Id ||
                !string.Equals(order.CurrencyCode, currency.Code, StringComparison.Ordinal) ||
                order.Status is not ((byte)PurchaseOrderStatus.Issued or (byte)PurchaseOrderStatus.PartiallyReceived or (byte)PurchaseOrderStatus.Received))
            {
                return Failure<SupplierDocumentSnapshot>(
                    SupplierDocumentOperationStatus.ValidationFailed,
                    SupplierDocumentIssueCodes.PurchaseOrderInvalid,
                    "The purchase order must be an issued or received order of the same supplier in the base currency.");
            }

            orderLines = await context.PurchaseOrderLines
                .AsNoTracking()
                .Where(item => item.CompanyId == actor.CompanyId && item.PurchaseOrderId == order.Id)
                .ToDictionaryAsync(item => item.Id, cancellationToken);
        }

        var matchIssues = EvaluateOrderLines(command.Kind, command.Lines, order, orderLines, currency.Scale);
        if (matchIssues.Count > 0)
        {
            return new SupplierDocumentResult<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                null,
                matchIssues);
        }

        var accountIds = command.Lines
            .Select(line => line.AccountId)
            .Append(command.SettlementAccountId)
            .Distinct()
            .ToArray();
        var activeAccounts = await context.Accounts
            .AsNoTracking()
            .CountAsync(
                item => item.CompanyId == actor.CompanyId &&
                    accountIds.Contains(item.Id) &&
                    item.IsActive &&
                    item.IsPostingAccount,
                cancellationToken);
        if (activeAccounts != accountIds.Length)
        {
            return Failure<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                SupplierDocumentIssueCodes.ConfigurationInvalid,
                "Every account of the supplier document must be an active posting account of the authenticated company.");
        }

        var taxCodeIds = command.Lines.Select(line => line.TaxCodeId).Distinct().ToArray();
        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        if (taxCodeIds.Any(id => !taxCodes.TryGetValue(id, out var code) ||
                !code.IsActive ||
                code.Direction != (byte)TaxFlowDirection.Input))
        {
            return Failure<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                SupplierDocumentIssueCodes.ConfigurationInvalid,
                "Every supplier document line must reference an active input tax code of the authenticated company.");
        }

        var rateVersions = (await context.TaxRateVersions
                .AsNoTracking()
                .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.TaxCodeId))
                .ToArrayAsync(cancellationToken))
            .GroupBy(item => item.TaxCodeId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TaxRateVersion>)group
                    .Select(item => new TaxRateVersion(
                        taxCodes[item.TaxCodeId].Code,
                        item.Version,
                        item.EffectiveFrom,
                        item.EffectiveTo,
                        item.RatePercent,
                        item.RecoverablePercent,
                        (TaxRuleVersionStatus)item.Status,
                        item.Source,
                        item.SourceReference))
                    .ToArray());

        var evaluation = SupplierInvoiceComposer.Compose(new SupplierInvoiceDefinition(
            actor.CompanyId,
            party.Id,
            (PartyType)party.PartyType,
            command.Kind,
            command.Settlement,
            command.SupplierInvoiceNumber,
            command.InvoiceDate,
            originalInvoiceDate,
            netDays,
            command.SettlementAccountId,
            command.PricingBasis,
            new CurrencyDefinition(currency.Code, currency.Scale),
            command.Lines
                .Select(line =>
                {
                    var code = taxCodes[line.TaxCodeId];
                    return new TaxDocumentLineDefinition(
                        line.LineNo,
                        line.AccountId,
                        new TaxCodeDefinition(
                            code.Code,
                            (TaxFlowDirection)code.Direction,
                            (TaxTreatment)code.Treatment,
                            (TaxSupplyLocation)code.SupplyLocation),
                        rateVersions.TryGetValue(code.Id, out var versions) ? versions : [],
                        code.TaxAccountId,
                        line.Amount,
                        NormalizeOptional(line.Description));
                })
                .ToArray()));
        if (!evaluation.IsValid)
        {
            return new SupplierDocumentResult<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                null,
                evaluation.Errors
                    .Select(error => new SupplierDocumentIssue(SupplierDocumentIssueCodes.ValidationFailed, error))
                    .ToArray());
        }

        var composition = evaluation.Composition!;
        if (originalDocument is not null &&
            command.Kind == SupplierDocumentKind.CreditNote)
        {
            var existingCreditsGross = await context.SupplierDocuments
                .AsNoTracking()
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.OriginalSupplierDocumentId == originalDocument.Id &&
                    item.Kind == (byte)SupplierDocumentKind.CreditNote &&
                    item.Status == (byte)SupplierDocumentStatus.Posted)
                .SumAsync(item => (decimal?)item.GrossAmount, cancellationToken) ?? 0m;
            if (existingCreditsGross + composition.Posting.GrossAmount > originalDocument.GrossAmount)
            {
                return Failure<SupplierDocumentSnapshot>(
                    SupplierDocumentOperationStatus.ValidationFailed,
                    SupplierDocumentIssueCodes.AmountMismatch,
                    "Credit note gross amount exceeds the remaining uncredited balance of the original invoice.");
            }
        }

        var identity = composition.Identity;
        var existing = await context.SupplierDocuments
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId &&
                item.Status != (byte)SupplierDocumentStatus.Reversed &&
                ((item.SupplierPartyId == party.Id && item.NormalizedNumber == identity.NormalizedNumber) ||
                 item.Fingerprint == identity.Fingerprint))
            .Select(item => new { item.SupplierPartyId, item.NormalizedNumber, item.Fingerprint })
            .ToArrayAsync(cancellationToken);
        var duplicate = SupplierInvoiceIdentityRules.Evaluate(
            identity,
            existing.Select(item => new SupplierInvoiceIdentity(item.SupplierPartyId, item.NormalizedNumber, item.Fingerprint)));
        if (duplicate != DuplicateSupplierInvoiceDecision.NotDuplicate)
        {
            return DuplicateFailure(duplicate);
        }

        var record = new SupplierDocumentRecord
        {
            CompanyId = actor.CompanyId,
            SupplierPartyId = party.Id,
            Kind = (byte)command.Kind,
            Settlement = (byte)command.Settlement,
            SupplierInvoiceNumber = command.SupplierInvoiceNumber.Trim(),
            NormalizedNumber = identity.NormalizedNumber,
            Fingerprint = identity.Fingerprint,
            InvoiceDate = command.InvoiceDate,
            DueDate = composition.DueDate,
            OriginalSupplierDocumentId = command.OriginalSupplierDocumentId,
            PurchaseOrderId = command.PurchaseOrderId,
            SettlementAccountId = command.SettlementAccountId,
            CurrencyCode = currency.Code,
            PricingBasis = (byte)command.PricingBasis,
            GrossAmount = composition.Posting.GrossAmount,
            Status = (byte)SupplierDocumentStatus.Draft,
            CreatedByUserId = actor.UserId
        };

        try
        {
            context.SupplierDocuments.Add(record);
            await context.SaveChangesAsync(cancellationToken);

            context.SupplierDocumentLines.AddRange(command.Lines.Select(line => new SupplierDocumentLineRecord
            {
                CompanyId = actor.CompanyId,
                SupplierDocumentId = record.Id,
                LineNo = line.LineNo,
                PurchaseOrderLineId = line.PurchaseOrderLineId,
                AccountId = line.AccountId,
                TaxCodeId = line.TaxCodeId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                Description = NormalizeOptional(line.Description)
            }));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return DuplicateFailure(DuplicateSupplierInvoiceDecision.SameSupplierAndNumber);
        }

        return new SupplierDocumentResult<SupplierDocumentSnapshot>(
            SupplierDocumentOperationStatus.Success,
            ToSnapshot(record),
            []);
    }

    public async Task<SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        PurchasingActor actor,
        long documentId,
        PostSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = command.ExpectedRowVersion;
        var requestHash = FinancialCommandRequestHash.ForSupplierDocumentPost(
            documentId,
            command.PostingDate,
            expectedRowVersion);

        SupplierDocumentRecord? lockedDocument = null;
        SupplierDocumentLineRecord[]? lockedLines = null;

        var extension = new TaxDocumentPostingExtension(
            command.CommandId,
            FinancialCommandTypes.PostSupplierDocument,
            PostedEventType,
            FinancialCommandTargetTypes.SupplierDocument,
            documentId,
            requestHash,
            async (context, token) =>
            {
                var loaded = await LockAndLoadAsync(context, actor.CompanyId, documentId, token);
                if (loaded is null)
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.NotFound,
                        null,
                        [new TaxDocumentIssue(SupplierDocumentIssueCodes.ResourceNotFound, "The supplier document was not found.")]);
                }

                var (document, lines, originalInvoiceDate, originalStatus, originalGrossAmount) = loaded.Value;
                if (document.Status != (byte)SupplierDocumentStatus.Draft ||
                    !document.RowVersion.SequenceEqual(expectedRowVersion))
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            SupplierDocumentIssueCodes.LifecycleConflict,
                            "The supplier document is no longer the unchanged draft that was requested for posting.")]);
                }

                if (document.OriginalSupplierDocumentId.HasValue &&
                    originalStatus != (byte)SupplierDocumentStatus.Posted)
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            SupplierDocumentIssueCodes.LifecycleConflict,
                            "The referenced original supplier document must remain posted before posting an adjustment.")]);
                }

                var kind = (SupplierDocumentKind)document.Kind;
                if (document.OriginalSupplierDocumentId is { } originalId &&
                    originalGrossAmount is { } origGross &&
                    kind == SupplierDocumentKind.CreditNote)
                {
                    var existingCreditsGross = await context.SupplierDocuments
                        .AsNoTracking()
                        .Where(item => item.CompanyId == actor.CompanyId &&
                            item.OriginalSupplierDocumentId == originalId &&
                            item.Kind == (byte)SupplierDocumentKind.CreditNote &&
                            item.Status == (byte)SupplierDocumentStatus.Posted)
                        .SumAsync(item => (decimal?)item.GrossAmount, token) ?? 0m;
                    if (existingCreditsGross + document.GrossAmount > origGross)
                    {
                        return new TaxDocumentResult<PostTaxDocumentCommand>(
                            TaxDocumentOperationStatus.LifecycleConflict,
                            null,
                            [new TaxDocumentIssue(
                                SupplierDocumentIssueCodes.AmountMismatch,
                                "Credit note gross amount exceeds the remaining uncredited balance of the original invoice.")]);
                    }
                }
                var counterpartyPartyId = document.Settlement == (byte)PurchaseSettlementTerms.Credit
                    ? document.SupplierPartyId
                    : (long?)null;
                var taxCommand = new PostTaxDocumentCommand(
                    command.CommandId,
                    TaxFlowDirection.Input,
                    SupplierInvoiceComposer.AdjustmentKind(kind),
                    (TaxPricingBasis)document.PricingBasis,
                    document.InvoiceDate,
                    command.PostingDate,
                    document.InvoiceDate,
                    originalInvoiceDate,
                    document.SettlementAccountId,
                    counterpartyPartyId,
                    document.SupplierInvoiceNumber,
                    "Supplier document " + document.SupplierInvoiceNumber,
                    lines
                        .Select(line => new TaxDocumentLineCommand(
                            line.LineNo,
                            line.AccountId,
                            line.TaxCodeId,
                            line.Amount,
                            line.Description))
                        .ToArray());

                var taxIssues = TaxDocumentService.Validate(taxCommand);
                if (taxIssues.Count > 0)
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.ValidationFailed,
                        null,
                        taxIssues);
                }

                lockedDocument = document;
                lockedLines = lines;
                return new TaxDocumentResult<PostTaxDocumentCommand>(
                    TaxDocumentOperationStatus.Success,
                    taxCommand,
                    []);
            },
            (context, journalEntryId, composition, token) => CompletePostingAsync(
                context,
                actor.CompanyId,
                lockedDocument ?? throw new InvalidOperationException("Supplier document was not locked before completing posting."),
                lockedLines ?? throw new InvalidOperationException("Supplier document lines were not loaded before completing posting."),
                expectedRowVersion,
                journalEntryId,
                composition.GrossAmount,
                token));

        var result = await _taxPosting.PostExtendedAsync(ToTaxActor(actor), extension, cancellationToken);
        return Map(result);
    }

    public async Task<SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        PurchasingActor actor,
        long documentId,
        ReverseSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = command.ExpectedRowVersion;
        var requestHash = FinancialCommandRequestHash.ForSupplierDocumentReversal(
            documentId,
            expectedRowVersion,
            command.PostingDate,
            command.Reason);
        var reversalCommand = new ReverseTaxDocumentCommand(command.CommandId, command.PostingDate, command.Reason);

        SupplierDocumentRecord? lockedDocument = null;
        SupplierDocumentLineRecord[]? lockedLines = null;

        var extension = new TaxDocumentReversalExtension(
            FinancialCommandTypes.ReverseSupplierDocument,
            ReversedEventType,
            FinancialCommandTargetTypes.SupplierDocument,
            documentId,
            requestHash,
            async (context, token) =>
            {
                var loaded = await LockAndLoadAsync(context, actor.CompanyId, documentId, token);
                if (loaded is null)
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.NotFound,
                        null,
                        [new TaxDocumentIssue(SupplierDocumentIssueCodes.ResourceNotFound, "The supplier document was not found.")]);
                }

                var (document, lines, _, _, _) = loaded.Value;
                if (document.JournalEntryId is not { } journalEntryId ||
                    document.Status != (byte)SupplierDocumentStatus.Posted)
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(SupplierDocumentIssueCodes.LifecycleConflict, "Only a posted supplier document can be reversed.")]);
                }

                if (!document.RowVersion.SequenceEqual(expectedRowVersion))
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            SupplierDocumentIssueCodes.LifecycleConflict,
                            "The supplier document is no longer the unchanged posted document that was requested for reversal.")]);
                }

                var lineIds = lines.Select(line => line.Id).ToArray();
                if (lineIds.Length > 0 &&
                    await context.FixedAssets
                        .AsNoTracking()
                        .AnyAsync(
                            asset =>
                                asset.CompanyId == actor.CompanyId &&
                                asset.Status != (byte)FixedAssetStatus.Reversed &&
                                asset.SupplierDocumentLineId.HasValue &&
                                lineIds.Contains(asset.SupplierDocumentLineId.Value),
                            token))
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            SupplierDocumentIssueCodes.LifecycleConflict,
                            "Cannot reverse a supplier document linked to an active capitalized fixed asset; reverse the fixed asset capitalization first.")]);
                }

                var reversalIssues = TaxDocumentService.ValidateReversal(journalEntryId, reversalCommand);
                if (reversalIssues.Count > 0)
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.ValidationFailed,
                        null,
                        reversalIssues);
                }

                lockedDocument = document;
                lockedLines = lines;
                return new TaxDocumentResult<long?>(
                    TaxDocumentOperationStatus.Success,
                    journalEntryId,
                    []);
            },
            (context, _, token) => CompleteReversalAsync(
                context,
                actor.CompanyId,
                lockedDocument ?? throw new InvalidOperationException("Supplier document was not locked before completing reversal."),
                lockedLines ?? throw new InvalidOperationException("Supplier document lines were not loaded before completing reversal."),
                expectedRowVersion,
                token));

        var result = await _taxPosting.ReverseExtendedAsync(
            ToTaxActor(actor),
            reversalCommand,
            extension,
            cancellationToken);
        return Map(result);
    }

    private static async Task<TaxDocumentIssue?> CompletePostingAsync(
        LedgerFlowDbContext context,
        long companyId,
        SupplierDocumentRecord document,
        IReadOnlyList<SupplierDocumentLineRecord> lines,
        byte[] expectedRowVersion,
        long journalEntryId,
        decimal postedGrossAmount,
        CancellationToken cancellationToken)
    {
        if (postedGrossAmount != document.GrossAmount)
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.AmountMismatch,
                "The posted gross amount differs from the draft; re-record the draft after tax configuration changes.");
        }

        var updated = await context.SupplierDocuments
            .Where(item => item.CompanyId == companyId &&
                item.Id == document.Id &&
                item.Status == (byte)SupplierDocumentStatus.Draft &&
                item.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.Status, (byte)SupplierDocumentStatus.Posted)
                    .SetProperty(item => item.JournalEntryId, (long?)journalEntryId),
                cancellationToken);
        if (updated != 1)
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.LifecycleConflict,
                "The supplier document is no longer the unchanged draft that was requested for posting.");
        }

        return await ApplyOrderQuantitiesAsync(context, companyId, document, lines, 1, cancellationToken);
    }

    private static async Task<TaxDocumentIssue?> CompleteReversalAsync(
        LedgerFlowDbContext context,
        long companyId,
        SupplierDocumentRecord document,
        IReadOnlyList<SupplierDocumentLineRecord> lines,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        if (document.Kind == (byte)SupplierDocumentKind.Invoice &&
            await context.SupplierDocuments.AnyAsync(
                item => item.CompanyId == companyId &&
                    item.OriginalSupplierDocumentId == document.Id &&
                    item.Status == (byte)SupplierDocumentStatus.Posted,
                cancellationToken))
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.AdjustmentsOutstanding,
                "Reverse the posted supplementary invoices and credit notes of this invoice first.");
        }

        if (await EfSupplierSettlementStore.HasActiveAllocationsForDocumentAsync(context, companyId, document.Id, cancellationToken))
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.AllocationsOutstanding,
                "Release the settlement allocations of this supplier document first.");
        }

        var updated = await context.SupplierDocuments
            .Where(item => item.CompanyId == companyId &&
                item.Id == document.Id &&
                item.Status == (byte)SupplierDocumentStatus.Posted &&
                item.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(item => item.Status, (byte)SupplierDocumentStatus.Reversed),
                cancellationToken);
        if (updated != 1)
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.LifecycleConflict,
                "The supplier document is no longer the unchanged posted document that was requested for reversal.");
        }

        return await ApplyOrderQuantitiesAsync(context, companyId, document, lines, -1, cancellationToken);
    }

    private static async Task<TaxDocumentIssue?> ApplyOrderQuantitiesAsync(
        LedgerFlowDbContext context,
        long companyId,
        SupplierDocumentRecord document,
        IReadOnlyList<SupplierDocumentLineRecord> lines,
        int direction,
        CancellationToken cancellationToken)
    {
        if (document.PurchaseOrderId is not { } orderId)
        {
            return null;
        }

        var matched = lines
            .Where(line => line.PurchaseOrderLineId.HasValue && line.Quantity.HasValue && line.UnitPrice.HasValue)
            .ToArray();
        if (matched.Length == 0)
        {
            return null;
        }

        var order = await context.PurchaseOrders
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[PurchaseOrder] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {orderId}
                 """)
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        if (order.Status == (byte)PurchaseOrderStatus.Closed ||
            order.Status == (byte)PurchaseOrderStatus.Cancelled)
        {
            return new TaxDocumentIssue(
                SupplierDocumentIssueCodes.LifecycleConflict,
                "Cannot update invoiced quantities on a closed or cancelled purchase order.");
        }

        var tolerance = new PurchaseMatchTolerance(
            order.OverReceiptPercent,
            order.UnderReceiptPercent,
            order.PriceVariancePercent);
        var kind = (SupplierDocumentKind)document.Kind;

        foreach (var line in matched)
        {
            var orderLineId = line.PurchaseOrderLineId.GetValueOrDefault();
            var quantity = line.Quantity.GetValueOrDefault();
            var orderLine = await context.PurchaseOrderLines
                .AsNoTracking()
                .SingleAsync(item => item.CompanyId == companyId && item.Id == orderLineId, cancellationToken);
            var delta = SupplierDocumentLifecycle.InvoicedQuantityDelta(kind, quantity) * direction;
            var observed = orderLine.InvoicedQuantity;
            var after = observed + delta;

            if (after < 0m)
            {
                return new TaxDocumentIssue(
                    SupplierDocumentIssueCodes.MatchFailed,
                    "The invoiced quantity of the order line cannot become negative.",
                    line.LineNo);
            }

            if (delta > 0m)
            {
                var match = PurchaseMatching.EvaluateInvoiceLine(
                    new InvoiceLineMatchRequest(
                        (PurchaseMatchingMode)order.MatchingMode,
                        orderLine.Quantity,
                        orderLine.ReceivedQuantity,
                        observed,
                        delta,
                        orderLine.UnitPrice,
                        line.UnitPrice.GetValueOrDefault()),
                    tolerance);
                if (!match.IsMatched)
                {
                    return new TaxDocumentIssue(SupplierDocumentIssueCodes.MatchFailed, match.Errors[0], line.LineNo);
                }
            }

            var changed = await context.PurchaseOrderLines
                .Where(item => item.CompanyId == companyId &&
                    item.Id == orderLineId &&
                    item.InvoicedQuantity == observed)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(item => item.InvoicedQuantity, after),
                    cancellationToken);
            if (changed != 1)
            {
                return new TaxDocumentIssue(
                    SupplierDocumentIssueCodes.ConcurrencyConflict,
                    "The order line changed concurrently; retry the command.",
                    line.LineNo);
            }
        }

        return null;
    }

    private static List<SupplierDocumentIssue> EvaluateOrderLines(
        SupplierDocumentKind kind,
        IReadOnlyList<SupplierDocumentLineCommand> lines,
        PurchaseOrderRecord? order,
        Dictionary<long, PurchaseOrderLineRecord> orderLines,
        byte currencyScale)
    {
        var issues = new List<SupplierDocumentIssue>();

        foreach (var line in lines)
        {
            if (line.PurchaseOrderLineId is not { } orderLineId)
            {
                continue;
            }

            if (order is null || !orderLines.TryGetValue(orderLineId, out var orderLine))
            {
                issues.Add(new SupplierDocumentIssue(
                    SupplierDocumentIssueCodes.PurchaseOrderInvalid,
                    "The order line does not belong to the referenced purchase order.",
                    line.LineNo));
                continue;
            }

            var quantity = line.Quantity.GetValueOrDefault();
            var unitPrice = line.UnitPrice.GetValueOrDefault();
            if (PurchaseOrderRules.LineAmount(quantity, unitPrice, currencyScale) != line.Amount)
            {
                issues.Add(new SupplierDocumentIssue(
                    SupplierDocumentIssueCodes.AmountMismatch,
                    "An order-matched line amount must equal quantity times unit price at the currency scale.",
                    line.LineNo));
                continue;
            }

            if (kind == SupplierDocumentKind.CreditNote)
            {
                if (quantity > orderLine.InvoicedQuantity)
                {
                    issues.Add(new SupplierDocumentIssue(
                        SupplierDocumentIssueCodes.MatchFailed,
                        "A credit note cannot credit more than the quantity already invoiced on the order line.",
                        line.LineNo));
                }

                continue;
            }

            var match = PurchaseMatching.EvaluateInvoiceLine(
                new InvoiceLineMatchRequest(
                    (PurchaseMatchingMode)order.MatchingMode,
                    orderLine.Quantity,
                    orderLine.ReceivedQuantity,
                    orderLine.InvoicedQuantity,
                    quantity,
                    orderLine.UnitPrice,
                    unitPrice),
                new PurchaseMatchTolerance(order.OverReceiptPercent, order.UnderReceiptPercent, order.PriceVariancePercent));
            issues.AddRange(match.Errors.Select(error => new SupplierDocumentIssue(
                SupplierDocumentIssueCodes.MatchFailed,
                error,
                line.LineNo)));
        }

        return issues;
    }

    private static async Task<(SupplierDocumentRecord Document, SupplierDocumentLineRecord[] Lines, DateOnly? OriginalInvoiceDate, byte? OriginalStatus, decimal? OriginalGrossAmount)?> LockAndLoadAsync(
        LedgerFlowDbContext context,
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        var document = await context.SupplierDocuments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[SupplierDocument] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {documentId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        var lines = await context.SupplierDocumentLines
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.SupplierDocumentId == documentId)
            .OrderBy(item => item.LineNo)
            .ToArrayAsync(cancellationToken);

        DateOnly? originalInvoiceDate = null;
        byte? originalStatus = null;
        decimal? originalGrossAmount = null;
        if (document.OriginalSupplierDocumentId is { } originalId)
        {
            var original = await context.SupplierDocuments
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[SupplierDocument] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {companyId}
                       AND [Id] = {originalId}
                     """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (original is not null)
            {
                originalInvoiceDate = original.InvoiceDate;
                originalStatus = original.Status;
                originalGrossAmount = original.GrossAmount;
            }
        }

        return (document, lines, originalInvoiceDate, originalStatus, originalGrossAmount);
    }

    private static SupplierDocumentResult<T> Map<T>(TaxDocumentResult<T> result) =>
        new(
            result.Status switch
            {
                TaxDocumentOperationStatus.Success => SupplierDocumentOperationStatus.Success,
                TaxDocumentOperationStatus.NotFound => SupplierDocumentOperationStatus.NotFound,
                TaxDocumentOperationStatus.ValidationFailed => SupplierDocumentOperationStatus.ValidationFailed,
                TaxDocumentOperationStatus.PeriodLocked => SupplierDocumentOperationStatus.PeriodLocked,
                TaxDocumentOperationStatus.CommandConflict => SupplierDocumentOperationStatus.CommandConflict,
                TaxDocumentOperationStatus.LifecycleConflict => SupplierDocumentOperationStatus.LifecycleConflict,
                _ => throw new InvalidOperationException("Unknown tax document posting status.")
            },
            result.Value,
            result.Issues
                .Select(issue => new SupplierDocumentIssue(issue.Code, issue.Message, issue.LineNo))
                .ToArray());

    private static SupplierDocumentResult<SupplierDocumentSnapshot> DuplicateFailure(DuplicateSupplierInvoiceDecision decision) =>
        Failure<SupplierDocumentSnapshot>(
            SupplierDocumentOperationStatus.Duplicate,
            decision == DuplicateSupplierInvoiceDecision.ExactReplay
                ? SupplierDocumentIssueCodes.ExactReplay
                : SupplierDocumentIssueCodes.DuplicateSupplierInvoice,
            decision == DuplicateSupplierInvoiceDecision.ExactReplay
                ? "This supplier invoice has already been recorded."
                : "The supplier has already issued a document with this invoice number.");

    private static SupplierDocumentResult<T> Failure<T>(
        SupplierDocumentOperationStatus status,
        string code,
        string message) =>
        new(status, default, [new SupplierDocumentIssue(code, message)]);

    private static TaxDocumentActor ToTaxActor(PurchasingActor actor) =>
        new(actor.CompanyId, actor.UserId, actor.CorrelationId, actor.OccurredAtUtc);

    private static SupplierDocumentSnapshot ToSnapshot(SupplierDocumentRecord record) =>
        new(
            record.Id,
            record.SupplierPartyId,
            (SupplierDocumentKind)record.Kind,
            (PurchaseSettlementTerms)record.Settlement,
            record.SupplierInvoiceNumber,
            record.NormalizedNumber,
            record.Fingerprint,
            record.InvoiceDate,
            record.DueDate,
            record.OriginalSupplierDocumentId,
            record.PurchaseOrderId,
            record.SettlementAccountId,
            record.CurrencyCode,
            record.GrossAmount,
            (SupplierDocumentStatus)record.Status,
            record.JournalEntryId,
            record.RowVersion);

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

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
