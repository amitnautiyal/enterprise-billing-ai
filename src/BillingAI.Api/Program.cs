using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Net;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using BillingAI.Api;
using BillingAI.Api.Classification;
using BillingAI.Domain;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using BillingAI.Api.Search;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSingleton<ConversationStore>();
builder.Services.AddPythonClassifier();
builder.Services.AddInquiryClassifier();
builder.Services.AddSearch();

builder.Services.AddOptions<AiOptions>()
    .BindConfiguration("Ai")
    .ValidateDataAnnotations()
    .ValidateOnStart();

var limits = builder.Configuration.GetSection("Ai").Get<AiOptions>() ?? new AiOptions();
var searchLimits = builder.Configuration.GetSection("Search").Get<SearchOptions>() ?? new SearchOptions();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status503ServiceUnavailable;

    o.AddConcurrencyLimiter("model", c =>
    {
        c.PermitLimit = limits.MaxConcurrentCalls;
        c.QueueLimit = limits.MaxQueuedCalls;
        c.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

    o.AddConcurrencyLimiter(SearchRegistration.Limiter, c =>
    {
        c.PermitLimit = searchLimits.MaxConcurrentCalls;
        c.QueueLimit = searchLimits.MaxQueuedCalls;
        c.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });    

    o.OnRejected = async (ctx, ct) =>
    {
        // One handler serves both pools, so ask which policy the endpoint uses
        var isSearch = ctx.HttpContext.GetEndpoint()?.Metadata
            .GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == SearchRegistration.Limiter;

        ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(isSearch ? "SearchBulkhead" : "ModelBulkhead")
            .LogWarning("Request rejected: concurrency limit reached");

        ctx.HttpContext.Response.Headers["Retry-After"] = RetryAfter.Spread(
            isSearch ? searchLimits.RetryAfterSeconds : limits.RetryAfterSeconds).ToString();

        await Results.Problem(
                title: isSearch ? "Search is busy. Retry later." : "The model service is busy. Retry later.",
                statusCode: 503)
            .ExecuteAsync(ctx.HttpContext);
    };
});

const string AiSource = "BillingAI.Chat";

builder.Services.AddChatClient(sp =>
{
    var ai = sp.GetRequiredService<IOptions<AiOptions>>().Value;
    return new OllamaApiClient(new Uri(ai.Endpoint), ai.Model);
})
.UseOpenTelemetry(sourceName: AiSource);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("BillingAI.Api"))
    .WithTracing(t => t
        .AddSource(AiSource, SearchService.TelemetrySource)
        .AddAspNetCoreInstrumentation()
        .AddConsoleExporter())
    .WithMetrics(m => m
        .AddMeter(AiSource, SearchService.TelemetrySource)
        //.AddConsoleExporter()
        );

var app = builder.Build();
StartupConfiguration.Log(app.Logger, app.Configuration, app.Environment.EnvironmentName);
app.Logger.LogInformation("Prompt hash={PromptHash}", InquiryPromptText.Hash);
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapPost("/api/chat", async (
    ChatApiRequest request,
    IChatClient client,
    IOptions<AiOptions> options,
    ConversationStore store,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["message"] = ["Message is required, up to 4000 characters."]
        });
    }

    var id = request.ConversationId ?? Guid.NewGuid();
    ChatMessage[] history = [];

    if (request.ConversationId is not null)
    {
        var existing = store.Get(id);
        if (existing is null)
        {
            return Results.NotFound();
        }

        history = existing;
    }

    var userMessage = new ChatMessage(ChatRole.User, request.Message);

    List<ChatMessage> messages =
    [
        new(ChatRole.System, "You are a billing support assistant. If you lack data, say so."),
        .. history,
        userMessage
    ];

    var ai = options.Value;
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromSeconds(ai.TimeoutSeconds));

    ChatResponse response;
    try
    {
        response = await client.GetResponseAsync(
            messages,
            new ChatOptions { Temperature = ai.Temperature, MaxOutputTokens = ai.MaxOutputTokens },
            timeout.Token);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        app.Logger.LogInformation("Client cancelled the chat request");
        return Results.StatusCode(499);
    }
    catch (OperationCanceledException ex)
    {
        app.Logger.LogWarning(ex, "Model call timed out");
        return Results.Problem(title: "The model did not respond in time.", statusCode: 504);
    }
    catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
    {
        app.Logger.LogCritical(ex, "Model {Model} not found. Check configuration", ai.Model);
        return Results.Problem(title: "The chat service is misconfigured.", statusCode: 500);
    }
    catch (HttpRequestException ex)
    {
        app.Logger.LogError(ex, "Model provider call failed");
        return Results.Problem(title: "The model service is unavailable.", statusCode: 503);
    }

    // Save only after a successful call
    store.Save(id, [.. history, userMessage, new ChatMessage(ChatRole.Assistant, response.Text)]);

    return Results.Ok(new ChatApiResponse(
        id, response.Text, response.FinishReason == ChatFinishReason.Length,
        response.ModelId, response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount));
}).RequireRateLimiting("model");

