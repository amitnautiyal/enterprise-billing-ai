using Microsoft.Extensions.Options;

namespace BillingAI.Api.Classification;

public sealed class PythonInquiryClassifier(
    PythonClassifierClient client, IOptions<PythonClassifierOptions> options) : IInquiryClassifier
{
    public async Task<ClassificationOutcome> ClassifyAsync(string message, CancellationToken ct)
    {
        var o = options.Value;

        // Clock 2 of 3 from Step 1: longer than Python's own deadline, shorter than HttpClient's
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(o.EndpointTimeoutSeconds));

        try
        {
            var inquiry = await client.ClassifyAsync(message, deadline.Token);

            // The Python response has no model name or token counts yet, so they stay null.
            // Adding them later is an "expand" step: .NET accepts them first, then Python sends them
            return new ClassificationOutcome(inquiry, null, null, null, null);
        }
        catch (Exception ex)
        {
            // One place turns every failure into our own decision (Step 3b)
            throw new ClassificationFailedException(
                PythonFailureMapper.Map(ex, ct, deadline.Token, o.DefaultRetryAfterSeconds), ex);
        }
    }
}