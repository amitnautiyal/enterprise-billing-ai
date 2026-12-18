using System.Net.Http.Json;
using BillingAI.Domain;

namespace BillingAI.Api.Classification;

public sealed class PythonClassifierClient(HttpClient http)
{
    public async Task<BillingInquiry> ClassifyAsync(string message, CancellationToken ct)
    {
        // Relative path with no leading slash, so it combines with BaseAddress
        using var response = await http.PostAsJsonAsync("classify", new { message }, ct);

            if (!response.IsSuccessStatusCode)
                throw new PythonServiceException(response.StatusCode, response.Headers.RetryAfter?.Delta);

        return await response.Content.ReadFromJsonAsync<BillingInquiry>(PythonContractJson.Options, ct)
            ?? throw new InvalidOperationException("The classifier returned a null body.");
    }
}