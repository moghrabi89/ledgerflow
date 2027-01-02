using System.Data;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Taxes;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Sales;

public sealed class EfCustomerDocumentStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : ICustomerDocumentStore
{
    public const string PostedEventType = "CUSTOMER_DOCUMENT_POSTED";
    public const string ReversedEventType = "CUSTOMER_DOCUMENT_REVERSED";

    private readonly string? _connectionString = connectionString;
    private readonly EfTaxDocumentStore _taxPosting = new(connectionString, faultInjector);

    public async Task<CustomerDocumentSnapshot?> GetByIdAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var record = await context.CustomerDocuments
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == documentId, cancellationToken);
        return record is null ? null : ToSnapshot(record);
    }

    public async Task<IReadOnlyList<CustomerDocumentSnapshot>> ListAsync(
        long companyId,
        long? customerPartyId,
        CustomerDocumentStatus? status,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var query = context.CustomerDocuments
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (customerPartyId.HasValue)
        {
            query = query.Where(item => item.CustomerPartyId == customerPartyId.Value);
        }

        if (status.HasValue)
        {
            var statusByte = (byte)status.Value;
            query = query.Where(item => item.Status == statusByte);
        }

        var records = await query
            .OrderByDescending(item => item.DocumentDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .ToArrayAsync(cancellationToken);
        return records.Select(ToSnapshot).ToArray();
    }

    public async Task<CustomerDocumentResult<CustomerDocumentSnapshot>> CreateDraftAsync(
        SalesActor actor,
        CreateCustomerDocumentCommand command,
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
            return Failure<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.NotFound,
                CustomerDocumentIssueCodes.ResourceNotFound,
                "The authenticated company was not found.");
        }

        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Code == company.BaseCurrencyCode,
                cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return Failure<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                CustomerDocumentIssueCodes.ConfigurationInvalid,
                "The company base currency must exist and be active before customer documents can be recorded.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == actor.CompanyId && item.Id == command.CustomerPartyId,
                cancellationToken);
        if (party is null ||
            !party.IsActive ||
            party.IsPendingApproval ||
            !CustomerSalesProfileRules.IsCustomerRole((PartyType)party.PartyType))
        {
            return Failure<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                CustomerDocumentIssueCodes.CustomerInvalid,
                "The customer must be an active, approved Customer or Both Party of the authenticated company.");
        }

        var netDays = 0;
        if (command.Settlement == CustomerDocumentSettlement.Credit)
        {
            var profile = await context.CustomerSalesProfiles
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id && item.IsActive,
                    cancellationToken);
            if (profile is null)
            {
                return Failure<CustomerDocumentSnapshot>(
                    CustomerDocumentOperationStatus.ValidationFailed,
                    CustomerDocumentIssueCodes.SalesTermsRequired,
                    "A credit sale requires an active sales profile with payment terms for the customer.");
            }

            netDays = profile.PaymentTermsNetDays;
        }

        DateOnly? originalInvoiceDate = null;
        CustomerDocument? originalDocument = null;
        if (command.OriginalCustomerDocumentId is { } originalId)
        {
            var original = await context.CustomerDocuments
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.CompanyId == actor.CompanyId && item.Id == originalId,
                    cancellationToken);
            if (original is null ||
                original.CustomerPartyId != party.Id ||
                original.Kind != (byte)CustomerDocumentKind.Invoice ||
                original.Status != (byte)CustomerDocumentStatus.Posted ||
                original.DocumentDate > command.DocumentDate ||
                original.SalesOrderId != command.SalesOrderId)
            {
                return Failure<CustomerDocumentSnapshot>(
                    CustomerDocumentOperationStatus.ValidationFailed,
                    CustomerDocumentIssueCodes.OriginalDocumentInvalid,
                    "An adjustment must reference a posted invoice of the same customer and sales order, dated on or before it.");
            }

            originalInvoiceDate = original.DocumentDate;
            originalDocument = original;
        }

        SalesOrder? order = null;
        var orderLines = new Dictionary<long, SalesOrderLine>();
        if (command.SalesOrderId is { } orderId)
        {
            order = await context.SalesOrders
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == orderId, cancellationToken);
            var orderStatus = order is not null ? (SalesOrderStatus)order.Status : (SalesOrderStatus)0;
            var orderStatusAllowed = command.Kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn
                ? orderStatus is SalesOrderStatus.Issued or SalesOrderStatus.PartiallyInvoiced or SalesOrderStatus.Invoiced
                : SalesDocumentLifecycle.AcceptsInvoices(orderStatus);
            if (order is null ||
                order.CustomerPartyId != party.Id ||
                !string.Equals(order.CurrencyCode, currency.Code, StringComparison.Ordinal) ||
                !orderStatusAllowed)
            {
                return Failure<CustomerDocumentSnapshot>(
                    CustomerDocumentOperationStatus.ValidationFailed,
                    CustomerDocumentIssueCodes.SalesOrderInvalid,
                    "The sales order must be an issued or invoiced order of the same customer in the base currency.");
            }

            orderLines = await context.SalesOrderLines
                .AsNoTracking()
                .Where(item => item.CompanyId == actor.CompanyId && item.SalesOrderId == order.Id)
                .ToDictionaryAsync(item => item.Id, cancellationToken);
        }

        var orderIssues = EvaluateOrderLines(command.Kind, command.Lines, order, orderLines, currency.Scale);
        if (orderIssues.Count > 0)
        {
            return new CustomerDocumentResult<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                null,
                orderIssues);
        }

        var accountIds = command.Lines
            .Select(line => line.RevenueAccountId)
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
            return Failure<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                CustomerDocumentIssueCodes.ConfigurationInvalid,
                "Every account of the customer document must be an active posting account of the authenticated company.");
        }

        var taxCodeIds = command.Lines.Select(line => line.TaxCodeId).Distinct().ToArray();
        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        if (taxCodeIds.Any(id => !taxCodes.TryGetValue(id, out var code) ||
                !code.IsActive ||
                code.Direction != (byte)TaxFlowDirection.Output))
        {
            return Failure<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                CustomerDocumentIssueCodes.ConfigurationInvalid,
                "Every customer document line must reference an active output tax code of the authenticated company.");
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

        var evaluation = CustomerInvoiceComposer.Compose(new CustomerInvoiceDefinition(
            actor.CompanyId,
            party.Id,
            (PartyType)party.PartyType,
            command.Kind,
            command.Settlement,
            command.DocumentNumber,
            command.DocumentDate,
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
                        line.RevenueAccountId,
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
            return new CustomerDocumentResult<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                null,
                evaluation.Errors
                    .Select(error => new CustomerDocumentIssue(CustomerDocumentIssueCodes.ValidationFailed, error))
                    .ToArray());
        }

        var composition = evaluation.Composition!;
        if (originalDocument is not null &&
            command.Kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn)
        {
            var existingCreditsGross = await context.CustomerDocuments
                .AsNoTracking()
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.OriginalCustomerDocumentId == originalDocument.Id &&
                    (item.Kind == (byte)CustomerDocumentKind.CreditNote || item.Kind == (byte)CustomerDocumentKind.SalesReturn) &&
                    item.Status == (byte)CustomerDocumentStatus.Posted)
                .SumAsync(item => (decimal?)item.GrossAmount, cancellationToken) ?? 0m;
            if (existingCreditsGross + composition.Posting.GrossAmount > originalDocument.GrossAmount)
            {
                return Failure<CustomerDocumentSnapshot>(
                    CustomerDocumentOperationStatus.ValidationFailed,
                    CustomerDocumentIssueCodes.AmountMismatch,
                    "Credit note gross amount exceeds the remaining uncredited balance of the original invoice.");
            }
        }

        var identity = composition.Identity;
        var existing = await context.CustomerDocuments
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId &&
                item.Status != (byte)CustomerDocumentStatus.Reversed &&
                ((item.CustomerPartyId == party.Id && item.NormalizedNumber == identity.NormalizedNumber) ||
                 item.Fingerprint == identity.Fingerprint))
            .Select(item => new { item.CustomerPartyId, item.Kind, item.NormalizedNumber, item.Fingerprint })
            .ToArrayAsync(cancellationToken);
        var duplicate = CustomerDocumentIdentityRules.Evaluate(
            identity,
            existing.Select(item => new CustomerDocumentIdentity(
                item.CustomerPartyId,
                (CustomerDocumentKind)item.Kind,
                item.NormalizedNumber,
                item.Fingerprint)));
        if (duplicate != DuplicateCustomerDocumentDecision.NotDuplicate)
        {
            return DuplicateFailure(duplicate);
        }

        if (existing.Any(item => item.CustomerPartyId == party.Id &&
                string.Equals(item.NormalizedNumber, identity.NormalizedNumber, StringComparison.Ordinal)))
        {
            return DuplicateFailure(DuplicateCustomerDocumentDecision.SameCustomerKindAndNumber);
        }

        var record = new CustomerDocument
        {
            CompanyId = actor.CompanyId,
            CustomerPartyId = party.Id,
            Kind = (byte)command.Kind,
            Settlement = (byte)command.Settlement,
            DocumentNumber = command.DocumentNumber.Trim(),
            NormalizedNumber = identity.NormalizedNumber,
            Fingerprint = identity.Fingerprint,
            DocumentDate = command.DocumentDate,
            DueDate = composition.DueDate,
            OriginalCustomerDocumentId = command.OriginalCustomerDocumentId,
            SalesOrderId = command.SalesOrderId,
            SettlementAccountId = command.SettlementAccountId,
            CurrencyCode = currency.Code,
            PricingBasis = (byte)command.PricingBasis,
            GrossAmount = composition.Posting.GrossAmount,
            Status = (byte)CustomerDocumentStatus.Draft,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        try
        {
            context.CustomerDocuments.Add(record);
            await context.SaveChangesAsync(cancellationToken);

            context.CustomerDocumentLines.AddRange(command.Lines.Select(line => new CustomerDocumentLine
            {
                CompanyId = actor.CompanyId,
                CustomerDocumentId = record.Id,
                LineNo = line.LineNo,
                SalesOrderLineId = line.SalesOrderLineId,
                RevenueAccountId = line.RevenueAccountId,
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
            return DuplicateFailure(DuplicateCustomerDocumentDecision.SameCustomerKindAndNumber);
        }

        return new CustomerDocumentResult<CustomerDocumentSnapshot>(
            CustomerDocumentOperationStatus.Success,
            ToSnapshot(record),
            []);
    }

    public async Task<CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        SalesActor actor,
        long documentId,
        PostCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = command.ExpectedRowVersion;
        var requestHash = FinancialCommandRequestHash.ForCustomerDocumentPost(
            documentId,
            command.PostingDate,
            expectedRowVersion);

        CustomerDocument? lockedDocument = null;
        CustomerDocumentLine[]? lockedLines = null;

        var extension = new TaxDocumentPostingExtension(
            command.CommandId,
            FinancialCommandTypes.PostCustomerDocument,
            PostedEventType,
            FinancialCommandTargetTypes.CustomerDocument,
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
                        [new TaxDocumentIssue(CustomerDocumentIssueCodes.ResourceNotFound, "The customer document was not found.")]);
                }

                var (document, lines, originalInvoiceDate, originalStatus, originalGrossAmount) = loaded.Value;
                if (document.Status != (byte)CustomerDocumentStatus.Draft ||
                    !document.RowVersion.SequenceEqual(expectedRowVersion))
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            CustomerDocumentIssueCodes.LifecycleConflict,
                            "The customer document is no longer the unchanged draft that was requested for posting.")]);
                }

                if (document.OriginalCustomerDocumentId.HasValue &&
                    originalStatus != (byte)CustomerDocumentStatus.Posted)
                {
                    return new TaxDocumentResult<PostTaxDocumentCommand>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            CustomerDocumentIssueCodes.LifecycleConflict,
                            "The referenced original customer document must remain posted before posting an adjustment.")]);
                }

                var kind = (CustomerDocumentKind)document.Kind;
                if (document.OriginalCustomerDocumentId is { } originalId &&
                    originalGrossAmount is { } origGross &&
                    kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn)
                {
                    var existingCreditsGross = await context.CustomerDocuments
                        .AsNoTracking()
                        .Where(item => item.CompanyId == actor.CompanyId &&
                            item.OriginalCustomerDocumentId == originalId &&
                            (item.Kind == (byte)CustomerDocumentKind.CreditNote || item.Kind == (byte)CustomerDocumentKind.SalesReturn) &&
                            item.Status == (byte)CustomerDocumentStatus.Posted)
                        .SumAsync(item => (decimal?)item.GrossAmount, token) ?? 0m;
                    if (existingCreditsGross + document.GrossAmount > origGross)
                    {
                        return new TaxDocumentResult<PostTaxDocumentCommand>(
                            TaxDocumentOperationStatus.LifecycleConflict,
                            null,
                            [new TaxDocumentIssue(
                                CustomerDocumentIssueCodes.AmountMismatch,
                                "Credit note gross amount exceeds the remaining uncredited balance of the original invoice.")]);
                    }
                }
                if (document.Settlement == (byte)CustomerDocumentSettlement.Credit)
                {
                    var creditIssue = await EvaluateCreditLimitAsync(context, actor.CompanyId, document, kind, token);
                    if (creditIssue is not null)
                    {
                        var status = string.Equals(creditIssue.Code, CustomerDocumentIssueCodes.CreditLimitExceeded, StringComparison.Ordinal)
                            ? TaxDocumentOperationStatus.LifecycleConflict
                            : TaxDocumentOperationStatus.ValidationFailed;
                        return new TaxDocumentResult<PostTaxDocumentCommand>(status, null, [creditIssue]);
                    }
                }

                var counterpartyPartyId = document.Settlement == (byte)CustomerDocumentSettlement.Credit
                    ? document.CustomerPartyId
                    : (long?)null;
                var taxCommand = new PostTaxDocumentCommand(
                    command.CommandId,
                    TaxFlowDirection.Output,
                    CustomerInvoiceComposer.AdjustmentKind(kind),
                    (TaxPricingBasis)document.PricingBasis,
                    document.DocumentDate,
                    command.PostingDate,
                    document.DocumentDate,
                    originalInvoiceDate,
                    document.SettlementAccountId,
                    counterpartyPartyId,
                    document.DocumentNumber,
                    "Customer document " + document.DocumentNumber,
                    lines
                        .Select(line => new TaxDocumentLineCommand(
                            line.LineNo,
                            line.RevenueAccountId,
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
                actor,
                lockedDocument ?? throw new InvalidOperationException("Customer document was not locked before completing posting."),
                lockedLines ?? throw new InvalidOperationException("Customer document lines were not loaded before completing posting."),
                expectedRowVersion,
                journalEntryId,
                composition.GrossAmount,
                token));

        var result = await _taxPosting.PostExtendedAsync(ToTaxActor(actor), extension, cancellationToken);
        return Map(result);
    }

    public async Task<CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        SalesActor actor,
        long documentId,
        ReverseCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var expectedRowVersion = command.ExpectedRowVersion;
        var requestHash = FinancialCommandRequestHash.ForCustomerDocumentReversal(
            documentId,
            expectedRowVersion,
            command.PostingDate,
            command.Reason);
        var reversalCommand = new ReverseTaxDocumentCommand(command.CommandId, command.PostingDate, command.Reason);

        CustomerDocument? lockedDocument = null;
        CustomerDocumentLine[]? lockedLines = null;

        var extension = new TaxDocumentReversalExtension(
            FinancialCommandTypes.ReverseCustomerDocument,
            ReversedEventType,
            FinancialCommandTargetTypes.CustomerDocument,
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
                        [new TaxDocumentIssue(CustomerDocumentIssueCodes.ResourceNotFound, "The customer document was not found.")]);
                }

                var (document, lines, _, _, _) = loaded.Value;
                if (document.JournalEntryId is not { } journalEntryId ||
                    document.Status != (byte)CustomerDocumentStatus.Posted)
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(CustomerDocumentIssueCodes.LifecycleConflict, "Only a posted customer document can be reversed.")]);
                }

                if (!document.RowVersion.SequenceEqual(expectedRowVersion))
                {
                    return new TaxDocumentResult<long?>(
                        TaxDocumentOperationStatus.LifecycleConflict,
                        null,
                        [new TaxDocumentIssue(
                            CustomerDocumentIssueCodes.LifecycleConflict,
                            "The customer document is no longer the unchanged posted document that was requested for reversal.")]);
                }

                if (await context.EInvoiceSubmissions.AnyAsync(
                        s => s.CompanyId == document.CompanyId &&
                            s.CustomerDocumentId == document.Id &&
                            s.Status == (int)EInvoiceSubmissionStatus.Accepted,
                        token))
                {
                    throw new EInvoicingDomainException(
                        "EINV_ACCEPTED_REVERSAL_BLOCKED",
                        "Cannot reverse a customer invoice that has been accepted by JoFotara. Issue a governed Credit Note (381) instead.");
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
            (context, reversalJournalEntryId, token) => CompleteReversalAsync(
                context,
                actor,
                lockedDocument ?? throw new InvalidOperationException("Customer document was not locked before completing reversal."),
                lockedLines ?? throw new InvalidOperationException("Customer document lines were not loaded before completing reversal."),
                expectedRowVersion,
                reversalJournalEntryId,
                token));

        var result = await _taxPosting.ReverseExtendedAsync(
            ToTaxActor(actor),
            reversalCommand,
            extension,
            cancellationToken);
        return Map(result);
    }

    private static async Task<TaxDocumentIssue?> EvaluateCreditLimitAsync(
        LedgerFlowDbContext context,
        long companyId,
        CustomerDocument document,
        CustomerDocumentKind kind,
        CancellationToken cancellationToken)
    {
        var profile = await context.CustomerSalesProfiles
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CustomerSalesProfile] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [PartyId] = {document.CustomerPartyId}
                   AND [IsActive] = 1
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.SalesTermsRequired,
                "A credit sale requires an active sales profile with payment terms for the customer.");
        }

        if (!CustomerSettlementRules.IsSettlementTarget(kind) || profile.CreditLimit is null)
        {
            return null;
        }

        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.CompanyId == companyId && item.Code == document.CurrencyCode,
                cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.ConfigurationInvalid,
                "The customer document currency must exist and be active.");
        }

        var postedCreditDocuments = await context.CustomerDocuments
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId &&
                item.CustomerPartyId == document.CustomerPartyId &&
                item.Settlement == (byte)CustomerDocumentSettlement.Credit &&
                item.Status == (byte)CustomerDocumentStatus.Posted)
            .Select(item => new { item.Kind, item.GrossAmount })
            .ToArrayAsync(cancellationToken);

        var debitTotal = postedCreditDocuments
            .Where(item => CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)item.Kind))
            .Sum(item => item.GrossAmount);
        var creditNoteTotal = postedCreditDocuments
            .Where(item => !CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)item.Kind))
            .Sum(item => item.GrossAmount);

        var activeReceiptAllocations = await context.CustomerSettlementAllocations
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId &&
                item.CustomerPartyId == document.CustomerPartyId &&
                item.Status == (byte)CustomerAllocationStatus.Active &&
                (item.SourceKind == (byte)CustomerSettlementSourceKind.ReceiptVoucher ||
                 item.SourceKind == (byte)CustomerSettlementSourceKind.CustomerAdvance))
            .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;

        var currentExposure = debitTotal - creditNoteTotal - activeReceiptAllocations;
        var evaluation = CustomerSalesProfileRules.EvaluateCreditLimit(
            currentExposure,
            document.GrossAmount,
            profile.CreditLimit,
            (CustomerCreditPolicy)profile.CreditPolicy,
            currency.Scale);

        if (evaluation.IsBlocked)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.CreditLimitExceeded,
                $"Posting this credit document would raise customer AR exposure to {evaluation.ProjectedExposure} and exceed the credit limit of {evaluation.CreditLimit}.");
        }

        return null;
    }

    private static async Task<TaxDocumentIssue?> CompletePostingAsync(
        LedgerFlowDbContext context,
        SalesActor actor,
        CustomerDocument document,
        CustomerDocumentLine[] lines,
        byte[] expectedRowVersion,
        long journalEntryId,
        decimal postedGrossAmount,
        CancellationToken cancellationToken)
    {
        if (postedGrossAmount != document.GrossAmount)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.AmountMismatch,
                "The posted gross amount differs from the draft; re-record the draft after tax configuration changes.");
        }

        var updated = await context.CustomerDocuments
            .Where(item => item.CompanyId == actor.CompanyId &&
                item.Id == document.Id &&
                item.Status == (byte)CustomerDocumentStatus.Draft &&
                item.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.Status, (byte)CustomerDocumentStatus.Posted)
                    .SetProperty(item => item.JournalEntryId, (long?)journalEntryId)
                    .SetProperty(item => item.UpdatedByUserId, (long?)actor.UserId)
                    .SetProperty(item => item.UpdatedAtUtc, (DateTime?)actor.OccurredAtUtc),
                cancellationToken);
        if (updated != 1)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.LifecycleConflict,
                "The customer document is no longer the unchanged draft that was requested for posting.");
        }

        return await ApplyOrderQuantitiesAsync(context, actor, document, lines, 1, cancellationToken);
    }

    private static async Task<TaxDocumentIssue?> CompleteReversalAsync(
        LedgerFlowDbContext context,
        SalesActor actor,
        CustomerDocument document,
        CustomerDocumentLine[] lines,
        byte[] expectedRowVersion,
        long reversalJournalEntryId,
        CancellationToken cancellationToken)
    {
        if (document.Kind == (byte)CustomerDocumentKind.Invoice &&
            await context.CustomerDocuments.AnyAsync(
                item => item.CompanyId == actor.CompanyId &&
                    item.OriginalCustomerDocumentId == document.Id &&
                    item.Status == (byte)CustomerDocumentStatus.Posted,
                cancellationToken))
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.AdjustmentsOutstanding,
                "Reverse the posted adjustments (supplementary invoices, debit notes, credit notes or sales returns) of this invoice first.");
        }

        if (await context.CustomerSettlementAllocations.AnyAsync(
                item => item.CompanyId == actor.CompanyId &&
                    item.Status == (byte)CustomerAllocationStatus.Active &&
                    (item.TargetCustomerDocumentId == document.Id || item.SourceCustomerDocumentId == document.Id),
                cancellationToken))
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.AllocationsOutstanding,
                "Release the settlement allocations of this customer document first.");
        }

        var updated = await context.CustomerDocuments
            .Where(item => item.CompanyId == actor.CompanyId &&
                item.Id == document.Id &&
                item.Status == (byte)CustomerDocumentStatus.Posted &&
                item.RowVersion == expectedRowVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.Status, (byte)CustomerDocumentStatus.Reversed)
                    .SetProperty(item => item.ReversalJournalEntryId, (long?)reversalJournalEntryId)
                    .SetProperty(item => item.UpdatedByUserId, (long?)actor.UserId)
                    .SetProperty(item => item.UpdatedAtUtc, (DateTime?)actor.OccurredAtUtc),
                cancellationToken);
        if (updated != 1)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.LifecycleConflict,
                "The customer document is no longer the unchanged posted document that was requested for reversal.");
        }

        return await ApplyOrderQuantitiesAsync(context, actor, document, lines, -1, cancellationToken);
    }

    private static async Task<TaxDocumentIssue?> ApplyOrderQuantitiesAsync(
        LedgerFlowDbContext context,
        SalesActor actor,
        CustomerDocument document,
        CustomerDocumentLine[] lines,
        int direction,
        CancellationToken cancellationToken)
    {
        if (document.SalesOrderId is not { } orderId)
        {
            return null;
        }

        var matched = lines
            .Where(line => line.SalesOrderLineId.HasValue && line.Quantity.HasValue && line.UnitPrice.HasValue)
            .ToArray();
        if (matched.Length == 0)
        {
            return null;
        }

        var order = await context.SalesOrders
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[SalesOrder] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {orderId}
                 """)
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        if (order.Status == (byte)SalesOrderStatus.Closed ||
            order.Status == (byte)SalesOrderStatus.Cancelled)
        {
            return new TaxDocumentIssue(
                CustomerDocumentIssueCodes.LifecycleConflict,
                "Cannot update invoiced quantities on a closed or cancelled sales order.");
        }

        var kind = (CustomerDocumentKind)document.Kind;
        foreach (var line in matched)
        {
            var orderLineId = line.SalesOrderLineId.GetValueOrDefault();
            var quantity = line.Quantity.GetValueOrDefault();
            var orderLine = await context.SalesOrderLines
                .AsNoTracking()
                .SingleAsync(item => item.CompanyId == actor.CompanyId && item.Id == orderLineId, cancellationToken);
            var delta = CustomerDocumentLifecycle.InvoicedQuantityDelta(kind, quantity) * direction;
            var observed = orderLine.InvoicedQuantity;
            var after = observed + delta;

            if (after < 0m)
            {
                return new TaxDocumentIssue(
                    CustomerDocumentIssueCodes.QuantityExceeded,
                    "The invoiced quantity of the sales order line cannot become negative.",
                    line.LineNo);
            }

            if (after > orderLine.Quantity)
            {
                return new TaxDocumentIssue(
                    CustomerDocumentIssueCodes.QuantityExceeded,
                    "The invoiced quantity of the sales order line cannot exceed the ordered quantity.",
                    line.LineNo);
            }

            var changed = await context.SalesOrderLines
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.Id == orderLineId &&
                    item.InvoicedQuantity == observed)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(item => item.InvoicedQuantity, after),
                    cancellationToken);
            if (changed != 1)
            {
                return new TaxDocumentIssue(
                    CustomerDocumentIssueCodes.ConcurrencyConflict,
                    "The sales order line changed concurrently; retry the command.",
                    line.LineNo);
            }
        }

        var orderLinesProgress = await context.SalesOrderLines
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && item.SalesOrderId == orderId)
            .Select(item => new SalesOrderLineProgress(item.Quantity, item.InvoicedQuantity))
            .ToArrayAsync(cancellationToken);

        var derivedStatus = SalesDocumentLifecycle.StatusAfterInvoicing(orderLinesProgress);
        await context.SalesOrders
            .Where(item => item.CompanyId == actor.CompanyId &&
                item.Id == orderId &&
                item.Status != (byte)SalesOrderStatus.Closed &&
                item.Status != (byte)SalesOrderStatus.Cancelled)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.Status, (byte)derivedStatus)
                    .SetProperty(item => item.UpdatedByUserId, (long?)actor.UserId)
                    .SetProperty(item => item.UpdatedAtUtc, (DateTime?)actor.OccurredAtUtc),
                cancellationToken);

        return null;
    }

    private static List<CustomerDocumentIssue> EvaluateOrderLines(
        CustomerDocumentKind kind,
        IReadOnlyList<CustomerDocumentLineCommand> lines,
        SalesOrder? order,
        Dictionary<long, SalesOrderLine> orderLines,
        byte currencyScale)
    {
        var issues = new List<CustomerDocumentIssue>();

        foreach (var line in lines)
        {
            if (line.SalesOrderLineId is not { } orderLineId)
            {
                continue;
            }

            if (order is null || !orderLines.TryGetValue(orderLineId, out var orderLine))
            {
                issues.Add(new CustomerDocumentIssue(
                    CustomerDocumentIssueCodes.SalesOrderInvalid,
                    "The order line does not belong to the referenced sales order.",
                    line.LineNo));
                continue;
            }

            var quantity = line.Quantity.GetValueOrDefault();
            var unitPrice = line.UnitPrice.GetValueOrDefault();
            if (SalesOrderRules.LineAmount(quantity, unitPrice, currencyScale) != line.Amount)
            {
                issues.Add(new CustomerDocumentIssue(
                    CustomerDocumentIssueCodes.AmountMismatch,
                    "An order-linked line amount must equal quantity times unit price at the currency scale.",
                    line.LineNo));
                continue;
            }

            if (kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn)
            {
                if (quantity > orderLine.InvoicedQuantity)
                {
                    issues.Add(new CustomerDocumentIssue(
                        CustomerDocumentIssueCodes.QuantityExceeded,
                        "A credit note or sales return cannot credit more than the quantity already invoiced on the sales order line.",
                        line.LineNo));
                }

                continue;
            }

            if (orderLine.InvoicedQuantity + quantity > orderLine.Quantity)
            {
                issues.Add(new CustomerDocumentIssue(
                    CustomerDocumentIssueCodes.QuantityExceeded,
                    "The invoiced quantity exceeds the remaining uninvoiced quantity on the sales order line.",
                    line.LineNo));
            }
        }

        return issues;
    }

    private static async Task<(CustomerDocument Document, CustomerDocumentLine[] Lines, DateOnly? OriginalInvoiceDate, byte? OriginalStatus, decimal? OriginalGrossAmount)?> LockAndLoadAsync(
        LedgerFlowDbContext context,
        long companyId,
        long documentId,
        CancellationToken cancellationToken)
    {
        var document = await context.CustomerDocuments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CustomerDocument] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {documentId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        var lines = await context.CustomerDocumentLines
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.CustomerDocumentId == documentId)
            .OrderBy(item => item.LineNo)
            .ToArrayAsync(cancellationToken);

        DateOnly? originalInvoiceDate = null;
        byte? originalStatus = null;
        decimal? originalGrossAmount = null;
        if (document.OriginalCustomerDocumentId is { } originalId)
        {
            var original = await context.CustomerDocuments
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[CustomerDocument] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {companyId}
                       AND [Id] = {originalId}
                     """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (original is not null)
            {
                originalInvoiceDate = original.DocumentDate;
                originalStatus = original.Status;
                originalGrossAmount = original.GrossAmount;
            }
        }

        return (document, lines, originalInvoiceDate, originalStatus, originalGrossAmount);
    }

    private static CustomerDocumentResult<T> Map<T>(TaxDocumentResult<T> result) =>
        new(
            result.Status switch
            {
                TaxDocumentOperationStatus.Success => CustomerDocumentOperationStatus.Success,
                TaxDocumentOperationStatus.NotFound => CustomerDocumentOperationStatus.NotFound,
                TaxDocumentOperationStatus.ValidationFailed => CustomerDocumentOperationStatus.ValidationFailed,
                TaxDocumentOperationStatus.PeriodLocked => CustomerDocumentOperationStatus.PeriodLocked,
                TaxDocumentOperationStatus.CommandConflict => CustomerDocumentOperationStatus.CommandConflict,
                TaxDocumentOperationStatus.LifecycleConflict => CustomerDocumentOperationStatus.LifecycleConflict,
                _ => throw new InvalidOperationException("Unknown tax document posting status.")
            },
            result.Value,
            result.Issues
                .Select(issue => new CustomerDocumentIssue(issue.Code, issue.Message, issue.LineNo))
                .ToArray());

    private static CustomerDocumentResult<CustomerDocumentSnapshot> DuplicateFailure(DuplicateCustomerDocumentDecision decision) =>
        Failure<CustomerDocumentSnapshot>(
            CustomerDocumentOperationStatus.Duplicate,
            decision == DuplicateCustomerDocumentDecision.ExactReplay
                ? CustomerDocumentIssueCodes.ExactReplay
                : CustomerDocumentIssueCodes.DuplicateCustomerDocument,
            decision == DuplicateCustomerDocumentDecision.ExactReplay
                ? "This customer document has already been recorded."
                : "A customer document with this number has already been recorded for this customer.");

    private static CustomerDocumentResult<T> Failure<T>(
        CustomerDocumentOperationStatus status,
        string code,
        string message) =>
        new(status, default, [new CustomerDocumentIssue(code, message)]);

    private static TaxDocumentActor ToTaxActor(SalesActor actor) =>
        new(actor.CompanyId, actor.UserId, actor.CorrelationId, actor.OccurredAtUtc);

    private static CustomerDocumentSnapshot ToSnapshot(CustomerDocument record) =>
        new(
            record.Id,
            record.CustomerPartyId,
            (CustomerDocumentKind)record.Kind,
            (CustomerDocumentSettlement)record.Settlement,
            record.DocumentNumber,
            record.NormalizedNumber,
            record.Fingerprint,
            record.DocumentDate,
            record.DueDate,
            record.OriginalCustomerDocumentId,
            record.SalesOrderId,
            record.SettlementAccountId,
            record.CurrencyCode,
            record.GrossAmount,
            (CustomerDocumentStatus)record.Status,
            record.JournalEntryId,
            record.ReversalJournalEntryId,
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
