using System.Net;
using System.Text;
using System.Text.Json;
using BillingAI.Api.Classification;
using Xunit;

public class ContractTests
{
    // Answers every request with 200 and the given JSON
    private sealed class JsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
    }

    private static string Read(string relativePath)
    {
        // Tests run from bin/..., so walk upwards until we find the contracts folder
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "contracts", "billing-inquiry", relativePath);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException(relativePath);
    }

    // Goes through the real client, so we test the deserialisation production will use
    private static async Task Classify(string file)
    {
        using var http = new HttpClient(new JsonHandler(Read(file)))
        {
            BaseAddress = new Uri("http://test/")
        };
        await new PythonClassifierClient(http).ClassifyAsync("test", CancellationToken.None);
    }

    [Fact]
    public Task ValidPayloadIsAccepted() => Classify("valid/basic.json");

    [Theory]
    [InlineData("lowercase-category")]
    [InlineData("numeric-urgency")]
    [InlineData("string-boolean")]
    [InlineData("missing-needs-human")]
    [InlineData("null-references")]
    [InlineData("unknown-field")]
    public async Task InvalidPayloadIsRejected(string name) =>
        await Assert.ThrowsAsync<JsonException>(() => Classify($"invalid/{name}.json"));
}