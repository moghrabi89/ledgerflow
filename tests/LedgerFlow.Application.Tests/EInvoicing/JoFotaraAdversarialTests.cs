using System.Text;
using System.Xml.Linq;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Tests.EInvoicing;

public sealed class JoFotaraAdversarialTests
{
    private const long CompanyId = 42;
    private const long UserId = 7;

    private static readonly XNamespace CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";

    private static readonly EInvoicingActor FullAccessActor = new(
        CompanyId,
        UserId,
        [
            PermissionKeys.EInvoicingView,
            PermissionKeys.EInvoicingConfigure,
            PermissionKeys.EInvoicingActivate,
            PermissionKeys.EInvoicingSubmit,
            PermissionKeys.EInvoicingResubmit
        ]);

    private static readonly EInvoicingActor ViewOnlyActor = new(
        CompanyId,
        UserId,
        [PermissionKeys.EInvoicingView]);

    private static readonly EInvoicingActor NoPermissionsActor = new(
        CompanyId,
        UserId,
        []);

    [Fact]
    public async Task OfficialUbl21ContractSamplesInvoice388AndCreditNote381AreAccepted()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);

        var invoiceUuid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var invoiceContext = CreateInvoiceContext(
            customerDocumentId: 1001,
            documentNumber: "INV-2026-0001",
            pricingBasis: TaxPricingBasis.Inclusive,
            lines:
            [
                new EInvoiceDocumentLineData(
                    LineNo: 1,
                    Description: "Standalone Consulting Retainer",
                    Quantity: null,
                    UnitPrice: null,
                    Amount: 116.000m,
                    TaxCodeId: 1,
                    TaxRatePercent: 16m,
                    TaxCategory: JoFotaraTaxCategoryCode.Standard,
                    ExemptionReasonCode: null,
                    ExemptionReasonText: null)
            ]);
        store.SeedDocument(invoiceContext);

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-INV-388-001"));

        var invoiceResult = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(1001, InvoiceUuid: invoiceUuid),
            CancellationToken.None);

        Assert.True(invoiceResult.IsAccepted);
        Assert.False(invoiceResult.WasIdempotentHit);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, invoiceResult.Submission.Status);
        Assert.Equal(JoFotaraDocumentTypeCode.Invoice, invoiceResult.Submission.DocumentTypeCode);
        Assert.Equal("QR-INV-388-001", invoiceResult.Submission.QrCode);
        Assert.NotNull(invoiceResult.Submission.SignedXmlSha256Hex);

        var invoiceRequest = Assert.Single(gateway.SubmittedRequests);
        var invoiceXml = DecodeXml(invoiceRequest.InvoiceXmlBase64);
        Assert.Equal("388", invoiceXml.Root?.Element(CbcNs + "InvoiceTypeCode")?.Value);
        Assert.Equal(invoiceUuid.ToString("D"), invoiceXml.Root?.Element(CbcNs + "UUID")?.Value);
        Assert.Equal("JOD", invoiceXml.Root?.Element(CbcNs + "DocumentCurrencyCode")?.Value);

        var creditNoteUuid = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");
        var creditNoteContext = CreateCreditNoteContext(
            customerDocumentId: 1002,
            documentNumber: "CN-2026-0001",
            originalCustomerDocumentId: 1001,
            originalDocumentNumber: "INV-2026-0001",
            originalInvoiceUuid: invoiceUuid);
        store.SeedDocument(creditNoteContext);

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-CN-381-001"));

        var creditNoteResult = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(
                1002,
                CreditNoteReason: "Customer return of defective items",
                InvoiceUuid: creditNoteUuid),
            CancellationToken.None);

        Assert.True(creditNoteResult.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, creditNoteResult.Submission.Status);
        Assert.Equal(JoFotaraDocumentTypeCode.CreditNote, creditNoteResult.Submission.DocumentTypeCode);
        Assert.Equal(invoiceUuid, creditNoteResult.Submission.OriginalInvoiceUuid);
        Assert.Equal("Customer return of defective items", creditNoteResult.Submission.CreditNoteReason);

        Assert.Equal(2, gateway.SubmittedRequests.Count);
        var creditNoteXml = DecodeXml(gateway.SubmittedRequests[1].InvoiceXmlBase64);
        Assert.Equal("381", creditNoteXml.Root?.Element(CbcNs + "InvoiceTypeCode")?.Value);
        Assert.Equal(
            "Customer return of defective items",
            creditNoteXml.Root?.Element(CacNs + "PaymentMeans")?.Element(CbcNs + "InstructionNote")?.Value);
        Assert.Equal(
            invoiceUuid.ToString("D"),
            creditNoteXml.Root?
                .Element(CacNs + "BillingReference")?
                .Element(CacNs + "InvoiceDocumentReference")?
                .Element(CbcNs + "UUID")?.Value);
    }

    [Theory]
    [InlineData(401, JoFotaraResponseVerifier.AuthUnauthorizedErrorCode)]
    [InlineData(403, JoFotaraResponseVerifier.AuthForbiddenErrorCode)]
    public async Task AuthFailureNeverAcceptedAndRedactsSensitiveSecrets(
        int httpStatusCode,
        string expectedErrorCode)
    {
        const string sensitiveCredentialKey = "jofotara-secret-token-99887766";
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service, credentialKey: sensitiveCredentialKey);
        store.SeedDocument(CreateInvoiceContext(2001, "INV-AUTH-001"));

        gateway.EnqueueSubmit(_ => new JoFotaraGatewayResponse(
            HttpStatusCode: httpStatusCode,
            ReportedStatus: null,
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: null,
            SafeMessage: $"Authentication failed with HTTP {httpStatusCode}; credentials redacted.",
            IsMalformedPayload: false));

        var result = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(2001),
            CancellationToken.None);

        Assert.False(result.IsAccepted);
        Assert.NotEqual(EInvoiceSubmissionStatus.Accepted, result.Submission.Status);
        Assert.True(
            result.Submission.Status is EInvoiceSubmissionStatus.ManualReview or EInvoiceSubmissionStatus.Retry);
        Assert.Equal(httpStatusCode, result.Submission.LastHttpStatusCode);
        Assert.Equal(expectedErrorCode, result.Submission.LastErrorCode);
        Assert.NotNull(result.Submission.LastSafeMessage);
        Assert.DoesNotContain(sensitiveCredentialKey, result.Submission.LastSafeMessage, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            EInvoiceSubmissionStatus.Retry,
            JoFotaraResponseVerifier.ClassifyAuthFailure(401, canRefreshCredentials: true));
        Assert.Equal(
            EInvoiceSubmissionStatus.ManualReview,
            JoFotaraResponseVerifier.ClassifyAuthFailure(403, canRefreshCredentials: true));
    }

    [Fact]
    public async Task TimeoutAfterRemoteAcceptanceTransitionsToRetryThenReconcilesToAcceptedWithoutDuplicates()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(3001, "INV-TIMEOUT-001"));

        var expectedUuid = Guid.Parse("33333333-4444-5555-6666-777777777777");
        gateway.EnqueueSubmit(_ => throw new TimeoutException("Gateway timed out after remote acceptance."));

        var submitResult = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(3001, InvoiceUuid: expectedUuid),
            CancellationToken.None);

        Assert.False(submitResult.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Retry, submitResult.Submission.Status);
        Assert.Equal(EInvoicingService.TransientTransportErrorCode, submitResult.Submission.LastErrorCode);
        Assert.Null(submitResult.Submission.AcceptedAtUtc);
        Assert.Null(submitResult.Submission.QrCode);

        gateway.EnqueueReadback(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-READBACK-3001"));

        var reconcileResult = await service.ReconcileReadbackAsync(
            FullAccessActor,
            new ReconcileEInvoiceReadbackCommand(submitResult.Submission.Id),
            CancellationToken.None);

        Assert.True(reconcileResult.IsAccepted);
        Assert.False(reconcileResult.WasIdempotentHit);
        Assert.Equal(submitResult.Submission.Id, reconcileResult.Submission.Id);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, reconcileResult.Submission.Status);
        Assert.Equal("QR-READBACK-3001", reconcileResult.Submission.QrCode);
        Assert.NotNull(reconcileResult.Submission.SignedXmlSha256Hex);
        Assert.NotNull(reconcileResult.Submission.AcceptedAtUtc);
        Assert.Equal(1, store.SubmissionCount);
        Assert.Single(gateway.SubmittedRequests);
        Assert.Single(gateway.ReadbackRequests);
    }

    [Fact]
    public async Task DuplicateRetryForAlreadyAcceptedDocumentIsIdempotentWithoutGatewayRedispatch()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(4001, "INV-DUP-001"));

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-DUP-4001"));

        var first = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(4001),
            CancellationToken.None);

        Assert.True(first.IsAccepted);
        Assert.False(first.WasIdempotentHit);

        var second = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(4001),
            CancellationToken.None);

        Assert.True(second.IsAccepted);
        Assert.True(second.WasIdempotentHit);
        Assert.Equal(first.Submission.Id, second.Submission.Id);
        Assert.Equal(first.Submission.InvoiceUuid, second.Submission.InvoiceUuid);
        Assert.Single(gateway.SubmittedRequests);
        Assert.Equal(1, store.SubmissionCount);
    }

    [Fact]
    public async Task RejectedDocumentTransitionsToRejectedAndResubmitTransitionsCleanlyToAccepted()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(5001, "INV-REJ-001"));

        gateway.EnqueueSubmit(_ => new JoFotaraGatewayResponse(
            HttpStatusCode: 422,
            ReportedStatus: "REJECTED",
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: "ISTD_TAX_CATEGORY_INVALID",
            SafeMessage: "Tax category code is invalid for this buyer profile.",
            IsMalformedPayload: false));

        var rejectedResult = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(5001),
            CancellationToken.None);

        Assert.False(rejectedResult.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Rejected, rejectedResult.Submission.Status);
        Assert.Equal(422, rejectedResult.Submission.LastHttpStatusCode);
        Assert.Equal("ISTD_TAX_CATEGORY_INVALID", rejectedResult.Submission.LastErrorCode);
        Assert.Equal("Tax category code is invalid for this buyer profile.", rejectedResult.Submission.LastSafeMessage);

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-RESUBMIT-5001"));

        var resubmittedResult = await service.ResubmitAsync(
            FullAccessActor,
            new ResubmitEInvoiceCommand(rejectedResult.Submission.Id),
            CancellationToken.None);

        Assert.True(resubmittedResult.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, resubmittedResult.Submission.Status);
        Assert.Equal(2, resubmittedResult.Submission.AttemptCount);
        Assert.Equal("QR-RESUBMIT-5001", resubmittedResult.Submission.QrCode);

        var history = store.GetStatusHistory(rejectedResult.Submission.Id);
        Assert.Equal(
            [
                EInvoiceSubmissionStatus.Pending,
                EInvoiceSubmissionStatus.Rejected,
                EInvoiceSubmissionStatus.Pending,
                EInvoiceSubmissionStatus.Accepted
            ],
            history);
    }

    [Fact]
    public async Task MalformedResponseAndInvalidSignedXmlBase64TransitionToManualReviewNeverAccepted()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(6001, "INV-MALFORMED-001"));
        store.SeedDocument(CreateInvoiceContext(6002, "INV-BADXML-002"));

        gateway.EnqueueSubmit(_ => new JoFotaraGatewayResponse(
            HttpStatusCode: 200,
            ReportedStatus: "REPORTED",
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: null,
            SafeMessage: "Malformed JSON envelope from gateway.",
            IsMalformedPayload: true));

        var malformedResult = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(6001),
            CancellationToken.None);

        Assert.False(malformedResult.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, malformedResult.Submission.Status);
        Assert.Equal(JoFotaraResponseVerifier.MalformedPayloadErrorCode, malformedResult.Submission.LastErrorCode);

        gateway.EnqueueSubmit(req => new JoFotaraGatewayResponse(
            HttpStatusCode: 200,
            ReportedStatus: "REPORTED",
            ReturnedInvoiceUuid: req.InvoiceUuid.ToString("D"),
            QrCode: "QR-BAD-XML",
            SignedInvoiceXmlBase64: "%%%NOT-VALID-BASE64%%%",
            ErrorCode: null,
            SafeMessage: null,
            IsMalformedPayload: false));

        var badBase64Result = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(6002),
            CancellationToken.None);

        Assert.False(badBase64Result.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, badBase64Result.Submission.Status);
        Assert.Equal(JoFotaraResponseVerifier.InvalidSignedXmlErrorCode, badBase64Result.Submission.LastErrorCode);
    }

    [Fact]
    public async Task ReadbackMismatchTransitionsToManualReviewWithReadbackMismatchCodeNeverAccepted()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(7001, "INV-MISMATCH-001"));

        var expectedUuid = Guid.Parse("77777777-1111-2222-3333-444444444444");
        var wrongUuid = Guid.Parse("99999999-aaaa-bbbb-cccc-dddddddddddd");

        gateway.EnqueueSubmit(_ => CreateVerifiedAcceptedResponse(wrongUuid, "QR-MISMATCH-7001"));

        var result = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(7001, InvoiceUuid: expectedUuid),
            CancellationToken.None);

        Assert.False(result.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.ManualReview, result.Submission.Status);
        Assert.Equal(JoFotaraResponseVerifier.ReadbackMismatchErrorCode, result.Submission.LastErrorCode);
        Assert.Null(result.Submission.AcceptedAtUtc);
        Assert.Null(result.Submission.QrCode);
    }

    [Fact]
    public async Task CredentialRotationUsesRotatedKeyForNewSubmissionsWithoutMutatingPriorAccepted()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service, credentialKey: "jofotara-cred-v1");
        store.SeedDocument(CreateInvoiceContext(8001, "INV-ROT-001"));
        store.SeedDocument(CreateInvoiceContext(8002, "INV-ROT-002"));

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-ROT-1"));
        var first = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(8001),
            CancellationToken.None);

        Assert.True(first.IsAccepted);
        Assert.Equal("jofotara-cred-v1", gateway.SubmittedRequests[0].CredentialKey);

        var rotatedConfig = await ConfigureSandboxAsync(service, credentialKey: "jofotara-cred-v2");
        Assert.Equal("jofotara-cred-v2", rotatedConfig.CredentialKey);

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-ROT-2"));
        var second = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(8002),
            CancellationToken.None);

        Assert.True(second.IsAccepted);
        Assert.Equal("jofotara-cred-v2", gateway.SubmittedRequests[1].CredentialKey);

        var firstReloaded = await service.GetSubmissionAsync(FullAccessActor, first.Submission.Id, CancellationToken.None);
        Assert.NotNull(firstReloaded);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, firstReloaded.Status);
        Assert.Equal(first.Submission.QrCode, firstReloaded.QrCode);
        Assert.Equal(first.Submission.SignedXmlSha256Hex, firstReloaded.SignedXmlSha256Hex);
        Assert.Equal(first.Submission.AcceptedAtUtc, firstReloaded.AcceptedAtUtc);
    }

    [Fact]
    public async Task OfflineQueueRecoveryDrainsRetrySubmissionToAcceptedWhenGatewayRecovers()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await ConfigureSandboxAsync(service);
        store.SeedDocument(CreateInvoiceContext(9001, "INV-OFFLINE-001"));

        gateway.EnqueueSubmit(_ => throw new HttpRequestException("Network unreachable."));

        var initial = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(9001),
            CancellationToken.None);

        Assert.False(initial.IsAccepted);
        Assert.Equal(EInvoiceSubmissionStatus.Retry, initial.Submission.Status);
        Assert.Equal(EInvoicingService.TransientTransportErrorCode, initial.Submission.LastErrorCode);

        gateway.EnqueueSubmit(req => CreateVerifiedAcceptedResponse(req.InvoiceUuid, "QR-RECOVERED-9001"));

        var drainedCount = await service.DrainOfflineQueueAsync(maxBatchSize: 10, CancellationToken.None);
        Assert.Equal(1, drainedCount);

        var recovered = await service.GetSubmissionAsync(FullAccessActor, initial.Submission.Id, CancellationToken.None);
        Assert.NotNull(recovered);
        Assert.Equal(EInvoiceSubmissionStatus.Accepted, recovered.Status);
        Assert.Equal("QR-RECOVERED-9001", recovered.QrCode);
        Assert.NotNull(recovered.SignedXmlSha256Hex);
        Assert.Equal(2, recovered.AttemptCount);
    }

    [Fact]
    public async Task ServerSidePermissionEnforcementDeniesAllOperationsWhenPermissionMissing()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        var viewEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.GetCompanyConfigAsync(NoPermissionsActor, CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, viewEx.ErrorCode);

        var configEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.UpsertCompanyConfigAsync(
                ViewOnlyActor,
                new UpsertEInvoiceCompanyConfigCommand(
                    "sandbox",
                    "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                    "cred-1",
                    true,
                    true,
                    null,
                    null,
                    null,
                    null),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, configEx.ErrorCode);

        var activateEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ActivateProductionAsync(
                ViewOnlyActor,
                new ActivateEInvoiceProductionCommand("ISTD-2026", DateTimeOffset.UtcNow, "PR-EINV-001", null),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, activateEx.ErrorCode);

        var submitEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.SubmitCustomerDocumentAsync(
                ViewOnlyActor,
                new SubmitCustomerDocumentEInvoiceCommand(1001),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, submitEx.ErrorCode);

        var reconcileEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ReconcileReadbackAsync(
                ViewOnlyActor,
                new ReconcileEInvoiceReadbackCommand(1),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, reconcileEx.ErrorCode);

        var resubmitEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ResubmitAsync(
                ViewOnlyActor,
                new ResubmitEInvoiceCommand(1),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, resubmitEx.ErrorCode);

        var getSubEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.GetSubmissionAsync(NoPermissionsActor, 1, CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, getSubEx.ErrorCode);

        var queueEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.GetQueuePageAsync(NoPermissionsActor, new EInvoiceQueueQuery(), CancellationToken.None));
        Assert.Equal(EInvoicingService.PermissionDeniedErrorCode, queueEx.ErrorCode);

        Assert.Empty(gateway.SubmittedRequests);
        Assert.Empty(gateway.ReadbackRequests);
    }

    [Fact]
    public async Task ProductionActivationGateFailsClosedWithoutSandboxVerificationIstdGuideAndProfessionalReview()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        await service.UpsertCompanyConfigAsync(
            FullAccessActor,
            new UpsertEInvoiceCompanyConfigCommand(
                EnvironmentKey: "production",
                EndpointUrl: "https://api.jofotara.gov.jo/api/v1/invoices",
                CredentialKey: "prod-cred-1",
                IsEnabled: true,
                IsSandboxVerified: false,
                IstdGuideReference: null,
                IstdGuideVerifiedOnUtc: null,
                ProfessionalReviewReference: null,
                ProfessionalReviewValidUntilUtc: null),
            CancellationToken.None);

        var sandboxEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ActivateProductionAsync(
                FullAccessActor,
                new ActivateEInvoiceProductionCommand("ISTD-GUIDE-v2", DateTimeOffset.UtcNow, "PR-EINV-2026-01", null),
                CancellationToken.None));
        Assert.Equal(EInvoiceActivationPolicy.SandboxNotVerifiedErrorCode, sandboxEx.ErrorCode);

        await ConfigureSandboxAsync(service, environmentKey: "production", endpointUrl: "https://api.jofotara.gov.jo/api/v1/invoices");

        var missingGuideEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ActivateProductionAsync(
                FullAccessActor,
                new ActivateEInvoiceProductionCommand("   ", DateTimeOffset.UtcNow, "PR-EINV-2026-01", null),
                CancellationToken.None));
        Assert.Equal(EInvoiceActivationPolicy.MissingIstdGuideReferenceErrorCode, missingGuideEx.ErrorCode);

        var missingPrEx = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.ActivateProductionAsync(
                FullAccessActor,
                new ActivateEInvoiceProductionCommand("ISTD-GUIDE-v2", DateTimeOffset.UtcNow, " ", null),
                CancellationToken.None));
        Assert.Equal(EInvoiceActivationPolicy.MissingProfessionalReviewReferenceErrorCode, missingPrEx.ErrorCode);

        var activated = await service.ActivateProductionAsync(
            FullAccessActor,
            new ActivateEInvoiceProductionCommand(
                "ISTD-GUIDE-v2",
                new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                "PR-EINV-2026-01",
                new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            CancellationToken.None);

        Assert.Equal(EInvoiceActivationState.ProductionActivated, activated.ActivationState);
        Assert.Equal("ISTD-GUIDE-v2", activated.IstdGuideReference);
        Assert.Equal("PR-EINV-2026-01", activated.ProfessionalReviewReference);
    }

    [Fact]
    public async Task ProductionDispatchFailsClosedWhenNotProductionActivated()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        var config = await service.UpsertCompanyConfigAsync(
            FullAccessActor,
            new UpsertEInvoiceCompanyConfigCommand(
                EnvironmentKey: "production",
                EndpointUrl: "https://backend.jofotara.gov.jo/core/invoices/",
                CredentialKey: "jofotara-prod-cred",
                IsEnabled: true,
                IsSandboxVerified: true,
                IstdGuideReference: "ISTD-GUIDE-v2",
                IstdGuideVerifiedOnUtc: new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                ProfessionalReviewReference: "PR-EINV-2026-01",
                ProfessionalReviewValidUntilUtc: new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            CancellationToken.None);

        Assert.Equal(EInvoiceActivationState.SandboxReady, config.ActivationState);

        store.SeedDocument(CreateInvoiceContext(7001, "INV-2026-7001"));

        var ex = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.SubmitCustomerDocumentAsync(
                FullAccessActor,
                new SubmitCustomerDocumentEInvoiceCommand(7001),
                CancellationToken.None));

        Assert.Equal(EInvoicingService.ProductionGateBlockedErrorCode, ex.ErrorCode);
        Assert.Empty(gateway.SubmittedRequests);
    }

    [Fact]
    public async Task ProductionDispatchAndQueueDrainFailClosedWhenProfessionalReviewIsExpired()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var clock = new ControllableTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        var service = new EInvoicingService(store, gateway, clock);

        await service.UpsertCompanyConfigAsync(
            FullAccessActor,
            new UpsertEInvoiceCompanyConfigCommand(
                EnvironmentKey: "production",
                EndpointUrl: "https://backend.jofotara.gov.jo/core/invoices/",
                CredentialKey: "jofotara-prod-cred",
                IsEnabled: true,
                IsSandboxVerified: true,
                IstdGuideReference: null,
                IstdGuideVerifiedOnUtc: null,
                ProfessionalReviewReference: null,
                ProfessionalReviewValidUntilUtc: null),
            CancellationToken.None);

        await service.ActivateProductionAsync(
            FullAccessActor,
            new ActivateEInvoiceProductionCommand(
                "ISTD-GUIDE-v2",
                new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                "PR-EINV-2026-01",
                new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)),
            CancellationToken.None);

        store.SeedDocument(CreateInvoiceContext(7002, "INV-2026-7002"));

        gateway.EnqueueSubmit(_ => new JoFotaraGatewayResponse(
            HttpStatusCode: 503,
            ReportedStatus: null,
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: "GATEWAY_UNAVAILABLE",
            SafeMessage: "Temporary outage",
            IsMalformedPayload: false));

        var queued = await service.SubmitCustomerDocumentAsync(
            FullAccessActor,
            new SubmitCustomerDocumentEInvoiceCommand(7002),
            CancellationToken.None);
        Assert.Equal(EInvoiceSubmissionStatus.Retry, queued.Submission.Status);
        Assert.Single(gateway.SubmittedRequests);

        // Advance clock past ProfessionalReviewValidUntilUtc
        clock.SetUtcNow(new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero));

        store.SeedDocument(CreateInvoiceContext(7003, "INV-2026-7003"));
        var ex = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.SubmitCustomerDocumentAsync(
                FullAccessActor,
                new SubmitCustomerDocumentEInvoiceCommand(7003),
                CancellationToken.None));
        Assert.Equal(EInvoicingService.ProductionGateBlockedErrorCode, ex.ErrorCode);

        var drained = await service.DrainOfflineQueueAsync(10, CancellationToken.None);
        Assert.Equal(0, drained);
        Assert.Single(gateway.SubmittedRequests);
    }

    [Fact]
    public async Task DisabledActivationStateBlocksSubmissionEvenWhenEnabled()
    {
        var store = new InMemoryEInvoicingStore();
        var gateway = new FakeJoFotaraGatewayClient();
        var service = new EInvoicingService(store, gateway);

        var config = await service.UpsertCompanyConfigAsync(
            FullAccessActor,
            new UpsertEInvoiceCompanyConfigCommand(
                EnvironmentKey: "sandbox",
                EndpointUrl: "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                CredentialKey: "jofotara-sandbox-cred",
                IsEnabled: true,
                IsSandboxVerified: false,
                IstdGuideReference: null,
                IstdGuideVerifiedOnUtc: null,
                ProfessionalReviewReference: null,
                ProfessionalReviewValidUntilUtc: null),
            CancellationToken.None);

        Assert.Equal(EInvoiceActivationState.Disabled, config.ActivationState);

        store.SeedDocument(CreateInvoiceContext(7004, "INV-2026-7004"));

        var ex = await Assert.ThrowsAsync<EInvoicingDomainException>(() =>
            service.SubmitCustomerDocumentAsync(
                FullAccessActor,
                new SubmitCustomerDocumentEInvoiceCommand(7004),
                CancellationToken.None));

        Assert.Equal(EInvoicingService.ConfigNotActivatedErrorCode, ex.ErrorCode);
        Assert.Empty(gateway.SubmittedRequests);
    }

    private sealed class ControllableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private static Task<EInvoiceCompanyConfigView> ConfigureSandboxAsync(
        EInvoicingService service,
        string credentialKey = "jofotara-sandbox-cred",
        string environmentKey = "sandbox",
        string endpointUrl = "https://sandbox.jofotara.gov.jo/api/v1/invoices") =>
        service.UpsertCompanyConfigAsync(
            FullAccessActor,
            new UpsertEInvoiceCompanyConfigCommand(
                EnvironmentKey: environmentKey,
                EndpointUrl: endpointUrl,
                CredentialKey: credentialKey,
                IsEnabled: true,
                IsSandboxVerified: true,
                IstdGuideReference: null,
                IstdGuideVerifiedOnUtc: null,
                ProfessionalReviewReference: null,
                ProfessionalReviewValidUntilUtc: null),
            CancellationToken.None);

    private static EInvoiceDocumentContext CreateInvoiceContext(
        long customerDocumentId,
        string documentNumber,
        TaxPricingBasis pricingBasis = TaxPricingBasis.Exclusive,
        IReadOnlyList<EInvoiceDocumentLineData>? lines = null) =>
        new(
            CompanyId: CompanyId,
            CustomerDocumentId: customerDocumentId,
            DocumentNumber: documentNumber,
            DocumentDate: new DateOnly(2026, 6, 15),
            CurrencyCode: "JOD",
            DocumentKind: (byte)CustomerDocumentKind.Invoice,
            Settlement: (byte)CustomerDocumentSettlement.Credit,
            PricingBasis: (byte)pricingBasis,
            Status: (byte)CustomerDocumentStatus.Posted,
            GrossAmount: 116.000m,
            OriginalCustomerDocumentId: null,
            OriginalDocumentNumber: null,
            OriginalInvoiceUuid: null,
            Seller: CreateSeller(),
            Buyer: CreateBuyer(),
            Lines: lines ??
            [
                new EInvoiceDocumentLineData(
                    LineNo: 1,
                    Description: "Standard Item",
                    Quantity: 2m,
                    UnitPrice: 50.000m,
                    Amount: 100.000m,
                    TaxCodeId: 1,
                    TaxRatePercent: 16m,
                    TaxCategory: JoFotaraTaxCategoryCode.Standard,
                    ExemptionReasonCode: null,
                    ExemptionReasonText: null)
            ]);

    private static EInvoiceDocumentContext CreateCreditNoteContext(
        long customerDocumentId,
        string documentNumber,
        long originalCustomerDocumentId,
        string originalDocumentNumber,
        Guid originalInvoiceUuid) =>
        new(
            CompanyId: CompanyId,
            CustomerDocumentId: customerDocumentId,
            DocumentNumber: documentNumber,
            DocumentDate: new DateOnly(2026, 6, 16),
            CurrencyCode: "JOD",
            DocumentKind: (byte)CustomerDocumentKind.CreditNote,
            Settlement: (byte)CustomerDocumentSettlement.Credit,
            PricingBasis: (byte)TaxPricingBasis.Exclusive,
            Status: (byte)CustomerDocumentStatus.Posted,
            GrossAmount: 58.000m,
            OriginalCustomerDocumentId: originalCustomerDocumentId,
            OriginalDocumentNumber: originalDocumentNumber,
            OriginalInvoiceUuid: originalInvoiceUuid,
            Seller: CreateSeller(),
            Buyer: CreateBuyer(),
            Lines:
            [
                new EInvoiceDocumentLineData(
                    LineNo: 1,
                    Description: "Returned Item",
                    Quantity: 1m,
                    UnitPrice: 50.000m,
                    Amount: 50.000m,
                    TaxCodeId: 1,
                    TaxRatePercent: 16m,
                    TaxCategory: JoFotaraTaxCategoryCode.Standard,
                    ExemptionReasonCode: null,
                    ExemptionReasonText: null)
            ]);

    private static JoFotaraSellerProfile CreateSeller() =>
        new(
            TaxRegistrationNo: "12345678",
            ActivityNumber: "ACT-001",
            LegalName: "Amman Trading LLC",
            City: "Amman",
            PostalCode: "11181",
            Governorate: "JO-AM",
            CountryCode: "JO",
            TaxpayerRegime: JoFotaraTaxpayerRegime.GeneralSalesTax);

    private static JoFotaraBuyerProfile CreateBuyer() =>
        new(
            Name: "Jordan Industrial Co.",
            IdentifierScheme: JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber,
            IdentifierValue: "87654321",
            City: "Amman",
            PostalCode: "11183",
            Governorate: "JO-AM",
            CountryCode: "JO");

    private static JoFotaraGatewayResponse CreateVerifiedAcceptedResponse(Guid invoiceUuid, string qrCode)
    {
        var signedXml =
            $"<Invoice xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" " +
            $"xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\">" +
            $"<cbc:UUID>{invoiceUuid:D}</cbc:UUID></Invoice>";
        var signedBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(signedXml));

        return new JoFotaraGatewayResponse(
            HttpStatusCode: 200,
            ReportedStatus: "REPORTED",
            ReturnedInvoiceUuid: invoiceUuid.ToString("D"),
            QrCode: qrCode,
            SignedInvoiceXmlBase64: signedBase64,
            ErrorCode: null,
            SafeMessage: "Accepted by JoFotara.",
            IsMalformedPayload: false);
    }

    private static XDocument DecodeXml(string base64Xml)
    {
        var xml = Encoding.UTF8.GetString(Convert.FromBase64String(base64Xml));
        return XDocument.Parse(xml);
    }

    private sealed class InMemoryEInvoicingStore : IEInvoicingStore
    {
        private readonly Dictionary<long, EInvoiceCompanyConfigurationRecord> _configs = [];
        private readonly Dictionary<long, EInvoiceSubmissionRecord> _submissions = [];
        private readonly Dictionary<(long CompanyId, long CustomerDocumentId), EInvoiceDocumentContext> _documents = [];
        private readonly Dictionary<long, List<EInvoiceSubmissionStatus>> _statusHistory = [];
        private long _nextConfigId = 1;
        private long _nextSubmissionId = 1;

        public int SubmissionCount => _submissions.Count;

        public void SeedDocument(EInvoiceDocumentContext context) =>
            _documents[(context.CompanyId, context.CustomerDocumentId)] = context;

        public List<EInvoiceSubmissionStatus> GetStatusHistory(long submissionId) =>
            _statusHistory.TryGetValue(submissionId, out var list) ? list : [];

        public Task<EInvoiceCompanyConfigurationRecord?> GetCompanyConfigAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult(_configs.TryGetValue(companyId, out var config) ? CloneConfig(config) : null);

        public Task<EInvoiceCompanyConfigurationRecord> UpsertCompanyConfigAsync(
            EInvoiceCompanyConfigurationRecord record,
            CancellationToken cancellationToken)
        {
            var copy = CloneConfig(record);
            if (copy.Id == 0)
            {
                copy.Id = _nextConfigId++;
            }

            _configs[copy.CompanyId] = copy;
            return Task.FromResult(CloneConfig(copy));
        }

        public Task<EInvoiceSubmissionRecord?> GetSubmissionByIdAsync(long companyId, long submissionId, CancellationToken cancellationToken) =>
            Task.FromResult(
                _submissions.TryGetValue(submissionId, out var record) && record.CompanyId == companyId
                    ? CloneSubmission(record)
                    : null);

        public Task<EInvoiceSubmissionRecord?> GetAcceptedSubmissionForDocumentAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            var match = _submissions.Values.FirstOrDefault(s =>
                s.CompanyId == companyId &&
                s.CustomerDocumentId == customerDocumentId &&
                (EInvoiceSubmissionStatus)s.Status == EInvoiceSubmissionStatus.Accepted);
            return Task.FromResult(match is null ? null : CloneSubmission(match));
        }

        public Task<EInvoiceSubmissionRecord?> GetLatestSubmissionForDocumentAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            var match = _submissions.Values
                .Where(s => s.CompanyId == companyId && s.CustomerDocumentId == customerDocumentId)
                .OrderByDescending(s => s.Id)
                .FirstOrDefault();
            return Task.FromResult(match is null ? null : CloneSubmission(match));
        }

        public Task<(IReadOnlyList<EInvoiceSubmissionRecord> Items, int TotalCount)> GetQueuePageAsync(
            long companyId,
            EInvoiceQueueQuery query,
            CancellationToken cancellationToken)
        {
            var filtered = _submissions.Values
                .Where(s => s.CompanyId == companyId)
                .Where(s => query.Status is null || (EInvoiceSubmissionStatus)s.Status == query.Status.Value)
                .Where(s => query.CustomerDocumentId is null || s.CustomerDocumentId == query.CustomerDocumentId.Value)
                .OrderByDescending(s => s.Id)
                .ToList();

            var pageItems = filtered
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(CloneSubmission)
                .ToArray();

            return Task.FromResult<(IReadOnlyList<EInvoiceSubmissionRecord>, int)>((pageItems, filtered.Count));
        }

        public Task<IReadOnlyList<EInvoiceSubmissionRecord>> GetDueSubmissionsAsync(int maxBatchSize, CancellationToken cancellationToken)
        {
            var due = _submissions.Values
                .Where(s => (EInvoiceSubmissionStatus)s.Status is EInvoiceSubmissionStatus.Pending or EInvoiceSubmissionStatus.Retry)
                .OrderBy(s => s.Id)
                .Take(maxBatchSize)
                .Select(CloneSubmission)
                .ToArray();
            return Task.FromResult<IReadOnlyList<EInvoiceSubmissionRecord>>(due);
        }

        public Task<EInvoiceSubmissionRecord> CreateSubmissionAsync(
            EInvoiceSubmissionRecord record,
            CancellationToken cancellationToken)
        {
            var copy = CloneSubmission(record);
            copy.Id = _nextSubmissionId++;
            _submissions[copy.Id] = copy;
            _statusHistory[copy.Id] = [(EInvoiceSubmissionStatus)copy.Status];
            return Task.FromResult(CloneSubmission(copy));
        }

        public Task<EInvoiceSubmissionRecord> UpdateSubmissionAsync(
            EInvoiceSubmissionRecord record,
            CancellationToken cancellationToken)
        {
            var copy = CloneSubmission(record);
            _submissions[copy.Id] = copy;
            if (!_statusHistory.TryGetValue(copy.Id, out var history))
            {
                history = [];
                _statusHistory[copy.Id] = history;
            }

            history.Add((EInvoiceSubmissionStatus)copy.Status);
            return Task.FromResult(CloneSubmission(copy));
        }

        public Task<EInvoiceDocumentContext?> LoadCustomerDocumentContextAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken) =>
            Task.FromResult(_documents.TryGetValue((companyId, customerDocumentId), out var context) ? context : null);

        private static EInvoiceCompanyConfigurationRecord CloneConfig(EInvoiceCompanyConfigurationRecord src) =>
            new()
            {
                Id = src.Id,
                CompanyId = src.CompanyId,
                EnvironmentKey = src.EnvironmentKey,
                EndpointUrl = src.EndpointUrl,
                CredentialKey = src.CredentialKey,
                IsEnabled = src.IsEnabled,
                IsSandboxVerified = src.IsSandboxVerified,
                IstdGuideReference = src.IstdGuideReference,
                IstdGuideVerifiedOnUtc = src.IstdGuideVerifiedOnUtc,
                ProfessionalReviewReference = src.ProfessionalReviewReference,
                ProfessionalReviewValidUntilUtc = src.ProfessionalReviewValidUntilUtc,
                ActivationState = src.ActivationState,
                UpdatedAtUtc = src.UpdatedAtUtc,
                UpdatedByUserId = src.UpdatedByUserId,
                RowVersion = [.. src.RowVersion]
            };

        private static EInvoiceSubmissionRecord CloneSubmission(EInvoiceSubmissionRecord src) =>
            new()
            {
                Id = src.Id,
                CompanyId = src.CompanyId,
                CustomerDocumentId = src.CustomerDocumentId,
                OutboxMessageId = src.OutboxMessageId,
                InvoiceUuid = src.InvoiceUuid,
                DocumentTypeCode = src.DocumentTypeCode,
                SubtypeCode = src.SubtypeCode,
                Status = src.Status,
                PayloadSha256Hex = src.PayloadSha256Hex,
                CreditNoteReason = src.CreditNoteReason,
                OriginalInvoiceUuid = src.OriginalInvoiceUuid,
                QrCode = src.QrCode,
                SignedXmlSha256Hex = src.SignedXmlSha256Hex,
                SignedXmlEvidenceId = src.SignedXmlEvidenceId,
                LastHttpStatusCode = src.LastHttpStatusCode,
                LastErrorCode = src.LastErrorCode,
                LastSafeMessage = src.LastSafeMessage,
                AttemptCount = src.AttemptCount,
                SubmittedAtUtc = src.SubmittedAtUtc,
                AcceptedAtUtc = src.AcceptedAtUtc,
                CreatedAtUtc = src.CreatedAtUtc,
                UpdatedAtUtc = src.UpdatedAtUtc,
                RowVersion = [.. src.RowVersion]
            };
    }

    private sealed class FakeJoFotaraGatewayClient : IJoFotaraGatewayClient
    {
        private readonly Queue<Func<JoFotaraGatewayRequest, JoFotaraGatewayResponse>> _submitHandlers = new();
        private readonly Queue<Func<JoFotaraGatewayRequest, JoFotaraGatewayResponse>> _readbackHandlers = new();

        public List<JoFotaraGatewayRequest> SubmittedRequests { get; } = [];
        public List<JoFotaraGatewayRequest> ReadbackRequests { get; } = [];

        public void EnqueueSubmit(Func<JoFotaraGatewayRequest, JoFotaraGatewayResponse> handler) =>
            _submitHandlers.Enqueue(handler);

        public void EnqueueReadback(Func<JoFotaraGatewayRequest, JoFotaraGatewayResponse> handler) =>
            _readbackHandlers.Enqueue(handler);

        public Task<JoFotaraGatewayResponse> SubmitAsync(
            JoFotaraGatewayRequest request,
            CancellationToken cancellationToken)
        {
            SubmittedRequests.Add(request);
            if (_submitHandlers.Count == 0)
            {
                throw new InvalidOperationException("No fake submit handler was queued.");
            }

            return Task.FromResult(_submitHandlers.Dequeue()(request));
        }

        public Task<JoFotaraGatewayResponse> ReadbackAsync(
            JoFotaraGatewayRequest request,
            CancellationToken cancellationToken)
        {
            ReadbackRequests.Add(request);
            if (_readbackHandlers.Count == 0)
            {
                throw new InvalidOperationException("No fake readback handler was queued.");
            }

            return Task.FromResult(_readbackHandlers.Dequeue()(request));
        }
    }
}
