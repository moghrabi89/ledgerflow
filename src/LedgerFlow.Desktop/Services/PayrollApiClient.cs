using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPayrollApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<PayrollEmployeeResponse>> ListEmployeesAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<PayrollEmployeeResponse> CreateEmployeeAsync(
        CreatePayrollEmployeeRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollEmployeeResponse> UpdateEmployeeAsync(
        long employeeId,
        UpdatePayrollEmployeeRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PayrollStatutoryRuleVersionResponse>> ListStatutoryRulesAsync(
        string? ruleCode = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<PayrollStatutoryRuleVersionResponse> CreateStatutoryRuleAsync(
        CreatePayrollStatutoryRuleVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollStatutoryRuleVersionResponse> ActivateStatutoryRuleAsync(
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PayrollRegimeActivationResponse>> ListRegimeActivationsAsync(
        CancellationToken cancellationToken = default);

    Task<PayrollRegimeActivationResponse> RecordRegimeActivationAsync(
        RecordPayrollRegimeActivationRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollRegimeActivationResponse> RevokeRegimeActivationAsync(
        long activationId,
        RevokePayrollRegimeActivationRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PayrollRunSummaryResponse>> ListRunsAsync(
        long? fiscalYearId = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<PayrollRunDetailResponse> GetRunAsync(
        long runId,
        CancellationToken cancellationToken = default);

    Task<PayrollRunDetailResponse> CreateRunAsync(
        CreatePayrollRunRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollRunDetailResponse> PostRunAsync(
        long runId,
        PostPayrollRunRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollRunDetailResponse> ReverseRunAsync(
        long runId,
        ReversePayrollRunRequest request,
        CancellationToken cancellationToken = default);

    Task<PayrollLiabilityReconciliationResponse> GetRunReconciliationAsync(
        long runId,
        CancellationToken cancellationToken = default);

    Task<PayrollPayslipResponse> GetPayslipAsync(
        long runId,
        long employeeId,
        CancellationToken cancellationToken = default);

    Task<PayrollRegisterPrintModelResponse> GetRegisterPrintModelAsync(
        long runId,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<PayrollPayslipPrintModelResponse> GetPayslipPrintModelAsync(
        long runId,
        long employeeId,
        string? purpose = null,
        CancellationToken cancellationToken = default);
}

public sealed class PayrollApiClient(HttpClient httpClient) : IPayrollApiClient
{
    private const string BasePath = "/api/v1/payroll";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<PayrollEmployeeResponse>> ListEmployeesAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? $"{BasePath}/employees"
            : $"{BasePath}/employees?status={Uri.EscapeDataString(status.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollEmployeeResponse[]>(response, cancellationToken);
    }

    public async Task<PayrollEmployeeResponse> CreateEmployeeAsync(
        CreatePayrollEmployeeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/employees",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollEmployeeResponse>(response, cancellationToken);
    }

    public async Task<PayrollEmployeeResponse> UpdateEmployeeAsync(
        long employeeId,
        UpdatePayrollEmployeeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PutAsJsonAsync(
            $"{BasePath}/employees/{employeeId.ToString(CultureInfo.InvariantCulture)}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollEmployeeResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PayrollStatutoryRuleVersionResponse>> ListStatutoryRulesAsync(
        string? ruleCode = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(ruleCode))
        {
            queryParts.Add($"ruleCode={Uri.EscapeDataString(ruleCode.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/statutory-rules"
            : $"{BasePath}/statutory-rules?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollStatutoryRuleVersionResponse[]>(response, cancellationToken);
    }

    public async Task<PayrollStatutoryRuleVersionResponse> CreateStatutoryRuleAsync(
        CreatePayrollStatutoryRuleVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/statutory-rules",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollStatutoryRuleVersionResponse>(response, cancellationToken);
    }

    public async Task<PayrollStatutoryRuleVersionResponse> ActivateStatutoryRuleAsync(
        long ruleVersionId,
        ActivatePayrollStatutoryRuleVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/statutory-rules/{ruleVersionId.ToString(CultureInfo.InvariantCulture)}/activate",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollStatutoryRuleVersionResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PayrollRegimeActivationResponse>> ListRegimeActivationsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/activations", cancellationToken);
        return await ReadRequiredAsync<PayrollRegimeActivationResponse[]>(response, cancellationToken);
    }

    public async Task<PayrollRegimeActivationResponse> RecordRegimeActivationAsync(
        RecordPayrollRegimeActivationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/activations",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollRegimeActivationResponse>(response, cancellationToken);
    }

    public async Task<PayrollRegimeActivationResponse> RevokeRegimeActivationAsync(
        long activationId,
        RevokePayrollRegimeActivationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/activations/{activationId.ToString(CultureInfo.InvariantCulture)}/revoke",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollRegimeActivationResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PayrollRunSummaryResponse>> ListRunsAsync(
        long? fiscalYearId = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/runs"
            : $"{BasePath}/runs?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollRunSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<PayrollRunDetailResponse> GetRunAsync(
        long runId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollRunDetailResponse>(response, cancellationToken);
    }

    public Task<PayrollRunDetailResponse> CreateRunAsync(
        CreatePayrollRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PayrollRunDetailResponse>(
                request.CommandId,
                "CreateAndCalculatePayrollRun",
                "PayrollRun",
                null,
                "payroll run calculation",
                token => SendCreateRunAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PayrollOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<PayrollRunDetailResponse> PostRunAsync(
        long runId,
        PostPayrollRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PayrollRunDetailResponse>(
                request.CommandId,
                "PostPayrollRun",
                "PayrollRun",
                runId,
                "payroll run posting",
                token => SendPostRunAsync(runId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PayrollOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<PayrollRunDetailResponse> ReverseRunAsync(
        long runId,
        ReversePayrollRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PayrollRunDetailResponse>(
                request.CommandId,
                "ReversePayrollRun",
                "PayrollRun",
                runId,
                "payroll run reversal",
                token => SendReverseRunAsync(runId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PayrollOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<PayrollLiabilityReconciliationResponse> GetRunReconciliationAsync(
        long runId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/reconciliation";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollLiabilityReconciliationResponse>(response, cancellationToken);
    }

    public async Task<PayrollPayslipResponse> GetPayslipAsync(
        long runId,
        long employeeId,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/payslips/{employeeId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollPayslipResponse>(response, cancellationToken);
    }

    public async Task<PayrollRegisterPrintModelResponse> GetRegisterPrintModelAsync(
        long runId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollRegisterPrintModelResponse>(response, cancellationToken);
    }

    public async Task<PayrollPayslipPrintModelResponse> GetPayslipPrintModelAsync(
        long runId,
        long employeeId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl =
            $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/payslips/{employeeId.ToString(CultureInfo.InvariantCulture)}/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PayrollPayslipPrintModelResponse>(response, cancellationToken);
    }

    private async Task<PayrollRunDetailResponse> SendCreateRunAsync(
        CreatePayrollRunRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/runs",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollRunDetailResponse>(response, cancellationToken);
    }

    private async Task<PayrollRunDetailResponse> SendPostRunAsync(
        long runId,
        PostPayrollRunRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/post",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollRunDetailResponse>(response, cancellationToken);
    }

    private async Task<PayrollRunDetailResponse> SendReverseRunAsync(
        long runId,
        ReversePayrollRunRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/runs/{runId.ToString(CultureInfo.InvariantCulture)}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PayrollRunDetailResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The payroll API returned an empty response.");
    }

    private static async Task<PayrollApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new PayrollApiException(
            response.StatusCode,
            code,
            correlationId,
            body);
    }

    private static string? TryProblemExtension(string body, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(propertyName, out var property) &&
                   property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class PayrollApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Payroll API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class PayrollOutcomeUnknownException : Exception
{
    public PayrollOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
