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
            var reply = await client.ClassifyAsync(message, deadline.Token);

            // Model name and token counts as reported by the Python service (null if it sent none).
            // FinishReason stays null: Python only returns on "stop" and rejects anything else
            return new ClassificationOutcome(
                reply.ToInquiry(), reply.Model, null, reply.Usage?.InputTokens, reply.Usage?.OutputTokens);
        }
        catch (Exception ex)
        {
            // One place turns every failure into our own decision (Step 3b)
            throw new ClassificationFailedException(
                PythonFailureMapper.Map(ex, ct, deadline.Token, o.DefaultRetryAfterSeconds), ex);
        }
    }
}
