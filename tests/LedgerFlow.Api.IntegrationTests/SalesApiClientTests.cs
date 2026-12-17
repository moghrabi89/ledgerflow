using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SalesApiClientTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task GetCustomerDocumentReturnsDocumentOnSuccess()
    {
        var expected = SampleDocument();
        var handler = new ScriptedHandler((message, _, _) =>
        {
            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal("/api/v1/sales/documents/501", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.GetCustomerDocumentAsync(501, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetCustomerDocumentReturnsNullOnNotFound()
    {
        var handler = new ScriptedHandler((message, _, _) =>
        {
            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal("/api/v1/sales/documents/999", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.GetCustomerDocumentAsync(999, TestContext.Current.CancellationToken);

        Assert.Null(actual);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetCustomerDocumentThrowsSalesApiExceptionOnForbiddenWithProblemCode()
    {
        const string problemBody = """{"title":"Forbidden","status":403,"code":"SALES_DOCUMENTS_VIEW_DENIED"}""";
        var handler = new ScriptedHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(problemBody, Encoding.UTF8, "application/problem+json")
            }));

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<SalesApiException>(
            () => client.GetCustomerDocumentAsync(501, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
        Assert.Equal(problemBody, exception.ResponseBody);
        Assert.Equal("SALES_DOCUMENTS_VIEW_DENIED", exception.ProblemCode);
    }

    [Fact]
    public async Task PostCustomerDocumentReturnsOutcomeOnSuccess()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7001");
        var request = new PostCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 10),
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, _, _) =>
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("/api/v1/sales/documents/501/post", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.PostCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task PostCustomerDocumentRecoversSucceededOutcomeAfterTimeoutWithoutSecondPost()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7002");
        var request = new PostCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 10),
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, call, _) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/sales/documents/501/post", message.RequestUri?.AbsolutePath);
                throw new TaskCanceledException("Simulated customer document posting timeout.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostCustomerDocument",
                    "Succeeded",
                    "CustomerDocument",
                    501,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.PostedAtUtc))
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.PostCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task PostCustomerDocumentRetriesExactPayloadOnceWhenDurableOutcomeIsNotFound()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7003");
        var request = new PostCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 10),
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        string? firstBody = null;

        var handler = new ScriptedHandler(async (message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                firstBody = await message.Content!.ReadAsStringAsync(cancellationToken);
                throw new TaskCanceledException("Simulated timeout before command persistence.");
            }

            if (call == 2)
            {
                Assert.Equal(HttpMethod.Get, message.Method);
                Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("/api/v1/sales/documents/501/post", message.RequestUri?.AbsolutePath);
            var retryBody = await message.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, retryBody);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            };
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.PostCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task PostCustomerDocumentThrowsSalesApiExceptionOnConflict()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7004");
        var request = new PostCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 10),
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        const string problemBody = """{"title":"Lifecycle conflict","status":409,"code":"MAKER_CHECKER_APPROVAL_REQUIRED"}""";

        var handler = new ScriptedHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent(problemBody, Encoding.UTF8, "application/problem+json")
            }));

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<SalesApiException>(
            () => client.PostCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
        Assert.Equal("MAKER_CHECKER_APPROVAL_REQUIRED", exception.ProblemCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task PostCustomerDocumentThrowsSalesOutcomeUnknownWhenDurableOutcomeMismatches()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7005");
        var request = new PostCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 10),
            Convert.ToBase64String(BitConverter.GetBytes(7L)));

        var handler = new ScriptedHandler((_, call, _) =>
        {
            if (call == 1)
            {
                throw new HttpRequestException("Simulated response loss.");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostManualJournal",
                    "Succeeded",
                    "JournalEntry",
                    501,
                    JsonSerializer.SerializeToElement(PostedResponse(), WebJsonOptions),
                    new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc)))
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<SalesOutcomeUnknownException>(
            () => client.PostCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken));

        Assert.Equal(commandId, exception.CommandId);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task ReverseCustomerDocumentReturnsOutcomeOnSuccess()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7006");
        var request = new ReverseCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 11),
            "Wrong customer",
            Convert.ToBase64String(BitConverter.GetBytes(8L)));
        var expected = ReversedResponse();
        var handler = new ScriptedHandler((message, _, _) =>
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("/api/v1/sales/documents/501/reverse", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.ReverseCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ReverseCustomerDocumentRecoversSucceededOutcomeAfterTimeoutWithoutSecondReversal()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7007");
        var request = new ReverseCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 11),
            "Wrong customer",
            Convert.ToBase64String(BitConverter.GetBytes(8L)));
        var expected = ReversedResponse();
        var handler = new ScriptedHandler((message, call, _) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/sales/documents/501/reverse", message.RequestUri?.AbsolutePath);
                throw new TaskCanceledException("Simulated reversal timeout.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "ReverseCustomerDocument",
                    "Succeeded",
                    "CustomerDocument",
                    501,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.ReversedAtUtc))
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var actual = await client.ReverseCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task ReverseCustomerDocumentThrowsSalesApiExceptionOnUnprocessableEntity()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7008");
        var request = new ReverseCustomerDocumentRequest(
            commandId,
            new DateOnly(2026, 12, 11),
            "Wrong customer",
            Convert.ToBase64String(BitConverter.GetBytes(8L)));
        const string problemBody = """{"title":"Unprocessable","status":422,"code":"CUSTOMER_DOCUMENT_ALLOCATIONS_OUTSTANDING"}""";

        var handler = new ScriptedHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
            {
                Content = new StringContent(problemBody, Encoding.UTF8, "application/problem+json")
            }));

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<SalesApiException>(
            () => client.ReverseCustomerDocumentAsync(501, request, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, exception.StatusCode);
        Assert.Equal("CUSTOMER_DOCUMENT_ALLOCATIONS_OUTSTANDING", exception.ProblemCode);
    }

    [Fact]
    public async Task GetReceivablesAgingFormatsQueryWithAndWithoutCustomerPartyId()
    {
        var expectedUnscoped = SampleAging(null);
        var expectedScoped = SampleAging(77);
        var handler = new ScriptedHandler((message, call, _) =>
        {
            Assert.Equal(HttpMethod.Get, message.Method);
            if (call == 1)
            {
                Assert.Equal("/api/v1/sales/aging?asOfDate=2026-12-15", message.RequestUri?.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(expectedUnscoped)
                });
            }

            Assert.Equal("/api/v1/sales/aging?asOfDate=2026-12-15&customerPartyId=77", message.RequestUri?.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expectedScoped)
            });
        });

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var unscoped = await client.GetReceivablesAgingAsync(new DateOnly(2026, 12, 15), null, TestContext.Current.CancellationToken);
        var scoped = await client.GetReceivablesAgingAsync(new DateOnly(2026, 12, 15), 77, TestContext.Current.CancellationToken);

        Assert.Equal(expectedUnscoped.AsOfDate, unscoped.AsOfDate);
        Assert.Null(unscoped.CustomerPartyId);
        Assert.Equal(77, scoped.CustomerPartyId);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetReceivablesAgingThrowsSalesApiExceptionOnForbidden()
    {
        const string problemBody = """{"title":"Forbidden","status":403,"code":"SALES_AGING_FORBIDDEN"}""";
        var handler = new ScriptedHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(problemBody, Encoding.UTF8, "application/problem+json")
            }));

        using var httpClient = CreateHttpClient(handler);
        var client = new SalesApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<SalesApiException>(
            () => client.GetReceivablesAgingAsync(new DateOnly(2026, 12, 15), 77, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
        Assert.Equal("SALES_AGING_FORBIDDEN", exception.ProblemCode);
    }

    [Fact]
    public void SalesExceptionTypesExposeExpectedPropertiesAndHandleNonJsonBodies()
    {
        var commandId = Guid.Parse("7b3c4d5e-6f70-4891-9a2b-3c4d5e6f7009");
        var inner = new TimeoutException("Timed out");
        var unknown = new SalesOutcomeUnknownException(commandId, "Outcome unknown.", inner);

        Assert.Equal(commandId, unknown.CommandId);
        Assert.Equal("Outcome unknown.", unknown.Message);
        Assert.Same(inner, unknown.InnerException);

        var withCode = new SalesApiException(HttpStatusCode.Conflict, """{"code":"CONCURRENCY_CONFLICT"}""");
        Assert.Equal(HttpStatusCode.Conflict, withCode.StatusCode);
        Assert.Equal("CONCURRENCY_CONFLICT", withCode.ProblemCode);
        Assert.Contains("409", withCode.Message, StringComparison.Ordinal);

        var withoutCode = new SalesApiException(HttpStatusCode.BadRequest, """{"title":"Validation failed"}""");
        Assert.Null(withoutCode.ProblemCode);

        var invalidJson = new SalesApiException(HttpStatusCode.InternalServerError, "<html>500</html>");
        Assert.Equal("<html>500</html>", invalidJson.ResponseBody);
        Assert.Null(invalidJson.ProblemCode);
    }

    private static HttpClient CreateHttpClient(HttpMessageHandler handler) =>
        new(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };

    private static CustomerDocumentResponse SampleDocument() =>
        new(
            501,
            10,
            "Invoice",
            "Credit",
            "SI-100",
            "SI-100",
            "FINGERPRINT",
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            null,
            null,
            1200,
            "JOD",
            116.000m,
            "Draft",
            null,
            null,
            Convert.ToBase64String(BitConverter.GetBytes(7L)));

    private static TaxDocumentPostResponse PostedResponse() =>
        new(
            9101,
            "SI-2026-000001",
            new DateOnly(2026, 12, 10),
            116.000m,
            116.000m,
            100.000m,
            16.000m,
            116.000m,
            1,
            20,
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc));

    private static TaxDocumentReversalResponse ReversedResponse() =>
        new(
            9101,
            "SI-2026-000001",
            9102,
            "RX-2026-000001",
            new DateOnly(2026, 12, 11),
            116.000m,
            116.000m,
            1,
            "Wrong customer",
            20,
            new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc));

    private static ReceivablesAgingResponse SampleAging(long? customerPartyId) =>
        new(
            new DateOnly(2026, 12, 15),
            customerPartyId,
            new ReceivablesAgingTotalsResponse(60m, 40m, 0m, 0m, 0m, 100m),
            0m,
            0m,
            100m,
            100m,
            0m,
            true,
            [
                new ReceivablesAgingRowResponse(
                    customerPartyId ?? 10,
                    "C-001",
                    "Customer One",
                    new ReceivablesAgingTotalsResponse(60m, 40m, 0m, 0m, 0m, 100m),
                    0m,
                    0m,
                    100m,
                    100m,
                    0m,
                    [
                        new ReceivablesOpenDocumentResponse(
                            501,
                            "SI-100",
                            "Invoice",
                            new DateOnly(2026, 11, 1),
                            new DateOnly(2026, 12, 1),
                            100m,
                            100m,
                            "Days1To30")
                    ])
            ]);

    private sealed class ScriptedHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> script)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return script(request, CallCount, cancellationToken);
        }
    }
}
