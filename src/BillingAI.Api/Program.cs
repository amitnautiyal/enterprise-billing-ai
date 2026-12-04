using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using System.Collections.Concurrent;
using System.Net;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSingleton<ConversationStore>();

builder.Services.AddOptions<AiOptions>()
    .BindConfiguration("Ai")
    .ValidateDataAnnotations()
    .ValidateOnStart();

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
        .AddSource(AiSource)
        .AddAspNetCoreInstrumentation()
        .AddConsoleExporter())
    .WithMetrics(m => m
        .AddMeter(AiSource)
        //.AddConsoleExporter()
        );

var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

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
        if (existing is null) return Results.NotFound();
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
});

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
}