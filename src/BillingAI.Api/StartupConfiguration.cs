using BillingAI.AI;
using BillingAI.Api.Classification;
using BillingAI.Api.Search;

namespace BillingAI.Api;

internal static class StartupConfiguration
{
    // Writes one line with the effective, non-secret configuration.
    // It binds WITHOUT validating, so the values appear even when they are why startup will fail.
    public static void Log(ILogger logger, IConfiguration config, string environment)
    {
        var ai = config.GetSection("Ai").Get<AiOptions>() ?? new AiOptions();
        var classification = config.GetSection("Classification").Get<ClassificationOptions>() ?? new ClassificationOptions();
        var python = config.GetSection("PythonClassifier").Get<PythonClassifierOptions>() ?? new PythonClassifierOptions();

        // An allow-list: every field is named here on purpose. Never log a whole options object
        logger.LogInformation(
            "Effective configuration: environment={Environment} classifier={Provider} " +
            "ai_endpoint={AiEndpoint} model={Model} temperature={Temperature} max_output_tokens={MaxOutputTokens} " +
            "timeout_s={TimeoutSeconds} limiter_permits={Permits} limiter_queue={Queue} limiter_retry_after_s={RetryAfter} " +
            "python_endpoint={PythonEndpoint} python_clocks_s={PythonExpected}/{PythonEndpointClock}/{PythonHttpClock} " +
            "python_default_retry_after_s={PythonRetryAfter}",
            environment, classification.Provider,
            HostOnly(ai.Endpoint), ai.Model, ai.Temperature, ai.MaxOutputTokens,
            ai.TimeoutSeconds, ai.MaxConcurrentCalls, ai.MaxQueuedCalls, ai.RetryAfterSeconds,
            HostOnly(python.BaseUrl),
            python.ExpectedPythonTimeoutSeconds, python.EndpointTimeoutSeconds, python.HttpClientTimeoutSeconds,
            python.DefaultRetryAfterSeconds);

            var search = config.GetSection("Search").Get<SearchOptions>() ?? new SearchOptions();

            // Says whether a connection string exists, never what it is
            logger.LogInformation(
                "Search configuration: timeout_s={TimeoutSeconds} limiter_permits={Permits} limiter_queue={Queue} " +
                "limiter_retry_after_s={RetryAfter} embedding_model={EmbeddingModel} store_configured={StoreConfigured}",
                search.TimeoutSeconds, search.MaxConcurrentCalls, search.MaxQueuedCalls, search.RetryAfterSeconds,
                EmbeddingProfile.Gemma.ModelName,
                !string.IsNullOrWhiteSpace(config.GetConnectionString("BillingAI")));
    }

    // Host and port only. A URL can carry credentials in its user-info part (http://user:pass@host)
    private static string HostOnly(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? $"{uri.Host}:{uri.Port}" : "(not a valid URL)";
}
