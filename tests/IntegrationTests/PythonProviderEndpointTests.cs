using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BillingAI.Api.Classification;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public class PythonProviderEndpointTests
{
    // Plays the Python service. Remembers the X-Request-ID of every request it receives
    // Plays the Python service. Remembers the X-Request-ID of every request it receives
    private sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        // The simple form used so far: an immediate reply (or an exception)
        public StubHandler(Func<HttpResponseMessage> respond) : this(_ => Task.FromResult(respond())) { }

        public List<string?> RequestIds { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestIds.Add(request.Headers.TryGetValues("X-Request-ID", out var v) ? v.FirstOrDefault() : null);
            return respond(cancellationToken);
        }
    }

    // What the Python model returned on Day 3 for "Where is INV-1001?". The guard should correct it
    const string Valid =
        """{"category":"Other","urgency":"Low","references":[],"needsHuman":false,"summary":"Invoice location query"}""";

    const string ValidWithNonNullUsage =
        """{"category":"Other","urgency":"Low","references":[],"needsHuman":false,"summary":"Invoice location query","model":"llama3.2:3b","usage":{"inputTokens":191,"outputTokens":39}}""";

    private static HttpResponseMessage Reply(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // Starts the real API with the Python provider and our stub underneath the typed client
    private static async Task<(HttpResponseMessage Response, string Body)> Post(
        StubHandler stub, Dictionary<string, string?>? settings = null, CancellationToken caller = default)
    {
        var config = new Dictionary<string, string?> { ["Classification:Provider"] = "Python" };
        foreach (var s in settings ?? [])
        {
            config[s.Key] = s.Value;
        }

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(config));
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<PythonClassifierClient>()
                        .ConfigurePrimaryHttpMessageHandler(() => stub));
        });

        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/chat/structured",
            new { message = "Where is INV-1001?" }, caller);
        return (response, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ValidPythonReply_IsGuardedAndReturned()
    {
        var (response, body) = await Post(new(() => Reply(HttpStatusCode.OK, Valid)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Invoice", root.GetProperty("result").GetProperty("category").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("model").ValueKind);   // Python reports none yet
    }

    [Fact]
    public async Task ValidPythonReplyWithNoUsage_ReceivesNullUsageValues()
    {
        var (response, body) = await Post(new(() => Reply(HttpStatusCode.OK, Valid)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("model").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("inputTokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("outputTokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("finishReason").ValueKind);
    }

    [Fact]
    public async Task ValidPythonReplyWithUsage_IsAccepted()
    {
        var (response, body) = await Post(new(() => Reply(HttpStatusCode.OK, ValidWithNonNullUsage)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal("llama3.2:3b", root.GetProperty("model").GetString());
        Assert.Equal(191, root.GetProperty("inputTokens").GetInt64());
        Assert.Equal(39, root.GetProperty("outputTokens").GetInt64());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("finishReason").ValueKind);
    }

    // Each upstream failure comes with a body full of "secrets" that must never reach the caller
    [Theory]
    [InlineData(504, 504)]
    [InlineData(500, 500)]
    [InlineData(422, 500)]   // our bug, not the user's
    [InlineData(499, 502)]   // never tell a connected user they left
    [InlineData(502, 502)]
    [InlineData(418, 502)]   // anything unexpected
    public async Task UpstreamFailure_IsMappedAndNeverLeaksTheBody(int upstream, int expected)
    {
        var (response, body) = await Post(new(() =>
            Reply((HttpStatusCode)upstream, "CANARY-4111 internal host db-prod-7")));

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.DoesNotContain("CANARY", body);
        Assert.DoesNotContain("db-prod", body);
    }

    [Fact]
    public async Task Upstream503_PassesRetryAfterOnWithJitter()
    {
        var upstream = Reply(HttpStatusCode.ServiceUnavailable, "{}");
        upstream.Headers.RetryAfter = new(TimeSpan.FromSeconds(10));

        var (response, _) = await Post(new(() => upstream));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var seconds = (int)response.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        Assert.InRange(seconds, 10, 15);
    }

    [Fact]
    public async Task PythonUnreachable_Is503WithRetryAfter()
    {
        var (response, _) = await Post(new(() => throw new HttpRequestException("connection refused")));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.InRange((int)response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 10, 15);
    }

    [Fact]
    public async Task ContractViolation_Is502()
    {
        // A 200 whose body has a field the contract doesn't allow
        var bad = Valid.Replace("}", ",\"refundApproved\":true}");

        var (response, _) = await Post(new(() => Reply(HttpStatusCode.OK, bad)));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task EveryCallCarriesASafeRequestId()
    {
        var stub = new StubHandler(() => Reply(HttpStatusCode.OK, Valid));

        await Post(stub);

        var id = Assert.Single(stub.RequestIds);
        Assert.Matches(new Regex("^[A-Za-z0-9-]{8,64}$"), id);   // the pattern Python enforces
    }

    [Fact]
    public async Task EndpointDeadline_Gives504_AndCancelsTheHungCall()
    {
        var cancelled = false;
        var stub = new StubHandler(async ct =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }      // "Python" never answers
            catch (OperationCanceledException) { cancelled = true; throw; }
            return null!;
        });

        var clock = Stopwatch.StartNew();
        var (response, _) = await Post(stub, new()
        {
            ["PythonClassifier:ExpectedPythonTimeoutSeconds"] = "1",
            ["PythonClassifier:EndpointTimeoutSeconds"] = "2",
            ["PythonClassifier:HttpClientTimeoutSeconds"] = "30",
        });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.InRange(clock.Elapsed.TotalSeconds, 2, 15);   // our 2 s clock, not the 30 s one
        Assert.True(cancelled);                              // the call was cancelled, not abandoned
    }

    [Fact]
    public async Task CallerLeaves_CancelsTheUpstreamCallPromptly()
    {
        var reached = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        var stub = new StubHandler(async ct =>
        {
            reached.SetResult();                                         // the API is now waiting
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
            catch (OperationCanceledException) { cancelled.SetResult(); throw; }
            return null!;
        });

        using var caller = new CancellationTokenSource();
        // Valid but short, so a bug here can only hang the test for 20 s, not 70
        var post = Post(stub, new()
        {
            ["PythonClassifier:ExpectedPythonTimeoutSeconds"] = "1",
            ["PythonClassifier:EndpointTimeoutSeconds"] = "20",
            ["PythonClassifier:HttpClientTimeoutSeconds"] = "30",
        }, caller.Token);

        await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        caller.Cancel();                                                 // the user closes the browser

        // The check that matters: the stub must hear about it within 5 s. It comes BEFORE
        // we wait for the request to finish, because finishing can take as long as a backstop
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => post);
    }

    [Fact]
    public async Task ErrorBody_CarriesTheSameIdPythonReceived()
    {
        var stub = new StubHandler(() => Reply(HttpStatusCode.GatewayTimeout, "{}"));

        var (_, body) = await Post(stub);

        var traceId = JsonDocument.Parse(body).RootElement.GetProperty("traceId").GetString();
        Assert.Equal(stub.RequestIds.Single(), traceId);
    }
}
