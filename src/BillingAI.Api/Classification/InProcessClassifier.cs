using System.Net;
using BillingAI.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace BillingAI.Api.Classification;

// internal because AiOptions is internal (it lives in Program.cs)
internal sealed class InProcessClassifier(IChatClient client, IOptions<AiOptions> options)
    : IInquiryClassifier
{
    public async Task<ClassificationOutcome> ClassifyAsync(string message, CancellationToken ct)
    {
        var ai = options.Value;

        // This classifier owns its deadline, so it can tell "caller left" from "we ran out of time"
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(ai.TimeoutSeconds));

        List<ChatMessage> messages =
        [
            new(ChatRole.System, InquiryPromptText.Value),
            new(ChatRole.User, message)
        ];

        ChatResponse<BillingInquiry> response;
        try
        {
            response = await client.GetResponseAsync<BillingInquiry>(
                messages,
                new ChatOptions { Temperature = 0f, MaxOutputTokens = ai.MaxOutputTokens },
                cancellationToken: timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw Fail(499, "The client closed the request.", LogLevel.Information, "caller_left");
        }
        catch (OperationCanceledException ex)
        {
            throw Fail(504, "The model did not respond in time.", LogLevel.Warning, "deadline", ex);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw Fail(500, "The chat service is misconfigured.", LogLevel.Critical, "model_not_found", ex);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(503, "The model service is unavailable.", LogLevel.Error, "provider_failed", ex);
        }

        // Never act on partial structured output
        if (response.FinishReason == ChatFinishReason.Length)
        {
            throw Fail(502, "The model's reply was cut off.", LogLevel.Warning, "truncated");
        }

        if (!response.TryGetResult(out var inquiry) || inquiry is null)
        {
            throw Fail(502, "The model returned an unusable result.", LogLevel.Warning, "schema_mismatch");
        }

        return new ClassificationOutcome(
            inquiry, response.ModelId, response.FinishReason?.Value,
            response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount);
    }

    private static ClassificationFailedException Fail(
        int status, string title, LogLevel level, string reason, Exception? inner = null) =>
        new(new FailureDecision(status, title, level, reason), inner);
}
