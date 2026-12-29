using BillingAI.AI;

namespace BillingAI.Infrastructure;

// The read side of the retrieval store. Ingestion's write methods stay off this interface
public interface IRetrievalStore
{
    Task<int?> FindProfileIdAsync(EmbeddingProfile profile, CancellationToken ct = default);

    Task<List<string>> FindKnownReferencesAsync(int profileId, IReadOnlyList<string> references,
        CancellationToken ct = default);

    Task<List<SearchHit>> SearchAsync(int profileId, ReadOnlyMemory<float> query, int top,
        IReadOnlyList<string>? references = null, bool includeGeneral = false, CancellationToken ct = default);
}