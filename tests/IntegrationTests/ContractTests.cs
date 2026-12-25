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

    // Tests run from bin/..., so walk upwards until we find the contracts folder
    private static string ContractsFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "contracts", "billing-inquiry");
            if (Directory.Exists(path))
            {
                return path;
            }
        }
        throw new DirectoryNotFoundException("contracts/billing-inquiry");
    }

    private static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(ContractsFolder(), relativePath));

    // Every file in the folder becomes a test case, so a new payload can't be forgotten
    public static TheoryData<string> ValidNames() => Names("valid");
    public static TheoryData<string> InvalidNames() => Names("invalid");

    private static TheoryData<string> Names(string kind)
    {
        var names = Directory.GetFiles(Path.Combine(ContractsFolder(), kind), "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Order()
            .ToList();

        // An empty theory passes silently, which is exactly the failure we just met
        Assert.NotEmpty(names);

        var data = new TheoryData<string>();
        foreach (var name in names)
        {
            data.Add(name);
        }

        return data;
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

    [Theory, MemberData(nameof(ValidNames))]
    public Task ValidPayloadsParse(string name) => Classify($"valid/{name}.json");

    [Theory, MemberData(nameof(InvalidNames))]
    public async Task InvalidPayloadIsRejected(string name) =>
        await Assert.ThrowsAsync<JsonException>(() => Classify($"invalid/{name}.json"));
}
