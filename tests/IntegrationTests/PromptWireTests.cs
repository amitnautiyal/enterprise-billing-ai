using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

public class PromptWireTests
{
    [Fact]
    public async Task InProcessClassifier_SendsTheCanonicalPrompt()
    {
        var capture = new CapturingChatClient();

        // The real API and real InProcessClassifier; only the model client is replaced
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Classification:Provider", "InProcess");
            b.ConfigureTestServices(s => s.AddSingleton<IChatClient>(capture));
        });

        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/chat/structured", new { message = "Where is INV-1001?" });
        response.EnsureSuccessStatusCode();

        // Walk up from the build folder to find the contracts folder
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);

        var expected = File.ReadAllText(Path.Combine(dir.FullName, "contracts", "prompts", "inquiry-prompt.txt"));
        Assert.Equal(expected, capture.SystemPrompt);
        Assert.Equal<float?>(0f, capture.Temperature);
    }

    private sealed class CapturingChatClient : IChatClient
    {
        public string? SystemPrompt { get; private set; }
        public float? Temperature { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
        {
            Temperature = options?.Temperature;
            // The prompt may travel as a system message or as ChatOptions.Instructions
            SystemPrompt = messages.FirstOrDefault(m => m.Role == ChatRole.System)?.Text
                           ?? options?.Instructions;

            // A valid classification, so the endpoint completes normally
            const string json = """{"category":"Invoice","urgency":"Low","needsHuman":false,"references":[]}""";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) =>
            throw new NotSupportedException();   // the structured endpoint does not stream

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