app.MapPost("/api/chat/stream", async (
    ChatApiRequest request,
    IChatClient client,
    ConversationStore store,
    IOptions<AiOptions> options,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["message"] = ["Message is required, up to 4000 characters."]
        });
    }

    var id = request.ConversationId ?? Guid.NewGuid();
    ChatMessage[] history = [];

    if (request.ConversationId is not null)
    {
        var existing = store.Get(id);
        if (existing is null)
        {
            return Results.NotFound();
        }

        history = existing;
    }

    var ai = options.Value;

    var stream = StreamReply(client, store, ai, id, history, request.Message, app.Logger, ct)
        .GetAsyncEnumerator(ct);

    try
    {
        await stream.MoveNextAsync(); // wait for the first event before committing to 200
    }
    catch (Exception ex)
    {
        await stream.DisposeAsync();

        if (ct.IsCancellationRequested)
        {
            return Results.StatusCode(499);
        }

        app.Logger.LogError(ex, "Model stream failed before output started. Model {Model}", ai.Model);

        return ex switch
        {
            OperationCanceledException => Results.Problem(
                title: "The model did not respond in time.", statusCode: 504),
            HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => Results.Problem(
                title: "The chat service is misconfigured.", statusCode: 500),
            HttpRequestException => Results.Problem(
                title: "The model service is unavailable.", statusCode: 503),
            _ => Results.Problem(title: "The chat request failed.", statusCode: 500)
        };
    }

    return TypedResults.ServerSentEvents(Replay(stream));
}).RequireRateLimiting("model");

app.MapPost("/api/chat/structured", async (
    StructuredApiRequest request,
    IInquiryClassifier classifier,
    HttpContext http,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["message"] = ["Message is required, up to 4000 characters."]
        });
    }

    ClassificationOutcome outcome;
    try
    {
        outcome = await classifier.ClassifyAsync(request.Message, ct);
    }
    catch (ClassificationFailedException ex)
    {
        var d = ex.Decision;

        // The same ID we sent to Python (a trace ID when there is a trace)
        var traceId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;

        // A caller leaving is normal, so log it without the cancellation stack trace
        var cause = d.Status == 499 ? null : ex.InnerException;

        app.Logger.Log(d.Level, cause,
            "Classification failed: {Reason}, status {Status}, request={RequestId}",
            d.Reason, d.Status, traceId);

        if (d.Status == 499)
        {
            return Results.StatusCode(499);     // nobody is listening
        }

        if (d.RetryAfterSeconds is { } seconds)
        {
            http.Response.Headers.RetryAfter = RetryAfter.Spread(seconds).ToString();
        }

        return Results.Problem(title: d.Title, statusCode: d.Status,
            extensions: new Dictionary<string, object?> { ["traceId"] = traceId });
    }

    var (guarded, adjustments) = InquiryPolicy.Apply(outcome.Inquiry, request.Message);

    return Results.Ok(new StructuredApiResponse(
        guarded, adjustments, outcome.Model, outcome.FinishReason,
        outcome.InputTokens, outcome.OutputTokens));
}).RequireRateLimiting("model");

app.MapSearch();

