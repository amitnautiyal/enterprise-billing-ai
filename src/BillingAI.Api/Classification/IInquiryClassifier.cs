using BillingAI.Domain;

namespace BillingAI.Api.Classification;

// What a classifier returns. Model fields are null when the source doesn't report them
// (the Python service returns no token counts yet)
public sealed record ClassificationOutcome(
    BillingInquiry Inquiry, string? Model, string? FinishReason,
    long? InputTokens, long? OutputTokens);

// Thrown for ANY classification failure, already translated into what we tell the caller.
// The message is the fixed Reason, so it is safe to log. InnerException is for logs only
public sealed class ClassificationFailedException(FailureDecision decision, Exception? inner = null)
    : Exception(decision.Reason, inner)
{
    public FailureDecision Decision { get; } = decision;
}

public interface IInquiryClassifier
{
    Task<ClassificationOutcome> ClassifyAsync(string message, CancellationToken ct);
}
