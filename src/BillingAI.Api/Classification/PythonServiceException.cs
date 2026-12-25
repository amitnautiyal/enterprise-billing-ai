using System.Net;

namespace BillingAI.Api.Classification;

// Carries only the status and Retry-After. We never read the error body,
// so upstream text cannot leak into a response or a log
public sealed class PythonServiceException(HttpStatusCode statusCode, TimeSpan? retryAfter)
    : Exception($"Classifier service returned {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
