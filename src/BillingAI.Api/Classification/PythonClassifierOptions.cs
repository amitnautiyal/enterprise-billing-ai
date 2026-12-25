using System.ComponentModel.DataAnnotations;

namespace BillingAI.Api.Classification;

public sealed class PythonClassifierOptions : IValidatableObject
{
    [Required] public string BaseUrl { get; set; } = "http://127.0.0.1:8000/";

    // A copy of CLASSIFIER_TIMEOUT_SECONDS in the Python service. Changing it here
    // does NOT change Python. It is only used for the startup check below.
    [Range(1, 300)] public int ExpectedPythonTimeoutSeconds { get; set; } = 60;

    // How long our API endpoint waits for Python before cancelling and returning 504
    [Range(1, 330)] public int EndpointTimeoutSeconds { get; set; } = 65;

    // Assigned to HttpClient.Timeout. Last resort if the endpoint's cancellation never arrives
    [Range(1, 360)] public int HttpClientTimeoutSeconds { get; set; } = 70;

    // Used when Python says 503 without a Retry-After, or can't be reached at all
    [Range(1, 300)] public int DefaultRetryAfterSeconds { get; set; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (EndpointTimeoutSeconds <= ExpectedPythonTimeoutSeconds)
        {
            yield return new(
                "EndpointTimeoutSeconds must be greater than ExpectedPythonTimeoutSeconds.",
                [nameof(EndpointTimeoutSeconds)]);
        }

        if (HttpClientTimeoutSeconds <= EndpointTimeoutSeconds)
        {
            yield return new(
                "HttpClientTimeoutSeconds must be greater than EndpointTimeoutSeconds.",
                [nameof(HttpClientTimeoutSeconds)]);
        }
    }
}
