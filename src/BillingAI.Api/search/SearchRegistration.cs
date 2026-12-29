using BillingAI.AI;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace BillingAI.Api.Search;

record SearchApiRequest(string Query, int? Top);

internal static class SearchRegistration
{
    public static IServiceCollection AddSearch(this IServiceCollection services)
    {
        // Same Ollama endpoint as chat; the model comes from the profile, so it can't drift
        services.AddEmbeddingGenerator<string, Embedding<float>>(sp => new OllamaApiClient(
            new Uri(sp.GetRequiredService<IOptions<AiOptions>>().Value.Endpoint),
            EmbeddingProfile.Gemma.ModelName));

        // Checked on first use, so chat still runs on a machine without SQL Server
        services.AddSingleton<IRetrievalStore>(sp => new SqlRetrievalStore(
            sp.GetRequiredService<IConfiguration>().GetConnectionString("BillingAI")
            ?? throw new InvalidOperationException("ConnectionStrings:BillingAI is not set.")));

        services.AddScoped<SearchService>();
        return services;
    }

    public static void MapSearch(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/search", async (SearchApiRequest request, SearchService search, CancellationToken ct) =>
        {
            var top = request.Top ?? 5;
            var errors = new Dictionary<string, string[]>();

            if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > 4000)
                errors["query"] = ["Query is required, up to 4000 characters."];
            if (top is < 1 or > 10)
                errors["top"] = ["Top must be between 1 and 10."];

            return errors.Count > 0
                ? Results.ValidationProblem(errors)
                : Results.Ok(await search.SearchAsync(request.Query, top, ct));
        });
}