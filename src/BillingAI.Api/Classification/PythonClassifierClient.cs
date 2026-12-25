using System.Diagnostics;
using System.Net.Http.Json;
using BillingAI.Domain;

namespace BillingAI.Api.Classification;

// The logger is optional so the tests can build the client with just an HttpClient
public sealed class PythonClassifierClient(
    HttpClient http, ILogger<PythonClassifierClient>? logger = null)
{
    public async Task<PythonClassifyResponse> ClassifyAsync(string message, CancellationToken ct)
    {
        // The current request's trace ID: 32 hex characters, which Python's SAFE_ID accepts.
        // Use TraceId, not Activity.Id (that one is "00-<trace>-<span>-01", a different string).
        // With no active trace (for example a background job), fall back to a fresh ID
        var requestId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

        // We build the request ourselves because PostAsJsonAsync cannot add a header
        using var request = new HttpRequestMessage(HttpMethod.Post, "classify")
        {
            Content = JsonContent.Create(new { message })
        };
        request.Headers.Add("X-Request-ID", requestId);

        var started = Stopwatch.GetTimestamp();
        using var response = await http.SendAsync(request, ct);

        // What Python says it used. It should equal ours; a difference means it rejected our ID
        var pythonId = response.Headers.TryGetValues("X-Request-ID", out var values)
            ? values.FirstOrDefault() : null;

        // Fixed-value fields only: no message text, no response body
        logger?.LogInformation(
            "Python classify request={RequestId} python_request={PythonRequestId} status={Status} elapsed_ms={Elapsed:F0}",
            requestId, pythonId, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        if (!response.IsSuccessStatusCode)
        {
            throw new PythonServiceException(response.StatusCode, response.Headers.RetryAfter?.Delta);
        }

        var reply = await response.Content.ReadFromJsonAsync<PythonClassifyResponse>(PythonContractJson.Options, ct)
            ?? throw new InvalidOperationException("The classifier returned a null body.");

        reply.Validate();
        return reply;
    }
}
