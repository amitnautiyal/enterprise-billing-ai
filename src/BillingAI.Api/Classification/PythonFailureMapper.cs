using System.Text.Json;

namespace BillingAI.Api.Classification;

// Reason is for our logs. Status, Title and RetryAfterSeconds are for the caller
public sealed record FailureDecision(
    int Status, string Title, LogLevel Level, string Reason, int? RetryAfterSeconds = null);

public static class PythonFailureMapper
{
    const string Timeout = "The model did not respond in time.";
    const string Unavailable = "The model service is unavailable.";
    const string Unusable = "The model returned an unusable result.";
    const string Failed = "The classification failed.";

    public static FailureDecision Map(
        Exception ex, CancellationToken caller, CancellationToken deadline, int defaultRetryAfter)
    {
        switch (ex)
        {
            case OperationCanceledException oce:
                var clock = ClassifierClocks.Identify(oce, caller, deadline);
                return clock == ClassifierClock.Caller
                    ? new(499, "The client closed the request.", LogLevel.Information, "caller_left")
                    : new(504, Timeout, LogLevel.Error, $"clock_{clock}");

            // No response at all: refused, DNS, connection reset
            case HttpRequestException:
                return new(503, Unavailable, LogLevel.Error, "python_unreachable", defaultRetryAfter);

            // A 200 whose body broke the contract
            case JsonException:
                return new(502, Unusable, LogLevel.Error, "contract_violation");

            case PythonServiceException p:
                return (int)p.StatusCode switch
                {
                    503 => new(503, Unavailable, LogLevel.Warning, "python_503",
                               Seconds(p.RetryAfter, defaultRetryAfter)),
                    504 => new(504, Timeout, LogLevel.Error, "python_504"),
                    500 => new(500, Failed, LogLevel.Error, "python_500"),
                    422 => new(500, Failed, LogLevel.Error, "python_rejected_our_request"),
                    var other => new(502, Unusable, LogLevel.Error, $"python_{other}")
                };

            default:
                return new(500, Failed, LogLevel.Error, "unexpected");
        }
    }

    // Upstream suggests the wait, but we bound what we pass on to our own callers
    static int Seconds(TimeSpan? upstream, int fallback) =>
        upstream is { } delay ? (int)Math.Clamp(delay.TotalSeconds, 1, 300) : fallback;
}
