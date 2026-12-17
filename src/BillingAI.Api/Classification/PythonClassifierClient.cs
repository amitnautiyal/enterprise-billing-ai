using System.Net.Http.Json;
using BillingAI.Domain;

namespace BillingAI.Api.Classification;

public sealed class PythonClassifierClient(HttpClient http)
{
    public async Task<BillingInquiry> ClassifyAsync(string message, CancellationToken ct)
    {
        // Relative path with no leading slash, so it combines with BaseAddress
        using var response = await http.PostAsJsonAsync("classify", new { message }, ct);

        // Temporary: Step 3 replaces this with real status mapping
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<BillingInquiry>(PythonContractJson.Options, ct)
            ?? throw new InvalidOperationException("The classifier returned a null body.");
    }
}