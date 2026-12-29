using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BillingAI.AI;
using BillingAI.Api.Search;
using BillingAI.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

internal sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public ConcurrentQueue<string> Inputs { get; } = new();
    public Func<CancellationToken, Task> OnCall { get; set; } = _ => Task.CompletedTask;

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        foreach (var value in values) Inputs.Enqueue(value);
        await OnCall(cancellationToken);
        return new([new Embedding<float>(new float[768])]);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

internal sealed class FakeRetrievalStore : IRetrievalStore
{
    public int? ProfileId { get; set; } = 1;
    public List<string> Known { get; } = [];
    public List<SearchHit> Hits { get; } = [];
    public bool? IncludeGeneral { get; private set; }

    public Task<int?> FindProfileIdAsync(EmbeddingProfile profile, CancellationToken ct = default) =>
        Task.FromResult(ProfileId);

    public Task<List<string>> FindKnownReferencesAsync(int profileId, IReadOnlyList<string> references,
        CancellationToken ct = default) => Task.FromResult(Known);

    public Task<List<SearchHit>> SearchAsync(int profileId, ReadOnlyMemory<float> query, int top,
        IReadOnlyList<string>? references = null, bool includeGeneral = false, CancellationToken ct = default)
    {
        IncludeGeneral = includeGeneral;
        return Task.FromResult(Hits);
    }
}

public class SearchEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly FakeEmbeddingGenerator _generator = new();
    private readonly FakeRetrievalStore _store = new();

    public SearchEndpointTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private HttpClient Client(Dictionary<string, string?>? config = null, ILoggerProvider? logs = null) =>
        _factory.WithWebHostBuilder(b =>
        {
            if (config is not null)
                b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(config));
            if (logs is not null)
                b.ConfigureLogging(l => l.AddProvider(logs));

            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                s.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(_generator);
                s.RemoveAll<IRetrievalStore>();
                s.AddSingleton<IRetrievalStore>(_store);
            });
        }).CreateClient();

    private static Task<HttpResponseMessage> Post(HttpClient client, string query, int? top = null) =>
        client.PostAsJsonAsync("/api/search", new { query, top });

    private static async Task<string?> Title(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString();

    [Fact]
    public async Task ReturnsOutcomeAndScores_AndAppliesTheProfile()
    {
        _store.Known.Add("INV-1001");
        _store.Hits.Add(new SearchHit("D07", 0.25, "text"));

        var response = await Post(Client(), "Charged twice for inv-1001 and INV-9999");

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PartlyMatched", body.GetProperty("referenceOutcome").GetString());
        Assert.Equal("INV-9999", body.GetProperty("unknownReferences")[0].GetString());
        Assert.Equal(0.75, body.GetProperty("results")[0].GetProperty("score").GetDouble(), 5);
        Assert.True(_store.IncludeGeneral);
        Assert.StartsWith("task: search result | query: ", Assert.Single(_generator.Inputs));
    }

    [Theory]
    [InlineData(0, null, "query")]
    [InlineData(4001, null, "query")]
    [InlineData(10, 0, "top")]
    [InlineData(10, 11, "top")]
    public async Task InvalidRequest_Returns400_WithoutCallingTheModel(int length, int? top, string field)
    {
        var response = await Post(Client(), new string('x', length), top);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Empty(_generator.Inputs);
    }

    [Fact]
    public async Task NothingIngested_Returns503_WithoutCallingTheModel()
    {
        _store.ProfileId = null;

        var response = await Post(Client(), "refund");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("The search index is not ready.", await Title(response));
        Assert.Empty(_generator.Inputs);
    }

    [Theory]
    [InlineData(null, 503, "The embedding service is unavailable.")]
    [InlineData(HttpStatusCode.NotFound, 500, "The search service is misconfigured.")]
    public async Task ProviderFailure_IsMapped(HttpStatusCode? upstream, int expected, string title)
    {
        _generator.OnCall = _ => throw new HttpRequestException("boom", null, upstream);

        var response = await Post(Client(), "refund");

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal(title, await Title(response));
        Assert.Equal(expected == 503, response.Headers.RetryAfter is not null);
    }

    [Fact]
    public async Task SlowProvider_Returns504()
    {
        _generator.OnCall = ct => Task.Delay(Timeout.Infinite, ct);

        var response = await Post(Client(new() { ["Search:TimeoutSeconds"] = "1" }), "refund");

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task TooManyRequests_Returns503_FromTheSearchPool()
    {
        _generator.OnCall = ct => Task.Delay(Timeout.Infinite, ct);
        var client = Client(new() { ["Search:TimeoutSeconds"] = "1" });

        // The pool holds 2 running and 4 queued, so some of these 10 are rejected
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Post(client, "refund")));

        var busy = new List<HttpResponseMessage>();
        foreach (var r in responses)
            if (await Title(r) == "Search is busy. Retry later.") busy.Add(r);

        Assert.NotEmpty(busy);
        Assert.All(busy, r => Assert.NotNull(r.Headers.RetryAfter));
    }

    [Fact]
    public async Task QueryReferenceAndDocumentText_NeverReachLogsOrSpans()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name is SearchService.TelemetrySource or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        var logs = new ListLoggerProvider();
        _store.Hits.Add(new SearchHit("D07", 0.25, "SECRETDOC"));
        var client = Client(logs: logs);

        // One success and one failure, because error paths are where text usually leaks
        await Post(client, "ZEBRA about INV-4242");
        _generator.OnCall = _ => throw new HttpRequestException("boom");
        await Post(client, "ZEBRA about INV-4242");

        var written = string.Join("\n", logs.Messages.Concat(
            spans.SelectMany(a => a.TagObjects).Select(t => $"{t.Key}={t.Value}")));

        // Prove something was captured, or the checks below would pass on nothing
        Assert.Contains("Embedding provider call failed", written);
        Assert.Contains("billing.search.result_count", written);
        Assert.DoesNotContain("ZEBRA", written);
        Assert.DoesNotContain("INV-4242", written);
        Assert.DoesNotContain("SECRETDOC", written);
    }
}