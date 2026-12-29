using BillingAI.AI;
using BillingAI.Domain;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using System.Diagnostics;

namespace BillingAI.Api.Search;

public sealed record SearchResult(string DocumentId, double Score, string Content);

public sealed record SearchOutcome(
    ReferenceOutcome ReferenceOutcome,
    IReadOnlyList<string> References,
    IReadOnlyList<string> UnknownReferences,
    IReadOnlyList<SearchResult> Results);

public sealed class IndexNotReadyException()
    : Exception("Nothing is ingested for the current embedding profile.");

public sealed class SearchService(
    IEmbeddingGenerator<string, Embedding<float>> generator, IRetrievalStore store)
{
    public const string TelemetrySource = "BillingAI.Search";
    private static readonly ActivitySource Source = new(TelemetrySource);

    public Task<SearchOutcome> SearchAsync(string query, int top, CancellationToken ct) =>
        Traced("search", async activity =>
        {
            var profile = EmbeddingProfile.Gemma;
            var references = BillingReferences.Extract(query);

            var (profileId, known) = await Traced("search.lookup", async _ =>
            {
                var id = await store.FindProfileIdAsync(profile, ct) ?? throw new IndexNotReadyException();
                return (id, await store.FindKnownReferencesAsync(id, references, ct));
            });

            // UseOpenTelemetry on the generator creates the embedding span
            var embeddings = await generator.GenerateAsync([profile.FormatQuery(query)], cancellationToken: ct);
            var vector = embeddings[0].Vector;
            if (vector.Length != profile.Dimensions)
                throw new InvalidOperationException(
                    $"Expected {profile.Dimensions} dimensions, got {vector.Length}.");

            var hits = await Traced("search.query", _ =>
                store.SearchAsync(profileId, vector, top, references, includeGeneral: true, ct));

            var outcome = ReferenceMatch.Classify(references, known);

            // Counts and categories only: no query, reference numbers or document text
            activity?.SetTag("billing.search.top", top);
            activity?.SetTag("billing.search.reference_outcome", outcome.ToString());
            activity?.SetTag("billing.search.reference_count", references.Count);
            activity?.SetTag("billing.search.result_count", hits.Count);

            return new SearchOutcome(
                outcome,
                references,
                references.Except(known, StringComparer.OrdinalIgnoreCase).ToList(),
                hits.Select(h => new SearchResult(h.DocumentId, 1 - h.Distance, h.Content)).ToList());
        });

    // Runs the work inside a span and marks the span if it fails. No exception message is recorded
    private static async Task<T> Traced<T>(string name, Func<Activity?, Task<T>> work)
    {
        using var activity = Source.StartActivity(name);
        try
        {
            return await work(activity);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", ex.GetType().Name);
            throw;
        }
    }
}