static async IAsyncEnumerable<SseItem<object>> StreamReply(
    IChatClient client, ConversationStore store, AiOptions ai, Guid id,
    ChatMessage[] history, string message, ILogger logger,
    [EnumeratorCancellation] CancellationToken ct = default)
{
    // First line of the method, while the HTTP request span is current
    var requestActivity = Activity.Current;

    var userMessage = new ChatMessage(ChatRole.User, message);
    List<ChatMessage> messages =
    [
        new(ChatRole.System, "You are a billing support assistant. If you lack data, say so."),
        .. history,
        userMessage
    ];

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);

    timeout.CancelAfter(TimeSpan.FromSeconds(ai.TimeoutSeconds));

    var chatOptions = new ChatOptions
    {
        Temperature = ai.Temperature,
        MaxOutputTokens = ai.MaxOutputTokens
    };

    await using var source = client
        .GetStreamingResponseAsync(messages, chatOptions, timeout.Token)
        .GetAsyncEnumerator(timeout.Token);

    var updates = new List<ChatResponseUpdate>();
    var sentAny = false;

    while (true)
    {
        var hasNext = false;
        Exception? failure = null;

        try
        {
            hasNext = await source.MoveNextAsync();

            // Some providers end the stream quietly when the token is cancelled
            if (!hasNext && !updates.Any(u => u.FinishReason is not null))
            {
                timeout.Token.ThrowIfCancellationRequested();
            }
        }
        // Before the first event, let the endpoint map the exception to a status
        catch (Exception ex) when (sentAny && !ct.IsCancellationRequested)
        {
            failure = ex;
        }

        if (failure is not null)
        {
            requestActivity?.SetStatus(ActivityStatusCode.Error, "Model stream did not complete");
            requestActivity?.SetTag("billing.stream.outcome", "interrupted");

            logger.LogError(failure, "Model stream failed after output started");
            yield return new SseItem<object>(new { title = "The reply was interrupted." }, "error");
            yield break;
        }

        if (!hasNext)
        {
            break;
        }

        var update = source.Current;
        updates.Add(update);

        if (!string.IsNullOrEmpty(update.Text))
        {
            sentAny = true;
            yield return new SseItem<object>(new { text = update.Text }, "delta");
        }
    }

    var response = updates.ToChatResponse();

    // A stream that ends quietly with no finish reason is not a complete answer
    if (response.FinishReason is null)
    {
        requestActivity?.SetStatus(ActivityStatusCode.Error, "Model stream did not complete");
        requestActivity?.SetTag("billing.stream.outcome", "incomplete");

        logger.LogWarning("Model stream ended without a finish reason");
        yield return new SseItem<object>(new { title = "The reply was incomplete." }, "error");
        yield break;
    }

    store.Save(id, [.. history, userMessage, new ChatMessage(ChatRole.Assistant, response.Text)]);

    yield return new SseItem<object>(new
    {
        conversationId = id,
        isTruncated = response.FinishReason == ChatFinishReason.Length,
        model = response.ModelId,
        inputTokens = response.Usage?.InputTokenCount,
        outputTokens = response.Usage?.OutputTokenCount
    }, "done");
}

static async IAsyncEnumerable<SseItem<object>> Replay(IAsyncEnumerator<SseItem<object>> stream)
{
    try
    {
        do { yield return stream.Current; }
        while (await stream.MoveNextAsync());
    }
    finally
    {
        await stream.DisposeAsync();
    }
}

app.Run();

class ConversationStore
{
    private readonly ConcurrentDictionary<Guid, ChatMessage[]> _items = new();

    public ChatMessage[]? Get(Guid id) => _items.GetValueOrDefault(id);

    public void Save(Guid id, IEnumerable<ChatMessage> history) =>
        _items[id] = history.TakeLast(10).ToArray(); // last 5 exchanges
}

record ChatApiRequest(string Message, Guid? ConversationId);

record ChatApiResponse(
    Guid ConversationId, string Reply, bool IsTruncated, string? Model,
    long? InputTokens, long? OutputTokens);

class AiOptions
{
    [Required] public string Endpoint { get; set; } = "";
    [Required] public string Model { get; set; } = "";
    [Range(0.0, 2.0)] public float Temperature { get; set; } = 0.2f;
    [Range(1, 4096)] public int MaxOutputTokens { get; set; } = 300;
    [Range(1, 90)] public int TimeoutSeconds { get; set; } = 60;
    [Range(1, 64)] public int MaxConcurrentCalls { get; set; } = 2;
    [Range(0, 64)] public int MaxQueuedCalls { get; set; } = 2;
    [Range(1, 300)] public int RetryAfterSeconds { get; set; } = 10;
}

record StructuredApiRequest(string Message);

record StructuredApiResponse(
    BillingInquiry Result, List<string> Adjustments, string? Model, string? FinishReason,
    long? InputTokens, long? OutputTokens);

public partial class Program { }
