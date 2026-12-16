using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ReceiptsApiClientTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task NetworkLossRecoversSucceededReceiptOutcomeWithoutSecondPosting()
    {
        var commandId = Guid.Parse("f3988600-e960-4c83-9a39-909fb492c7fa");
        var request = new PostVoucherRequest(
            commandId,
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/vouchers/901/post", message.RequestUri?.AbsolutePath);
                throw new HttpRequestException("Simulated response loss.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostReceiptVoucher",
                    "Succeeded",
                    "Voucher",
                    expected.VoucherId,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.PostedAtUtc))
            });
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.PostAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task TimeoutRecoversSucceededReceiptOutcomeWithoutSecondPosting()
    {
        var commandId = Guid.Parse("45628c4f-b3fa-488c-b939-57d7f0860aaf");
        var request = new PostVoucherRequest(
            commandId,
            Convert.ToBase64String(BitConverter.GetBytes(7L)));
        var expected = PostedResponse();
        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/vouchers/901/post", message.RequestUri?.AbsolutePath);
                throw new TaskCanceledException("Simulated Receipt posting timeout after dispatch.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "PostReceiptVoucher",
                    "Succeeded",
                    "Voucher",
                    expected.VoucherId,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.PostedAtUtc))
            });
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.PostAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task MissingReceiptOutcomeResubmitsExactSameCommandMaterialOnce()
    {
        var commandId = Guid.Parse("06963380-78f3-49f1-8f82-ff384dc20e20");
        var request = new PostVoucherRequest(
            commandId,
            Convert.ToBase64String(BitConverter.GetBytes(8L)));
        var expected = PostedResponse();
        string? firstBody = null;

        var handler = new ScriptedHandler(async (message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                firstBody = await message.Content!.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException("Simulated response loss before outcome visibility.");
            }

            if (call == 2)
            {
                Assert.Equal(HttpMethod.Get, message.Method);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Assert.Equal(HttpMethod.Post, message.Method);
            var retryBody = await message.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, retryBody);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            };
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.PostAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task MismatchedDurableOutcomeRemainsUnknown()
    {
        var commandId = Guid.Parse("144a6a65-d674-4db8-a8d2-ac08633a074d");
        var request = new PostVoucherRequest(
            commandId,
            Convert.ToBase64String(BitConverter.GetBytes(9L)));

        var handler = new ScriptedHandler((message, call, cancellationToken) =>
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
                    901,
                    JsonSerializer.SerializeToElement(PostedResponse(), WebJsonOptions),
                    new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc)))
            });
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var exception = await Assert.ThrowsAsync<ReceiptOutcomeUnknownException>(
            () => client.PostAsync(
                901,
                request,
                TestContext.Current.CancellationToken));

        Assert.Equal(commandId, exception.CommandId);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task NetworkLossRecoversSucceededReceiptReversalWithoutSecondReversal()
    {
        var commandId = Guid.Parse("5b664909-3316-4622-82cf-38cab03ddcdf");
        var request = new ReverseVoucherRequest(
            commandId,
            new DateOnly(2026, 12, 7),
            "Correction",
            Convert.ToBase64String(BitConverter.GetBytes(10L)));
        var expected = ReversedResponse();

        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/vouchers/901/reverse", message.RequestUri?.AbsolutePath);
                throw new HttpRequestException("Simulated reversal response loss.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "ReverseReceiptVoucher",
                    "Succeeded",
                    "Voucher",
                    expected.VoucherId,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.ReversedAtUtc))
            });
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.ReverseAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task TimeoutRecoversSucceededReceiptReversalWithoutSecondReversal()
    {
        var commandId = Guid.Parse("dc452bc0-0bb5-48c7-83c9-14e673f68d39");
        var request = new ReverseVoucherRequest(
            commandId,
            new DateOnly(2026, 12, 7),
            "Correction",
            Convert.ToBase64String(BitConverter.GetBytes(10L)));
        var expected = ReversedResponse();

        var handler = new ScriptedHandler((message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                Assert.Equal(HttpMethod.Post, message.Method);
                Assert.Equal("/api/v1/vouchers/901/reverse", message.RequestUri?.AbsolutePath);
                throw new TaskCanceledException("Simulated Receipt reversal timeout after dispatch.");
            }

            Assert.Equal(HttpMethod.Get, message.Method);
            Assert.Equal($"/api/v1/commands/{commandId}", message.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FinancialCommandOutcomeResponse(
                    commandId,
                    "ReverseReceiptVoucher",
                    "Succeeded",
                    "Voucher",
                    expected.VoucherId,
                    JsonSerializer.SerializeToElement(expected, WebJsonOptions),
                    expected.ReversedAtUtc))
            });
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.ReverseAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task MissingReversalOutcomeResubmitsExactSameCommandMaterialOnce()
    {
        var commandId = Guid.Parse("b3c20f1a-b31d-4ddb-9a82-a2b3fcf2d512");
        var request = new ReverseVoucherRequest(
            commandId,
            new DateOnly(2026, 12, 7),
            "Correction",
            Convert.ToBase64String(BitConverter.GetBytes(10L)));
        var expected = ReversedResponse();
        string? firstBody = null;

        var handler = new ScriptedHandler(async (message, call, cancellationToken) =>
        {
            if (call == 1)
            {
                firstBody = await message.Content!.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException("Simulated reversal response loss.");
            }

            if (call == 2)
            {
                Assert.Equal(HttpMethod.Get, message.Method);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("/api/v1/vouchers/901/reverse", message.RequestUri?.AbsolutePath);
            var retryBody = await message.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Equal(firstBody, retryBody);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(expected)
            };
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new ReceiptsApiClient(httpClient);

        var actual = await client.ReverseAsync(
            901,
            request,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, actual);
        Assert.Equal(3, handler.CallCount);
    }

    private static VoucherPostResponse PostedResponse() =>
        new(
            901,
            "RV-2026-000001",
            "Posted",
            500.000m,
            1501,
            "RV-2026-000001",
            new DateOnly(2026, 12, 7),
            new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc),
            Convert.ToBase64String(BitConverter.GetBytes(10L)));

    private static VoucherReversalResponse ReversedResponse() =>
        new(
            901,
            "RV-2026-000001",
            "Reversed",
            500.000m,
            1501,
            1502,
            "RX-2026-000001",
            new DateOnly(2026, 12, 7),
            500.000m,
            500.000m,
            "Correction",
            new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc),
            Convert.ToBase64String(BitConverter.GetBytes(11L)));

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
