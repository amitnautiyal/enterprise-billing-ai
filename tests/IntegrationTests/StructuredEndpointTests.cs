using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

public class StructuredEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public StructuredEndpointTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task ModelSaysOtherButReferencePresent_GuardEscalates_Returns200()
    {
        var fake = new FakeChatClient
        {
            OnResponse = (_, _, _) => Task.FromResult(FakeChatClient.Reply(
                """{"category":"Other","urgency":"Low","references":[],"needsHuman":false,"summary":"x"}""",
                ChatFinishReason.Stop))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/structured", new { message = "Where is invoice INV-1001?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var result = body.GetProperty("result");
        Assert.Equal("Invoice", result.GetProperty("category").GetString());
        Assert.True(result.GetProperty("needsHuman").GetBoolean());
        Assert.True(body.GetProperty("adjustments").GetArrayLength() > 0);
    }

    [Fact]
    public async Task ModelOutputTruncated_Returns502_AndDoesNotActOnPartialOutput()
    {
        var fake = new FakeChatClient
        {
            OnResponse = (_, _, _) => Task.FromResult(FakeChatClient.Reply(
                """{"category":"Inv""", ChatFinishReason.Length))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/structured", new { message = "Where is invoice INV-1001?" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("The model's reply was cut off.", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ProviderDown_Returns503()
    {
        var fake = new FakeChatClient
        {
            OnResponse = (_, _, _) => Task.FromException<ChatResponse>(new HttpRequestException("down"))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/structured", new { message = "Where is invoice INV-1001?" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("The model service is unavailable.", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ModelNotFound_Returns500()
    {
        var fake = new FakeChatClient
        {
            OnResponse = (_, _, _) => Task.FromException<ChatResponse>(new HttpRequestException("not found", null, HttpStatusCode.NotFound))
        };

        var response = await _factory.ClientWith(fake).PostAsJsonAsync(
            "/api/chat/structured", new { message = "Where is invoice INV-1001?" });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("The chat service is misconfigured.", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ModelExceedsDeadline_Returns504()
    {
        var fake = new FakeChatClient
        {
            OnResponse = async (_, _, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return FakeChatClient.Reply("unreachable", ChatFinishReason.Stop);
            }
        };

        var client = _factory.ClientWith(fake, new Dictionary<string, string?>
        {
            ["Ai:TimeoutSeconds"] = "1"
        });

        var response = await client.PostAsJsonAsync(
            "/api/chat/structured",
            new { message = "Where is invoice INV-1001?" });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("The model did not respond in time.", problem.GetProperty("title").GetString());
    }
}
