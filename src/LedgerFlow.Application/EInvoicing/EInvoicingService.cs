using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.EInvoicing;

public sealed class EInvoicingService(
    IEInvoicingStore store,
    IJoFotaraGatewayClient gatewayClient,
    TimeProvider? timeProvider = null) : IEInvoicingService
{
    public const string PermissionDeniedErrorCode = "EINV_PERMISSION_DENIED";
    public const string ConfigNotFoundErrorCode = "EINV_CONFIG_NOT_FOUND";
    public const string ConfigDisabledErrorCode = "EINV_CONFIG_DISABLED";
    public const string ConfigNotActivatedErrorCode = "EINVOICE_NOT_ACTIVATED";
    public const string ProductionGateBlockedErrorCode = "EINVOICE_PRODUCTION_GATE_BLOCKED";
    public const string InvalidEndpointErrorCode = "EINV_INVALID_ENDPOINT";
    public const string DocumentNotFoundErrorCode = "EINV_DOCUMENT_NOT_FOUND";
    public const string DocumentNotPostedErrorCode = "EINV_DOCUMENT_NOT_POSTED";
    public const string SubmissionNotFoundErrorCode = "EINV_SUBMISSION_NOT_FOUND";
    public const string SubmissionAlreadyActiveErrorCode = "EINVOICE_SUBMISSION_ALREADY_ACTIVE";
    public const string TransientTransportErrorCode = "EINV_TRANSIENT_TRANSPORT";

    private readonly IEInvoicingStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IJoFotaraGatewayClient _gatewayClient = gatewayClient ?? throw new ArgumentNullException(nameof(gatewayClient));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<EInvoiceCompanyConfigView?> GetCompanyConfigAsync(
        EInvoicingActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.EInvoicingView);

        var record = await _store.GetCompanyConfigAsync(actor.CompanyId, cancellationToken);
        return record is null ? null : MapConfigView(record);
    }

    public async Task<EInvoiceCompanyConfigView> UpsertCompanyConfigAsync(
        EInvoicingActor actor,
        UpsertEInvoiceCompanyConfigCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.EInvoicingConfigure);

        var environment = ParseEnvironment(command.EnvironmentKey);
        var endpointUri = ValidateEndpointUri(command.EndpointUrl, environment);

        if (string.IsNullOrWhiteSpace(command.CredentialKey))
        {
            throw new EInvoicingDomainException(
                InvalidEndpointErrorCode,
                "A non-empty credential reference key is required for e-invoicing configuration.");
        }

        var now = _timeProvider.GetUtcNow();
        var existing = await _store.GetCompanyConfigAsync(actor.CompanyId, cancellationToken);

        // Configuration upsert never directly activates production; only ActivateProductionAsync can.
        var activationState = command.IsEnabled && command.IsSandboxVerified
            ? EInvoiceActivationState.SandboxReady
            : EInvoiceActivationState.Disabled;

        var record = existing ?? new EInvoiceCompanyConfigurationRecord
        {
            CompanyId = actor.CompanyId
        };

        record.EnvironmentKey = command.EnvironmentKey.Trim();
        record.EndpointUrl = endpointUri.ToString();
        record.CredentialKey = command.CredentialKey.Trim();
        record.IsEnabled = command.IsEnabled;
        record.IsSandboxVerified = command.IsSandboxVerified;
        record.IstdGuideReference = NormalizeOptional(command.IstdGuideReference);
        record.IstdGuideVerifiedOnUtc = command.IstdGuideVerifiedOnUtc;
        record.ProfessionalReviewReference = NormalizeOptional(command.ProfessionalReviewReference);
        record.ProfessionalReviewValidUntilUtc = command.ProfessionalReviewValidUntilUtc;
        record.ActivationState = (int)activationState;
        record.UpdatedAtUtc = now;
        record.UpdatedByUserId = actor.UserId;

        var saved = await _store.UpsertCompanyConfigAsync(record, cancellationToken);
        return MapConfigView(saved);
    }

    public async Task<EInvoiceCompanyConfigView> ActivateProductionAsync(
        EInvoicingActor actor,
        ActivateEInvoiceProductionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.EInvoicingActivate);

        var config = await _store.GetCompanyConfigAsync(actor.CompanyId, cancellationToken);
        if (config is null)
        {
            throw new EInvoicingDomainException(
                ConfigNotFoundErrorCode,
                "E-invoicing company configuration must be created before production activation.");
        }

        EInvoiceActivationPolicy.EnsureProductionActivationAllowed(
            config.IsSandboxVerified,
            command.IstdGuideReference,
            command.ProfessionalReviewReference);

        var now = _timeProvider.GetUtcNow();
        if (command.ProfessionalReviewValidUntilUtc.HasValue &&
            command.ProfessionalReviewValidUntilUtc.Value < now)
        {
            throw new EInvoicingDomainException(
                ProductionGateBlockedErrorCode,
                "Production e-invoicing activation cannot proceed with an expired professional review reference.");
        }

        config.IsEnabled = true;
        config.IstdGuideReference = command.IstdGuideReference.Trim();
        config.IstdGuideVerifiedOnUtc = command.IstdGuideVerifiedOnUtc ?? now;
        config.ProfessionalReviewReference = command.ProfessionalReviewReference.Trim();
        config.ProfessionalReviewValidUntilUtc = command.ProfessionalReviewValidUntilUtc;
        config.ActivationState = (int)EInvoiceActivationState.ProductionActivated;
        config.UpdatedAtUtc = now;
        config.UpdatedByUserId = actor.UserId;

        var saved = await _store.UpsertCompanyConfigAsync(config, cancellationToken);
        return MapConfigView(saved);
    }

    public async Task<EInvoiceDispatchResult> SubmitCustomerDocumentAsync(
        EInvoicingActor actor,
        SubmitCustomerDocumentEInvoiceCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.EInvoicingSubmit);

        var accepted = await _store.GetAcceptedSubmissionForDocumentAsync(
            actor.CompanyId,
            command.CustomerDocumentId,
            cancellationToken);
        if (accepted is not null)
        {
            return new EInvoiceDispatchResult(
                MapSubmissionView(accepted),
                WasIdempotentHit: true,
                IsAccepted: true);
        }

        var latest = await _store.GetLatestSubmissionForDocumentAsync(
            actor.CompanyId,
            command.CustomerDocumentId,
            cancellationToken);
        if (latest is not null &&
            (EInvoiceSubmissionStatus)latest.Status is EInvoiceSubmissionStatus.Pending or EInvoiceSubmissionStatus.Retry)
        {
            throw new EInvoicingDomainException(
                SubmissionAlreadyActiveErrorCode,
                $"Customer document {command.CustomerDocumentId} already has an active e-invoice submission ({latest.Id}) in status '{(EInvoiceSubmissionStatus)latest.Status}'.");
        }

        var config = await RequireEnabledConfigAsync(actor.CompanyId, cancellationToken);
        var context = await RequirePostedDocumentContextAsync(
            actor.CompanyId,
            command.CustomerDocumentId,
            cancellationToken);

        var invoiceUuid = command.InvoiceUuid is { } provided && provided != Guid.Empty
            ? provided
            : Guid.NewGuid();

        var input = BuildInvoiceInput(context, invoiceUuid, command.CreditNoteReason);
        var built = JoFotaraUbl21XmlBuilder.Build(input);
        var now = _timeProvider.GetUtcNow();

        var pending = new EInvoiceSubmissionRecord
        {
            CompanyId = actor.CompanyId,
            CustomerDocumentId = context.CustomerDocumentId,
            InvoiceUuid = built.InvoiceUuid,
            DocumentTypeCode = (int)input.DocumentType,
            SubtypeCode = built.SubtypeCode,
            Status = (int)EInvoiceSubmissionStatus.Pending,
            PayloadSha256Hex = built.PayloadSha256Hex,
            CreditNoteReason = NormalizeOptional(command.CreditNoteReason),
            OriginalInvoiceUuid = input.OriginalInvoiceUuid,
            AttemptCount = 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.CreateSubmissionAsync(pending, cancellationToken);
        var finalRecord = await DispatchAndPersistAsync(created, config, built.UblXmlBase64, cancellationToken);

        return new EInvoiceDispatchResult(
            MapSubmissionView(finalRecord),
            WasIdempotentHit: false,
            IsAccepted: (EInvoiceSubmissionStatus)finalRecord.Status == EInvoiceSubmissionStatus.Accepted);
    }

    public async Task<EInvoiceDispatchResult> ReconcileReadbackAsync(
        EInvoicingActor actor,
        ReconcileEInvoiceReadbackCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!actor.HasPermission(PermissionKeys.EInvoicingSubmit) &&
            !actor.HasPermission(PermissionKeys.EInvoicingResubmit))
        {
            throw new EInvoicingDomainException(
                PermissionDeniedErrorCode,
                $"Actor lacks required permission '{PermissionKeys.EInvoicingSubmit}' or '{PermissionKeys.EInvoicingResubmit}'.");
        }

        var submission = await _store.GetSubmissionByIdAsync(actor.CompanyId, command.SubmissionId, cancellationToken);
        if (submission is null)
        {
            throw new EInvoicingDomainException(
                SubmissionNotFoundErrorCode,
                $"E-invoice submission {command.SubmissionId} was not found.");
        }

        var currentStatus = (EInvoiceSubmissionStatus)submission.Status;
        if (currentStatus == EInvoiceSubmissionStatus.Accepted)
        {
            return new EInvoiceDispatchResult(
                MapSubmissionView(submission),
                WasIdempotentHit: true,
                IsAccepted: true);
        }

        var config = await RequireEnabledConfigAsync(actor.CompanyId, cancellationToken);
        var finalRecord = await ReadbackAndPersistAsync(submission, config, cancellationToken);

        return new EInvoiceDispatchResult(
            MapSubmissionView(finalRecord),
            WasIdempotentHit: false,
            IsAccepted: (EInvoiceSubmissionStatus)finalRecord.Status == EInvoiceSubmissionStatus.Accepted);
    }

    public async Task<EInvoiceDispatchResult> ResubmitAsync(
        EInvoicingActor actor,
        ResubmitEInvoiceCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.EInvoicingResubmit);

        var submission = await _store.GetSubmissionByIdAsync(actor.CompanyId, command.SubmissionId, cancellationToken);
        if (submission is null)
        {
            throw new EInvoicingDomainException(
                SubmissionNotFoundErrorCode,
                $"E-invoice submission {command.SubmissionId} was not found.");
        }

        var currentStatus = (EInvoiceSubmissionStatus)submission.Status;
        EInvoiceStateTransitions.EnsureValidTransition(currentStatus, EInvoiceSubmissionStatus.Pending);

        var config = await RequireEnabledConfigAsync(actor.CompanyId, cancellationToken);
        var context = await RequirePostedDocumentContextAsync(
            actor.CompanyId,
            submission.CustomerDocumentId,
            cancellationToken);

        var input = BuildInvoiceInput(context, submission.InvoiceUuid, submission.CreditNoteReason);
        var built = JoFotaraUbl21XmlBuilder.Build(input);

        submission.Status = (int)EInvoiceSubmissionStatus.Pending;
        submission.PayloadSha256Hex = built.PayloadSha256Hex;
        submission.SubtypeCode = built.SubtypeCode;
        submission.UpdatedAtUtc = _timeProvider.GetUtcNow();

        var persistedPending = await _store.UpdateSubmissionAsync(submission, cancellationToken);
        var finalRecord = await DispatchAndPersistAsync(persistedPending, config, built.UblXmlBase64, cancellationToken);

        return new EInvoiceDispatchResult(
            MapSubmissionView(finalRecord),
            WasIdempotentHit: false,
            IsAccepted: (EInvoiceSubmissionStatus)finalRecord.Status == EInvoiceSubmissionStatus.Accepted);
    }

    public async Task<int> DrainOfflineQueueAsync(
        int maxBatchSize,
        CancellationToken cancellationToken)
    {
        if (maxBatchSize <= 0)
        {
            return 0;
        }

        var due = await _store.GetDueSubmissionsAsync(maxBatchSize, cancellationToken);
        var processed = 0;

        foreach (var submission in due)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var config = await _store.GetCompanyConfigAsync(submission.CompanyId, cancellationToken);
                if (config is null || !IsDispatchAllowed(config, _timeProvider.GetUtcNow()))
                {
                    continue;
                }

                var context = await _store.LoadCustomerDocumentContextAsync(
                    submission.CompanyId,
                    submission.CustomerDocumentId,
                    cancellationToken);
                if (context is null || context.Status != (byte)CustomerDocumentStatus.Posted)
                {
                    continue;
                }

                var input = BuildInvoiceInput(context, submission.InvoiceUuid, submission.CreditNoteReason);
                var built = JoFotaraUbl21XmlBuilder.Build(input);

                await DispatchAndPersistAsync(submission, config, built.UblXmlBase64, cancellationToken);
                processed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Individual queue item failures are isolated so the remaining batch can proceed.
                System.Diagnostics.Trace.TraceWarning(
                    "EInvoicing offline queue drain failed for submission {0} (CompanyId={1}): {2}",
                    submission.Id,
                    submission.CompanyId,
                    ex.Message);
            }
        }

        return processed;
    }

    public async Task<EInvoiceSubmissionView?> GetSubmissionAsync(
        EInvoicingActor actor,
        long submissionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.EInvoicingView);

        var record = await _store.GetSubmissionByIdAsync(actor.CompanyId, submissionId, cancellationToken);
        return record is null ? null : MapSubmissionView(record);
    }

    public async Task<EInvoiceSubmissionPageView> GetQueuePageAsync(
        EInvoicingActor actor,
        EInvoiceQueueQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.EInvoicingView);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var normalizedQuery = query with { Page = page, PageSize = pageSize };

        var (items, totalCount) = await _store.GetQueuePageAsync(actor.CompanyId, normalizedQuery, cancellationToken);
        return new EInvoiceSubmissionPageView(
            items.Select(MapSubmissionView).ToArray(),
            totalCount,
            page,
            pageSize);
    }

    private async Task<EInvoiceSubmissionRecord> DispatchAndPersistAsync(
        EInvoiceSubmissionRecord submission,
        EInvoiceCompanyConfigurationRecord config,
        string invoiceXmlBase64,
        CancellationToken cancellationToken)
    {
        var currentStatus = (EInvoiceSubmissionStatus)submission.Status;
        var now = _timeProvider.GetUtcNow();
        submission.AttemptCount++;
        submission.SubmittedAtUtc = now;

        var request = new JoFotaraGatewayRequest(
            submission.CompanyId,
            config.EnvironmentKey,
            new Uri(config.EndpointUrl, UriKind.Absolute),
            config.CredentialKey,
            submission.InvoiceUuid,
            invoiceXmlBase64,
            submission.PayloadSha256Hex,
            Guid.NewGuid());

        try
        {
            var gatewayResponse = await _gatewayClient.SubmitAsync(request, cancellationToken);
            var verification = JoFotaraResponseVerifier.VerifySubmissionResponse(
                submission.InvoiceUuid,
                ToRemoteResponse(gatewayResponse));

            EInvoiceStateTransitions.EnsureValidTransition(currentStatus, verification.TargetStatus);
            ApplyVerificationResult(submission, gatewayResponse.HttpStatusCode, verification, _timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (ex is TimeoutException or HttpRequestException)
        {
            EInvoiceStateTransitions.EnsureValidTransition(currentStatus, EInvoiceSubmissionStatus.Retry);
            submission.Status = (int)EInvoiceSubmissionStatus.Retry;
            submission.LastHttpStatusCode = null;
            submission.LastErrorCode = TransientTransportErrorCode;
            submission.LastSafeMessage = SanitizeSafeMessage(
                $"Transient transport failure while contacting JoFotara gateway: {ex.GetType().Name}.");
            submission.UpdatedAtUtc = _timeProvider.GetUtcNow();
        }

        return await _store.UpdateSubmissionAsync(submission, cancellationToken);
    }

    private async Task<EInvoiceSubmissionRecord> ReadbackAndPersistAsync(
        EInvoiceSubmissionRecord submission,
        EInvoiceCompanyConfigurationRecord config,
        CancellationToken cancellationToken)
    {
        var currentStatus = (EInvoiceSubmissionStatus)submission.Status;
        var request = new JoFotaraGatewayRequest(
            submission.CompanyId,
            config.EnvironmentKey,
            new Uri(config.EndpointUrl, UriKind.Absolute),
            config.CredentialKey,
            submission.InvoiceUuid,
            string.Empty,
            submission.PayloadSha256Hex,
            Guid.NewGuid());

        try
        {
            var gatewayResponse = await _gatewayClient.ReadbackAsync(request, cancellationToken);
            var verification = JoFotaraResponseVerifier.VerifySubmissionResponse(
                submission.InvoiceUuid,
                ToRemoteResponse(gatewayResponse));

            var targetStatus = verification.IsVerifiedAccepted
                ? EInvoiceSubmissionStatus.Accepted
                : EInvoiceSubmissionStatus.ManualReview;

            if (targetStatus != currentStatus)
            {
                EInvoiceStateTransitions.EnsureValidTransition(currentStatus, targetStatus);
            }

            ApplyVerificationResult(
                submission,
                gatewayResponse.HttpStatusCode,
                verification with { TargetStatus = targetStatus },
                _timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (ex is TimeoutException or HttpRequestException)
        {
            var targetStatus = currentStatus == EInvoiceSubmissionStatus.ManualReview
                ? EInvoiceSubmissionStatus.ManualReview
                : EInvoiceSubmissionStatus.Retry;

            if (targetStatus != currentStatus)
            {
                EInvoiceStateTransitions.EnsureValidTransition(currentStatus, targetStatus);
            }

            submission.Status = (int)targetStatus;
            submission.LastHttpStatusCode = null;
            submission.LastErrorCode = TransientTransportErrorCode;
            submission.LastSafeMessage = SanitizeSafeMessage(
                $"Transient transport failure during JoFotara readback: {ex.GetType().Name}.");
            submission.UpdatedAtUtc = _timeProvider.GetUtcNow();
        }

        return await _store.UpdateSubmissionAsync(submission, cancellationToken);
    }

    private static void ApplyVerificationResult(
        EInvoiceSubmissionRecord submission,
        int httpStatusCode,
        JoFotaraVerificationResult verification,
        DateTimeOffset now)
    {
        submission.Status = (int)verification.TargetStatus;
        submission.LastHttpStatusCode = httpStatusCode;
        submission.LastErrorCode = verification.ErrorCode;
        submission.LastSafeMessage = SanitizeSafeMessage(verification.SafeMessage);
        submission.UpdatedAtUtc = now;

        if (verification.IsVerifiedAccepted)
        {
            submission.QrCode = verification.VerifiedQrCode;
            submission.AcceptedAtUtc = now;
            if (!string.IsNullOrWhiteSpace(verification.VerifiedSignedInvoiceXmlBase64))
            {
                var signedBytes = Encoding.UTF8.GetBytes(verification.VerifiedSignedInvoiceXmlBase64);
                submission.SignedXmlSha256Hex = Convert.ToHexStringLower(SHA256.HashData(signedBytes));
            }
        }
    }

    private async Task<EInvoiceCompanyConfigurationRecord> RequireEnabledConfigAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        var config = await _store.GetCompanyConfigAsync(companyId, cancellationToken);
        if (config is null)
        {
            throw new EInvoicingDomainException(
                ConfigNotFoundErrorCode,
                "E-invoicing is not configured for this company.");
        }

        EnsureDispatchAllowed(config, _timeProvider.GetUtcNow());

        return config;
    }

    private static bool IsDispatchAllowed(
        EInvoiceCompanyConfigurationRecord config,
        DateTimeOffset nowUtc)
    {
        try
        {
            EnsureDispatchAllowed(config, nowUtc);
            return true;
        }
        catch (EInvoicingDomainException)
        {
            return false;
        }
    }

    private static void EnsureDispatchAllowed(
        EInvoiceCompanyConfigurationRecord config,
        DateTimeOffset nowUtc)
    {
        if (!config.IsEnabled)
        {
            throw new EInvoicingDomainException(
                ConfigDisabledErrorCode,
                "E-invoicing is currently disabled for this company.");
        }

        var activationState = (EInvoiceActivationState)config.ActivationState;
        if (activationState == EInvoiceActivationState.Disabled)
        {
            throw new EInvoicingDomainException(
                ConfigNotActivatedErrorCode,
                "E-invoicing is not activated for this company.");
        }

        var environment = ParseEnvironment(config.EnvironmentKey);
        if (environment == IntegrationEnvironment.Production)
        {
            var reviewExpired = config.ProfessionalReviewValidUntilUtc.HasValue &&
                                config.ProfessionalReviewValidUntilUtc.Value < nowUtc;

            if (activationState != EInvoiceActivationState.ProductionActivated ||
                !config.IsSandboxVerified ||
                string.IsNullOrWhiteSpace(config.IstdGuideReference) ||
                string.IsNullOrWhiteSpace(config.ProfessionalReviewReference) ||
                reviewExpired)
            {
                throw new EInvoicingDomainException(
                    ProductionGateBlockedErrorCode,
                    "Production e-invoicing dispatch is blocked until production activation and valid PR-EINV professional review prerequisites are satisfied.");
            }

            return;
        }

        if (activationState is not (EInvoiceActivationState.SandboxReady or EInvoiceActivationState.ProductionActivated))
        {
            throw new EInvoicingDomainException(
                ConfigNotActivatedErrorCode,
                "E-invoicing is not activated for this company.");
        }
    }

    private async Task<EInvoiceDocumentContext> RequirePostedDocumentContextAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken)
    {
        var context = await _store.LoadCustomerDocumentContextAsync(companyId, customerDocumentId, cancellationToken);
        if (context is null)
        {
            throw new EInvoicingDomainException(
                DocumentNotFoundErrorCode,
                $"Customer document {customerDocumentId} was not found.");
        }

        if (context.Status != (byte)CustomerDocumentStatus.Posted)
        {
            throw new EInvoicingDomainException(
                DocumentNotPostedErrorCode,
                $"Customer document {customerDocumentId} must be posted before e-invoice submission.");
        }

        return context;
    }

    private static JoFotaraInvoiceInput BuildInvoiceInput(
        EInvoiceDocumentContext context,
        Guid invoiceUuid,
        string? creditNoteReason)
    {
        var kind = (CustomerDocumentKind)context.DocumentKind;
        var docType = kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn
            ? JoFotaraDocumentTypeCode.CreditNote
            : JoFotaraDocumentTypeCode.Invoice;

        var paymentMeans = (CustomerDocumentSettlement)context.Settlement == CustomerDocumentSettlement.Cash
            ? JoFotaraPaymentMeansCode.Cash
            : JoFotaraPaymentMeansCode.Credit;

        var isTaxInclusive = (TaxPricingBasis)context.PricingBasis == TaxPricingBasis.Inclusive;
        var scale = JoFotaraUbl21XmlBuilder.GetCurrencyScale(context.CurrencyCode);

        var lines = new List<JoFotaraInvoiceLineInput>(context.Lines.Count);
        decimal totalNet = 0m;
        decimal totalTax = 0m;
        decimal totalGross = 0m;

        foreach (var line in context.Lines)
        {
            var rateFraction = line.TaxRatePercent / 100m;
            decimal net;
            decimal tax;
            decimal gross;

            if (isTaxInclusive)
            {
                gross = Math.Round(line.Amount, scale, MidpointRounding.ToEven);
                net = rateFraction > 0m
                    ? Math.Round(gross / (1m + rateFraction), scale, MidpointRounding.ToEven)
                    : gross;
                tax = gross - net;
            }
            else
            {
                net = Math.Round(line.Amount, scale, MidpointRounding.ToEven);
                tax = Math.Round(net * rateFraction, scale, MidpointRounding.ToEven);
                gross = net + tax;
            }

            totalNet += net;
            totalTax += tax;
            totalGross += gross;

            lines.Add(new JoFotaraInvoiceLineInput(
                line.LineNo,
                string.IsNullOrWhiteSpace(line.Description) ? $"Line {line.LineNo}" : line.Description,
                line.Quantity,
                line.UnitPrice,
                net,
                tax,
                gross,
                line.TaxRatePercent,
                line.TaxCategory,
                line.ExemptionReasonCode,
                line.ExemptionReasonText,
                isTaxInclusive));
        }

        return new JoFotaraInvoiceInput(
            invoiceUuid,
            context.DocumentNumber,
            context.DocumentDate,
            context.CurrencyCode,
            docType,
            paymentMeans,
            context.Seller,
            context.Buyer,
            docType == JoFotaraDocumentTypeCode.CreditNote ? context.OriginalInvoiceUuid : null,
            docType == JoFotaraDocumentTypeCode.CreditNote ? context.OriginalDocumentNumber : null,
            docType == JoFotaraDocumentTypeCode.CreditNote ? creditNoteReason : null,
            totalNet,
            totalTax,
            totalGross,
            lines,
            InvoiceCounterValue: context.CustomerDocumentId);
    }

    private static JoFotaraRemoteResponse ToRemoteResponse(JoFotaraGatewayResponse response) =>
        new(
            response.HttpStatusCode,
            response.ReportedStatus,
            response.ReturnedInvoiceUuid,
            response.QrCode,
            response.SignedInvoiceXmlBase64,
            response.ErrorCode,
            response.SafeMessage,
            response.IsMalformedPayload);

    private static void EnsurePermission(EInvoicingActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new EInvoicingDomainException(
                PermissionDeniedErrorCode,
                $"Actor lacks required permission '{permission}'.");
        }
    }

    private static IntegrationEnvironment ParseEnvironment(string environmentKey)
    {
        if (string.IsNullOrWhiteSpace(environmentKey))
        {
            throw new EInvoicingDomainException(
                InvalidEndpointErrorCode,
                "Environment key is required.");
        }

        return environmentKey.Trim().ToLowerInvariant() switch
        {
            "development" or "dev" => IntegrationEnvironment.Development,
            "test" => IntegrationEnvironment.Test,
            "staging" or "sandbox" => IntegrationEnvironment.Staging,
            "production" or "prod" => IntegrationEnvironment.Production,
            _ => throw new EInvoicingDomainException(
                InvalidEndpointErrorCode,
                $"Unsupported e-invoicing environment key '{environmentKey}'.")
        };
    }

    private static Uri ValidateEndpointUri(string endpointUrl, IntegrationEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(endpointUrl) ||
            !Uri.TryCreate(endpointUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new EInvoicingDomainException(
                InvalidEndpointErrorCode,
                "E-invoicing endpoint URL must be a valid absolute URI.");
        }

        try
        {
            var descriptor = new IntegrationEndpointDescriptor(
                "jofotara",
                environment,
                uri,
                credentialReference: null,
                timeout: TimeSpan.FromSeconds(30));
            return descriptor.BaseUri;
        }
        catch (ArgumentException ex)
        {
            throw new EInvoicingDomainException(InvalidEndpointErrorCode, ex.Message, ex);
        }
    }

    private static string SanitizeSafeMessage(string message)
    {
        var sanitized = message.Trim();
        return sanitized.Length > 512 ? sanitized[..512] : sanitized;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static EInvoiceCompanyConfigView MapConfigView(EInvoiceCompanyConfigurationRecord record) =>
        new(
            record.Id,
            record.CompanyId,
            record.EnvironmentKey,
            record.EndpointUrl,
            record.CredentialKey,
            record.IsEnabled,
            record.IsSandboxVerified,
            record.IstdGuideReference,
            record.IstdGuideVerifiedOnUtc,
            record.ProfessionalReviewReference,
            record.ProfessionalReviewValidUntilUtc,
            (EInvoiceActivationState)record.ActivationState,
            record.UpdatedAtUtc,
            record.UpdatedByUserId);

    private static EInvoiceSubmissionView MapSubmissionView(EInvoiceSubmissionRecord record) =>
        new(
            record.Id,
            record.CompanyId,
            record.CustomerDocumentId,
            record.OutboxMessageId,
            record.InvoiceUuid,
            (JoFotaraDocumentTypeCode)record.DocumentTypeCode,
            record.SubtypeCode,
            (EInvoiceSubmissionStatus)record.Status,
            record.PayloadSha256Hex,
            record.CreditNoteReason,
            record.OriginalInvoiceUuid,
            record.QrCode,
            record.SignedXmlSha256Hex,
            record.SignedXmlEvidenceId,
            record.LastHttpStatusCode,
            record.LastErrorCode,
            record.LastSafeMessage,
            record.AttemptCount,
            record.SubmittedAtUtc,
            record.AcceptedAtUtc,
            record.CreatedAtUtc,
            record.UpdatedAtUtc);
}
