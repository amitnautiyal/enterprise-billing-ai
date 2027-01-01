using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BillingAI.AI;

public sealed record DocumentPlan(CorpusDocument Document, IReadOnlyList<string> References,
    byte[] DocumentHash, IReadOnlyList<DocumentChunk> ToEmbed, bool NeedsSave);

public static class IngestionPlanner
{
    // Compares a document with what is stored. storedHash is null for a new document
    public static DocumentPlan Create(CorpusDocument document, IReadOnlyList<string> references,
        EmbeddingProfile profile, byte[]? storedHash, IReadOnlyDictionary<string, byte[]>? storedVectors)
    {
        // Everything ingestion writes. JSON keeps the field boundaries unambiguous
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            document.Title,
            document.Type,
            Principals = document.Principals.Order(StringComparer.Ordinal),
            References = references.Order(StringComparer.Ordinal),
            Chunks = document.Chunks.Select(c => new { c.Heading, c.Text })
        }));

        // A chunk needs the model if it has no vector, or its vector was made from other text
        var toEmbed = document.Chunks
            .Where(c => storedVectors is null
                || !storedVectors.TryGetValue(c.Heading, out var old)
                || !old.SequenceEqual(VectorHash(profile, c)))
            .ToList();

        var needsSave = storedHash is null || !storedHash.SequenceEqual(hash) || toEmbed.Count > 0;

        return new DocumentPlan(document, references, hash, toEmbed, needsSave);
    }

    // Hash of exactly what is sent to the model, prefix included
    public static byte[] VectorHash(EmbeddingProfile profile, DocumentChunk chunk) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(profile.FormatDocument(chunk.Text)));
}