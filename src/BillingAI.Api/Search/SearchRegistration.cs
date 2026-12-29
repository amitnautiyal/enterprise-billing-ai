using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Net;
using BillingAI.AI;
using BillingAI.Api.Classification;
using BillingAI.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace BillingAI.Api.Search;

record SearchApiRequest(string Query, int? Top);

class SearchOptions
{
    [Range(1, 60)] public int TimeoutSeconds { get; set; } = 15;
    [Range(1, 64)] public int MaxConcurrentCalls { get; set; } = 2;
    [Range(0, 64)] public int MaxQueuedCalls { get; set; } = 4;
    [Range(1, 300)] public int RetryAfterSeconds { get; set; } = 2;
}

internal static class SearchRegistration
{
    public const string Limiter = "search";

    public static IServiceCollection AddSearch(this IServiceCollection services)
    {
        services.AddOptions<SearchOptions>()
            .BindConfiguration("Search")
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddEmbeddingGenerator<string, Embedding<float>>(sp => new OllamaApiClient(
            new Uri(sp.GetRequiredService<IOptions<AiOptions>>().Value.Endpoint),
            EmbeddingProfile.Gemma.ModelName)).UseOpenTelemetry(sourceName: SearchService.TelemetrySource,
            configure: g => g.EnableSensitiveData = false);

        services.AddSingleton<IRetrievalStore>(sp => new SqlRetrievalStore(
            sp.GetRequiredService<IConfiguration>().GetConnectionString("BillingAI")
            ?? throw new InvalidOperationException("ConnectionStrings:BillingAI is not set.")));

        services.AddScoped<SearchService>();
        return services;
    }

    public static void MapSearch(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/search", async (
            SearchApiRequest request,
            SearchService search,
            IOptions<SearchOptions> options,
            ILogger<SearchService> logger,
            HttpContext http,
            CancellationToken ct) =>
        {
            var top = request.Top ?? 5;
            var errors = new Dictionary<string, string[]>();

            if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > 4000)
                errors["query"] = ["Query is required, up to 4000 characters."];
            if (top is < 1 or > 10)
                errors["top"] = ["Top must be between 1 and 10."];
            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            // One deadline for the database calls and the embedding call together
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));

            var traceId = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;

            IResult Fail(int status, string title)
            {
                if (status == 503)
                    http.Response.Headers.RetryAfter =
                        RetryAfter.Spread(options.Value.RetryAfterSeconds).ToString();

                return Results.Problem(title: title, statusCode: status,
                    extensions: new Dictionary<string, object?> { ["traceId"] = traceId });
            }

            // Order matters. SqlClient can report a cancelled command as SqlException,
            // so ask the tokens what happened before looking at the exception type
            try
            {
                return Results.Ok(await search.SearchAsync(request.Query, top, timeout.Token));
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                logger.LogInformation("Client cancelled the search request");
                return Results.StatusCode(499);
            }
            catch (Exception ex) when (timeout.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Search timed out, request={RequestId}", traceId);
                return Fail(504, "Search did not finish in time.");
            }
            catch (IndexNotReadyException ex)
            {
                logger.LogError(ex, "Search index is not ready, request={RequestId}", traceId);
                return Fail(503, "The search index is not ready.");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                logger.LogCritical(ex, "Embedding model not found, request={RequestId}", traceId);
                return Fail(500, "The search service is misconfigured.");
            }
            catch (HttpRequestException ex)
            {
                logger.LogError(ex, "Embedding provider call failed, request={RequestId}", traceId);
                return Fail(503, "The embedding service is unavailable.");
            }
            catch (SqlException ex)
            {
                logger.LogError(ex, "Search store failed, sql_error={SqlError}, request={RequestId}",
                    ex.Number, traceId);
                return Fail(503, "The search store is unavailable.");
            }
        }).RequireRateLimiting(Limiter);
}