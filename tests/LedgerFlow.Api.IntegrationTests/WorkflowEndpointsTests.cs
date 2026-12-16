using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class WorkflowEndpointsTests : IClassFixture<WorkflowTestWebApplicationFactory>
{
    private const string PayloadHash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly WorkflowTestWebApplicationFactory _factory;

    public WorkflowEndpointsTests(WorkflowTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MakerCanSubmitAndIndependentCheckerCanApprove()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var maker = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using var submit = await maker.PostAsJsonAsync(
            "/api/v1/workflows",
            new SubmitWorkflowRequest(
                "manual-journal",
                "ManualJournal",
                900,
                250.000m,
                1,
                PayloadHash),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, submit.StatusCode);

        var workflow = await submit.Content.ReadFromJsonAsync<WorkflowResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Workflow submit response was empty.");
        Assert.Equal("Submitted", workflow.State);

        using var checker = await AuthenticatedClientAsync(
            "workflow-checker",
            "Checker-Workflow-2026!",
            cancellationToken);
        using var approve = await checker.PostAsJsonAsync(
            $"/api/v1/workflows/{workflow.Id}/decision",
            new DecideWorkflowRequest(
                "Approve",
                workflow.PayloadVersion,
                workflow.PayloadHash,
                workflow.RowVersion,
                null),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var approved = await approve.Content.ReadFromJsonAsync<WorkflowResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Workflow decision response was empty.");
        Assert.Equal("Approved", approved.State);
        Assert.Equal(15, approved.Steps.Single().DecidedByUserId);
    }

    [Fact]
    public async Task WorkflowAdministrationRequiresDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var forbidden = await limited.GetAsync(
            "/api/v1/workflow-administration/policies",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var administrator = await AuthenticatedClientAsync(
            "security-admin",
            "Admin-Security-2026!",
            cancellationToken);
        using var create = await administrator.PostAsJsonAsync(
            "/api/v1/workflow-administration/policies",
            new CreateWorkflowPolicyRequest(
                "supplier-create",
                "SupplierParty",
                true,
                DateTime.UtcNow.AddMinutes(-5),
                null,
                [
                    new WorkflowThresholdRouteRequest(
                        0m,
                        null,
                        [
                            new WorkflowApprovalStepRequest(
                                1,
                                "Workflow.Approve.Supervisor")
                        ])
                ]),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var policy = await create.Content.ReadFromJsonAsync<WorkflowPolicyResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(policy);
        Assert.Equal("supplier-create", policy.PolicyKey);
    }

    [Fact]
    public async Task EmergencyOverrideRequiresReasonEvenForPrivilegedActor()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var maker = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        using var submit = await maker.PostAsJsonAsync(
            "/api/v1/workflows",
            new SubmitWorkflowRequest(
                "manual-journal",
                "ManualJournal",
                901,
                100.000m,
                1,
                PayloadHash),
            cancellationToken);
        submit.EnsureSuccessStatusCode();

        var workflow = await submit.Content.ReadFromJsonAsync<WorkflowResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Workflow submit response was empty.");

        using var overrideClient = await AuthenticatedClientAsync(
            "workflow-override",
            "Override-Workflow-2026!",
            cancellationToken);
        using var response = await overrideClient.PostAsJsonAsync(
            $"/api/v1/workflows/{workflow.Id}/override",
            new EmergencyOverrideWorkflowRequest(
                workflow.PayloadVersion,
                workflow.PayloadHash,
                workflow.RowVersion,
                " "),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "Emergency override requires an explicit reason",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApiPublishesWorkflowRuntimeAndAdministrationSurfaces()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/workflows", out _));
        Assert.True(paths.TryGetProperty("/api/v1/workflows/{workflowId}", out _));
        Assert.True(paths.TryGetProperty("/api/v1/workflows/{workflowId}/decision", out _));
        Assert.True(paths.TryGetProperty("/api/v1/workflows/{workflowId}/override", out _));
        Assert.True(paths.TryGetProperty("/api/v1/workflow-administration/policies", out _));
        Assert.True(paths.TryGetProperty("/api/v1/workflow-administration/delegations", out _));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "WORKFLOW-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
