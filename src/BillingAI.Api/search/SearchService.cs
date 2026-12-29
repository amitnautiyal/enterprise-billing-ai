using BillingAI.AI;
using BillingAI.Domain;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;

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
    public async Task<SearchOutcome> SearchAsync(string query, int top, CancellationToken ct)
    {
        var profile = EmbeddingProfile.Gemma;
        var references = BillingReferences.Extract(query);

        // Database checks first: no point embedding if there is nothing to search
        var profileId = await store.FindProfileIdAsync(profile, ct) ?? throw new IndexNotReadyException();
        var known = await store.FindKnownReferencesAsync(profileId, references, ct);

        var embeddings = await generator.GenerateAsync([profile.FormatQuery(query)], cancellationToken: ct);
        var vector = embeddings[0].Vector;
        if (vector.Length != profile.Dimensions)
            throw new InvalidOperationException(
                $"Expected {profile.Dimensions} dimensions, got {vector.Length}.");

        var hits = await store.SearchAsync(profileId, vector, top, references, includeGeneral: true, ct);

        return new SearchOutcome(
            ReferenceMatch.Classify(references, known),
            references,
            references.Except(known, StringComparer.OrdinalIgnoreCase).ToList(),
            hits.Select(h => new SearchResult(h.DocumentId, 1 - h.Distance, h.Content)).ToList());
    }
}