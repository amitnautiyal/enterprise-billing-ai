using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Xunit;

public class StreamEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public StreamEndpointTests(WebApplicationFactory<Program> factory) => _factory = factory;

    static async Task<List<SseItem<string>>> ReadEvents(HttpResponseMessage response)
    {
        await using var body = await response.Content.ReadAsStreamAsync();
        var items = new List<SseItem<string>>();
        await foreach (var item in SseParser.Create(body).EnumerateAsync())
        {
            items.Add(item);
        }

        return items;
    }

    static ChatResponseUpdate Text(string t) => new(ChatRole.Assistant, t);
    static ChatResponseUpdate Finish(ChatFinishReason r) => new() { FinishReason = r };

    static async IAsyncEnumerable<ChatResponseUpdate> Updates(params ChatResponseUpdate[] updates)
    {
        foreach (var u in updates)
        {
            await Task.Yield();
            yield return u;
        }
    }

    static async IAsyncEnumerable<ChatResponseUpdate> FailSilently([EnumeratorCancellation] CancellationToken ct, params ChatResponseUpdate[] updates)
    {
        foreach (var u in updates)
        {
            await Task.Yield();
            yield return u;
        }
        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stream ends quietly without throwing when the timeout cancels ct
        }
    }
    static async IAsyncEnumerable<ChatResponseUpdate> FailsAfterFirst()
    {
        yield return Text("A ");
        await Task.Yield();
        throw new HttpRequestException("boom");
    }

    [Fact]
    public async Task HappyPath_SendsDeltasThenDone()
    {
        var fake = new FakeChatClient
        {
            OnStream = (_, _, _) => Updates(Text("A "), Text("credit note"), Finish(ChatFinishReason.Stop))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var events = await ReadEvents(response);
        Assert.Equal(["delta", "delta", "done"], events.Select(e => e.EventType));

        var done = JsonDocument.Parse(events[^1].Data).RootElement;
        Assert.True(Guid.TryParse(done.GetProperty("conversationId").GetString(), out _));
        Assert.False(done.GetProperty("isTruncated").GetBoolean());
    }

    [Fact]
    public async Task FailureAfterFirstDelta_Returns200WithErrorEvent_AndNoDone()
    {
        var fake = new FakeChatClient { OnStream = (_, _, _) => FailsAfterFirst() };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = await ReadEvents(response);

        Assert.Equal(["delta", "error"], events.Select(e => e.EventType));
        var error = JsonDocument.Parse(events[^1].Data).RootElement;
        Assert.Equal("The reply was interrupted.", error.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ProviderDownBeforeFirstEvent_Returns503_NotAStream()
    {
        var fake = new FakeChatClient { OnStream = (_, _, _) => throw new HttpRequestException("down") };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("The model service is unavailable.", error.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ModelQuietlyEnds_SendsDeltasThenError()
    {
        var fake = new FakeChatClient
        {
            OnStream = (_, _, _) => Updates(Text("A "), Text("B"))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var events = await ReadEvents(response);
        Assert.Equal(["delta", "delta", "error"], events.Select(e => e.EventType));

        var error = JsonDocument.Parse(events[^1].Data).RootElement;
        Assert.Equal("The reply was incomplete.", error.GetProperty("title").GetString());
        Assert.DoesNotContain(events, e => e.EventType == "done");
    }

    [Fact]
    public async Task ModelTimeoutsMidstream_SendsDeltaThenError()
    {
        var fake = new FakeChatClient
        {
            OnStream = (_, _, ct) => FailSilently(ct, Text("A "))
        };

        var client = _factory.ClientWith(fake, new Dictionary<string, string?>
        {
            ["Ai:TimeoutSeconds"] = "1"
        });

        var response = await client.PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var events = await ReadEvents(response);
        Assert.Equal(["delta", "error"], events.Select(e => e.EventType));

        var error = JsonDocument.Parse(events[^1].Data).RootElement;
        Assert.Equal("The reply was interrupted.", error.GetProperty("title").GetString());
        Assert.DoesNotContain(events, e => e.EventType == "done");
    }

    [Fact]
    public async Task ModelFinishWithLength_SendsDoneWithTruncatedTrue()
    {
        var fake = new FakeChatClient
        {
            OnStream = (_, _, _) => Updates(Text("A "), Finish(ChatFinishReason.Length))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/stream", new { message = "What is a credit note?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = await ReadEvents(response);
        Assert.Equal(["delta", "done"], events.Select(e => e.EventType));

        var done = JsonDocument.Parse(events[^1].Data).RootElement;
        Assert.True(done.GetProperty("isTruncated").GetBoolean());
    }
}
