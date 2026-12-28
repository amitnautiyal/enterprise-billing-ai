using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BillingAI.AI;
using BillingAI.Domain;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using OllamaSharp;

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__BillingAI")
    ?? throw new InvalidOperationException("Set ConnectionStrings__BillingAI first.");

// Run from the repo root, because this path is relative
var corpus = JsonSerializer.Deserialize<List<SourceDocument>>(
    File.ReadAllText("evaluation/retrieval/corpus.json"),
    new JsonSerializerOptions(JsonSerializerDefaults.Web))
    ?? throw new InvalidDataException("The corpus is empty.");

var profile = EmbeddingProfile.Gemma;
var store = new SqlRetrievalStore(connectionString);
var profileId = await store.GetOrCreateProfileAsync(profile);
var stored = await store.GetSourceHashesAsync(profileId);

// Hash exactly what is sent to the model, prefix included
byte[] Hash(SourceDocument d) => SHA256.HashData(Encoding.UTF8.GetBytes(profile.FormatDocument(d.Text)));

var changed = corpus
    .Where(d => !stored.TryGetValue(d.Id, out var old) || !old.SequenceEqual(Hash(d)))
    .ToList();

// Call the model before writing, so no transaction stays open while it runs
var embeddings = new Dictionary<string, NewEmbedding>();
if (changed.Count > 0)
{
    using IEmbeddingGenerator<string, Embedding<float>> generator =
        new OllamaApiClient(new Uri("http://localhost:11434"), profile.ModelName);

    var result = await generator.GenerateAsync(changed.Select(d => profile.FormatDocument(d.Text)));

    foreach (var (document, embedding) in changed.Zip(result))
    {
        if (embedding.Vector.Length != profile.Dimensions)
            throw new InvalidDataException(
                $"{document.Id}: expected {profile.Dimensions} dimensions, got {embedding.Vector.Length}.");

        embeddings[document.Id] = new NewEmbedding(Hash(document), embedding.Vector);
    }
}

var referenceCount = 0;
foreach (var d in corpus)
{
    var references = BillingReferences.Extract(d.Text);
    referenceCount += references.Count;
    await store.SaveDocumentAsync(profileId, d.Id, d.Text, references, embeddings.GetValueOrDefault(d.Id));
}

Console.WriteLine($"{corpus.Count} documents: {embeddings.Count} embedded, " +
                  $"{corpus.Count - embeddings.Count} unchanged; {referenceCount} references");

// Report, rather than delete, rows that are no longer in the corpus
var extra = (await store.GetDocumentIdsAsync()).Except(corpus.Select(d => d.Id)).ToList();
if (extra.Count > 0)
    Console.WriteLine($"WARNING: in the database but not in the corpus: {string.Join(", ", extra)}");

record SourceDocument(string Id, string Text);