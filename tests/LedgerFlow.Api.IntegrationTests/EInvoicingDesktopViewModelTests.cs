using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class EInvoicingDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task EInvoicingApiClientCoversConfigSubmissionsReadbackResubmitAndErrorParsing()
    {
        var token = TestContext.Current.CancellationToken;
        var config = CreateConfigResponse();
        var submission = CreateSubmissionResponse(101, 501, "Accepted");
        var page = new EInvoiceSubmissionPageResponse([submission], 1, 2, 25);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/einvoicing/config", config),
            2 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            3 => CreateProblemResponse(HttpStatusCode.Forbidden, """{"code":"EINV_PERMISSION_DENIED"}"""),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/einvoicing/submissions?page=1&pageSize=50", page),
            5 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/einvoicing/submissions?page=2&pageSize=25&status=Retry&customerDocumentId=501",
                page),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/einvoicing/submissions", submission),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/einvoicing/submissions/101/readback", submission),
            8 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/einvoicing/submissions/101/readback", submission),
            9 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/einvoicing/submissions/101/resubmit", submission),
            10 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/einvoicing/submissions/101/resubmit", submission),
            11 => AssertRequestAndJsonAsync(request, HttpMethod.Put, "/api/v1/einvoicing/config", config),
            12 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new EInvoicingApiClient(http);

        client.SetAccessToken("  jwt-einv-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-einv-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken("   ");
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-einv-token");
        Assert.Equal(config, await client.GetConfigAsync(token));
        Assert.Null(await client.GetConfigAsync(token));

        var forbidden = await Assert.ThrowsAsync<EInvoicingApiException>(() => client.GetConfigAsync(token));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("EINV_PERMISSION_DENIED", forbidden.ProblemCode);
        Assert.Contains("403", forbidden.Message, StringComparison.Ordinal);

        var defaultPage = await client.GetSubmissionsAsync(cancellationToken: token);
        Assert.Equal(1, defaultPage.TotalCount);

        var filteredPage = await client.GetSubmissionsAsync(
            status: " Retry ",
            customerDocumentId: 501,
            page: 2,
            pageSize: 25,
            cancellationToken: token);
        Assert.Single(filteredPage.Items);

        await Assert.ThrowsAsync<ArgumentNullException>(() => client.SubmitDocumentAsync(null!, token));
        Assert.Equal(submission, await client.SubmitDocumentAsync(new SubmitEInvoiceRequest(501, "Correction", "Sandbox"), token));

        Assert.Equal(submission, await client.ReconcileReadbackAsync(101, cancellationToken: token));
        Assert.Equal(submission, await client.ReconcileReadbackAsync(101, new ReconcileEInvoiceReadbackRequest("Sandbox"), token));

        Assert.Equal(submission, await client.ResubmitAsync(101, cancellationToken: token));
        Assert.Equal(submission, await client.ResubmitAsync(101, new ResubmitEInvoiceRequest("Fixed", "Sandbox"), token));

        await Assert.ThrowsAsync<ArgumentNullException>(() => client.UpsertConfigAsync(null!, token));
        Assert.Equal(
            config,
            await client.UpsertConfigAsync(
                new UpsertEInvoiceCompanyConfigRequest(
                    "Sandbox",
                    "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                    "jofotara-sandbox",
                    true,
                    true),
                token));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetConfigAsync(token));

        Assert.Null(new EInvoicingApiException(HttpStatusCode.BadRequest, """{"title":"No code"}""").ProblemCode);
        Assert.Null(new EInvoicingApiException(HttpStatusCode.InternalServerError, "not-json").ProblemCode);
    }

    [Fact]
    public async Task DashboardViewModelRefreshSubmitReadbackAndResubmitUpdateStateAndSelection()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var initial = CreateSubmissionResponse(101, 501, "Retry");
        var submitted = CreateSubmissionResponse(102, 502, "Pending");
        var afterReadback = submitted with { Status = "Accepted", AttemptCount = 2 };
        var afterResubmit = initial with { Status = "Accepted", AttemptCount = 3 };

        var client = new RecordingEInvoicingApiClient
        {
            QueueItems = [initial],
            TotalCount = 1,
            NextSubmitResponse = submitted,
            NextReadbackResponse = afterReadback,
            NextResubmitResponse = afterResubmit
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new EInvoicingDashboardViewModel(client, localization);

        Assert.False(viewModel.ReadbackSelectedCommand.CanExecute(null));
        Assert.False(viewModel.ResubmitSelectedCommand.CanExecute(null));
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
        Assert.True(viewModel.SubmitDocumentCommand.CanExecute(null));

        viewModel.StatusFilter = " Retry ";
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Retry", client.LastStatusFilter);
        Assert.Single(viewModel.Submissions);
        Assert.Null(viewModel.SelectedSubmission);
        Assert.False(viewModel.IsBusy);

        // Preserve selection on refresh when still present
        viewModel.SelectedSubmission = initial;
        Assert.True(viewModel.ReadbackSelectedCommand.CanExecute(null));
        Assert.True(viewModel.ResubmitSelectedCommand.CanExecute(null));

        await viewModel.RefreshAsync(token);
        Assert.Equal(101, viewModel.SelectedSubmission?.Id);

        // Submit new document
        viewModel.CustomerDocumentIdInput = " 502 ";
        viewModel.CreditNoteReasonInput = " Price adjustment ";
        await viewModel.SubmitDocumentCommand.ExecuteAsync(null);
        Assert.NotNull(client.LastSubmitRequest);
        Assert.Equal(502, client.LastSubmitRequest.CustomerDocumentId);
        Assert.Equal("Price adjustment", client.LastSubmitRequest.CreditNoteReason);
        Assert.Equal(2, viewModel.Submissions.Count);
        Assert.Equal(102, viewModel.Submissions[0].Id);
        Assert.Equal(102, viewModel.SelectedSubmission?.Id);

        // Readback selected submission updates in-place
        await viewModel.ReadbackSelectedCommand.ExecuteAsync(null);
        Assert.Equal(102, client.LastReadbackId);
        Assert.Equal("Accepted", viewModel.SelectedSubmission?.Status);
        Assert.Equal("Accepted", viewModel.Submissions[0].Status);

        // Resubmit selected submission updates in-place
        viewModel.SelectedSubmission = initial;
        viewModel.CreditNoteReasonInput = " Corrected buyer TIN ";
        await viewModel.ResubmitSelectedCommand.ExecuteAsync(null);
        Assert.Equal(101, client.LastResubmitId);
        Assert.Equal("Corrected buyer TIN", client.LastResubmitRequest?.CreditNoteReason);
        Assert.Equal("Accepted", viewModel.SelectedSubmission?.Status);
        Assert.Equal(2, viewModel.Submissions.Count);

        // Culture switching re-renders status message in Arabic and back to English
        var englishStatus = viewModel.StatusMessage;
        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);
        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);
    }

    [Fact]
    public async Task DashboardViewModelHandlesInvalidInputsSelectionGuardsErrorsAndBusyState()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingEInvoicingApiClient();
        var viewModel = new EInvoicingDashboardViewModel(client, new LocalizationService("en-US"));

        // Invalid document IDs
        foreach (var invalid in new[] { "", "   ", "abc", "0", "-5" })
        {
            viewModel.CustomerDocumentIdInput = invalid;
            await viewModel.SubmitDocumentAsync(token);
            Assert.Null(client.LastSubmitRequest);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        }

        // Readback & Resubmit without selection
        await viewModel.ReadbackSelectedAsync(token);
        Assert.Null(client.LastReadbackId);
        await viewModel.ResubmitSelectedAsync(token);
        Assert.Null(client.LastResubmitId);

        // API exception with problem code
        client.NextException = new EInvoicingApiException(HttpStatusCode.Conflict, """{"code":"EINV_ALREADY_ACCEPTED"}""");
        await viewModel.RefreshAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("EINV_ALREADY_ACCEPTED", viewModel.StatusMessage, StringComparison.Ordinal);

        // API exception without problem code falls back to "-"
        client.NextException = new EInvoicingApiException(HttpStatusCode.BadGateway, "gateway-down");
        viewModel.CustomerDocumentIdInput = "501";
        await viewModel.SubmitDocumentAsync(token);
        Assert.Contains("502", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("-", viewModel.StatusMessage, StringComparison.Ordinal);

        // Unexpected exception on Readback and Resubmit
        var submission = CreateSubmissionResponse(101, 501, "Rejected");
        viewModel.Submissions.Add(submission);
        viewModel.SelectedSubmission = submission;

        client.NextException = new InvalidOperationException("Boom");
        await viewModel.ReadbackSelectedAsync(token);
        Assert.False(viewModel.IsBusy);

        client.NextException = new EInvoicingApiException(HttpStatusCode.UnprocessableEntity, """{"code":"EINV_INVALID"}""");
        await viewModel.ResubmitSelectedAsync(token);
        Assert.Contains("422", viewModel.StatusMessage, StringComparison.Ordinal);

        client.NextException = new InvalidOperationException("Boom");
        await viewModel.ResubmitSelectedAsync(token);
        Assert.False(viewModel.IsBusy);

        client.NextException = new InvalidOperationException("Boom");
        await viewModel.RefreshAsync(token);
        Assert.False(viewModel.IsBusy);

        client.NextException = new InvalidOperationException("Boom");
        await viewModel.SubmitDocumentAsync(token);
        Assert.False(viewModel.IsBusy);

        client.NextException = new EInvoicingApiException(HttpStatusCode.UnprocessableEntity, """{"code":"EINV_READBACK"}""");
        await viewModel.ReadbackSelectedAsync(token);
        Assert.Contains("EINV_READBACK", viewModel.StatusMessage, StringComparison.Ordinal);

        // IsBusy guard prevents re-entrant calls
        client.NextException = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BlockingGate = gate;

        var inFlight = viewModel.RefreshAsync(token);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.RefreshCommand.CanExecute(null));
        Assert.False(viewModel.SubmitDocumentCommand.CanExecute(null));
        Assert.False(viewModel.ReadbackSelectedCommand.CanExecute(null));
        Assert.False(viewModel.ResubmitSelectedCommand.CanExecute(null));

        var callCountWhileBusy = client.GetSubmissionsCalls;
        await viewModel.RefreshAsync(token);
        await viewModel.SubmitDocumentAsync(token);
        await viewModel.ReadbackSelectedAsync(token);
        await viewModel.ResubmitSelectedAsync(token);
        Assert.Equal(callCountWhileBusy, client.GetSubmissionsCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task DashboardViewModelLoadsValidatesAndSavesJoFotaraConfiguration()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var savedConfig = CreateConfigResponse();
        var client = new RecordingEInvoicingApiClient
        {
            CurrentConfig = null,
            NextUpsertConfigResponse = savedConfig
        };
        var viewModel = new EInvoicingDashboardViewModel(client, new LocalizationService("en-US"));

        // When no config exists on server
        await viewModel.LoadConfigCommand.ExecuteAsync(null);
        Assert.Equal(string.Empty, viewModel.ConfigActivationState);

        // Validation blocks saving when required fields are blank
        viewModel.ConfigEnvironmentKey = "Sandbox";
        viewModel.ConfigEndpointUrl = "   ";
        viewModel.ConfigCredentialKey = "jofotara-sandbox";
        await viewModel.SaveConfigCommand.ExecuteAsync(null);
        Assert.Null(client.LastUpsertConfigRequest);

        // Valid save sends trimmed PUT request and updates state
        viewModel.ConfigEnvironmentKey = " Sandbox ";
        viewModel.ConfigEndpointUrl = " https://sandbox.jofotara.gov.jo/api/v1/invoices ";
        viewModel.ConfigCredentialKey = " jofotara-sandbox ";
        viewModel.ConfigIsEnabled = true;
        viewModel.ConfigIsSandboxVerified = true;
        await viewModel.SaveConfigCommand.ExecuteAsync(null);

        Assert.NotNull(client.LastUpsertConfigRequest);
        Assert.Equal("Sandbox", client.LastUpsertConfigRequest.EnvironmentKey);
        Assert.Equal("https://sandbox.jofotara.gov.jo/api/v1/invoices", client.LastUpsertConfigRequest.EndpointUrl);
        Assert.Equal("jofotara-sandbox", client.LastUpsertConfigRequest.CredentialKey);
        Assert.True(client.LastUpsertConfigRequest.IsEnabled);
        Assert.True(client.LastUpsertConfigRequest.IsSandboxVerified);
        Assert.Equal("SandboxReady", viewModel.ConfigActivationState);

        // Load populated config updates all fields
        client.CurrentConfig = savedConfig with
        {
            EnvironmentKey = "Production",
            EndpointUrl = "https://backend.jofotara.gov.jo/core/invoices/",
            CredentialKey = "jofotara-prod",
            IsEnabled = true,
            IsSandboxVerified = true,
            ActivationState = "ProductionActivated"
        };
        await viewModel.LoadConfigAsync(token);
        Assert.Equal("Production", viewModel.ConfigEnvironmentKey);
        Assert.Equal("https://backend.jofotara.gov.jo/core/invoices/", viewModel.ConfigEndpointUrl);
        Assert.Equal("jofotara-prod", viewModel.ConfigCredentialKey);
        Assert.Equal("ProductionActivated", viewModel.ConfigActivationState);

        // API error handling on SaveConfigAsync
        client.NextException = new EInvoicingApiException(HttpStatusCode.UnprocessableEntity, """{"code":"EINV_INVALID_ENDPOINT"}""");
        await viewModel.SaveConfigAsync(token);
        Assert.Contains("422", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("EINV_INVALID_ENDPOINT", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private static EInvoiceCompanyConfigResponse CreateConfigResponse() =>
        new(
            Id: 10,
            CompanyId: 1,
            EnvironmentKey: "Sandbox",
            EndpointUrl: "https://sandbox.jofotara.gov.jo/api/v1/invoices",
            CredentialKey: "jofotara-sandbox",
            IsEnabled: true,
            IsSandboxVerified: true,
            IstdGuideReference: "ISTD-2026",
            IstdGuideVerifiedOnUtc: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            ProfessionalReviewReference: "CPA-2026",
            ProfessionalReviewValidUntilUtc: new DateTimeOffset(2027, 12, 1, 0, 0, 0, TimeSpan.Zero),
            ActivationState: "SandboxReady",
            UpdatedAtUtc: new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
            RowVersion: string.Empty);

    private static EInvoiceSubmissionResponse CreateSubmissionResponse(long id, long docId, string status) =>
        new(
            Id: id,
            CompanyId: 1,
            CustomerDocumentId: docId,
            OutboxMessageId: null,
            InvoiceUuid: Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"),
            DocumentTypeCode: 388,
            SubtypeCode: "012",
            Status: status,
            PayloadSha256Hex: new string('a', 64),
            CreditNoteReason: null,
            OriginalInvoiceUuid: null,
            QrCode: "QR-SAMPLE",
            SignedXmlSha256Hex: new string('b', 64),
            LastHttpStatusCode: 200,
            LastErrorCode: null,
            LastSafeMessage: "OK",
            AttemptCount: 1,
            SubmittedAtUtc: new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
            AcceptedAtUtc: status == "Accepted" ? new DateTimeOffset(2026, 12, 15, 10, 0, 1, TimeSpan.Zero) : null,
            CreatedAtUtc: new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
            UpdatedAtUtc: new DateTimeOffset(2026, 12, 15, 10, 0, 1, TimeSpan.Zero),
            RowVersion: string.Empty);

    private static Task<HttpResponseMessage> AssertRequestAndJsonAsync<T>(
        HttpRequestMessage request,
        HttpMethod expectedMethod,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedMethod, request.Method);
        Assert.Equal(expectedPathAndQuery, request.RequestUri?.PathAndQuery);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload, options: WebJsonOptions)
        });
    }

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string json) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            return responder(request, call, cancellationToken);
        }
    }

    private sealed class RecordingEInvoicingApiClient : IEInvoicingApiClient
    {
        public IReadOnlyList<EInvoiceSubmissionResponse> QueueItems { get; set; } = [];
        public int TotalCount { get; set; }
        public EInvoiceCompanyConfigResponse? CurrentConfig { get; set; }
        public EInvoiceCompanyConfigResponse? NextUpsertConfigResponse { get; set; }
        public EInvoiceSubmissionResponse? NextSubmitResponse { get; set; }
        public EInvoiceSubmissionResponse? NextReadbackResponse { get; set; }
        public EInvoiceSubmissionResponse? NextResubmitResponse { get; set; }
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int GetSubmissionsCalls { get; private set; }
        public string? LastStatusFilter { get; private set; }
        public UpsertEInvoiceCompanyConfigRequest? LastUpsertConfigRequest { get; private set; }
        public SubmitEInvoiceRequest? LastSubmitRequest { get; private set; }
        public long? LastReadbackId { get; private set; }
        public long? LastResubmitId { get; private set; }
        public ResubmitEInvoiceRequest? LastResubmitRequest { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<EInvoiceCompanyConfigResponse?> GetConfigAsync(CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CurrentConfig);
        }

        public Task<EInvoiceCompanyConfigResponse> UpsertConfigAsync(
            UpsertEInvoiceCompanyConfigRequest request,
            CancellationToken cancellationToken = default)
        {
            LastUpsertConfigRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(NextUpsertConfigResponse ?? CreateConfigResponse());
        }

        public async Task<EInvoiceSubmissionPageResponse> GetSubmissionsAsync(
            string? status = null,
            long? customerDocumentId = null,
            int page = 1,
            int pageSize = 50,
            CancellationToken cancellationToken = default)
        {
            GetSubmissionsCalls++;
            LastStatusFilter = status;
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }

            return new EInvoiceSubmissionPageResponse(QueueItems, TotalCount, page, pageSize);
        }

        public Task<EInvoiceSubmissionResponse> SubmitDocumentAsync(
            SubmitEInvoiceRequest request,
            CancellationToken cancellationToken = default)
        {
            LastSubmitRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(NextSubmitResponse ?? CreateSubmissionResponse(1, request.CustomerDocumentId, "Accepted"));
        }

        public Task<EInvoiceSubmissionResponse> ReconcileReadbackAsync(
            long submissionId,
            ReconcileEInvoiceReadbackRequest? request = null,
            CancellationToken cancellationToken = default)
        {
            LastReadbackId = submissionId;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(NextReadbackResponse ?? CreateSubmissionResponse(submissionId, 501, "Accepted"));
        }

        public Task<EInvoiceSubmissionResponse> ResubmitAsync(
            long submissionId,
            ResubmitEInvoiceRequest? request = null,
            CancellationToken cancellationToken = default)
        {
            LastResubmitId = submissionId;
            LastResubmitRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(NextResubmitResponse ?? CreateSubmissionResponse(submissionId, 501, "Accepted"));
        }
    }
}
