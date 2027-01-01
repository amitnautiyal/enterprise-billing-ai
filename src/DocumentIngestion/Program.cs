using BillingAI.AI;
using BillingAI.Domain;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OllamaSharp;

// Later sources win, so an environment variable (as in CI) overrides the user secret
var configuration = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();

var connectionString = configuration.GetConnectionString("BillingAI")
    ?? throw new InvalidOperationException("Set ConnectionStrings:BillingAI in user secrets or the environment.");

// Run from the repo root. Every file is parsed before anything is changed
var documents = MarkdownChunker.LoadDirectory("corpus/documents");

var profile = EmbeddingProfile.Gemma;
var profileId = await new SqlRetrievalStore(connectionString).GetOrCreateProfileAsync(profile);
var store = new SqlRagStore(connectionString);
var state = await store.GetStateAsync(profileId);

// 1. Removals first: they need no model
var removed = state.Keys.Except(documents.Select(d => d.Id)).ToList();
foreach (var id in removed)
    await store.DeleteAsync(id);

var plans = documents.Select(document =>
{
    // References belong to the whole document; each chunk's text includes the title
    var references = document.Chunks.SelectMany(c => BillingReferences.Extract(c.Text)).Distinct().ToList();
    state.TryGetValue(document.Id, out var old);
    return IngestionPlanner.Create(document, references, profile, old?.SourceHash, old?.VectorHashes);
}).ToList();

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), profile.ModelName);

// 2. Then saves that need no model (false sorts before true), so an outage can't delay them
var saved = 0;
var embedded = 0;
foreach (var plan in plans.Where(p => p.NeedsSave).OrderBy(p => p.ToEmbed.Count > 0))
{
    var embeddings = new Dictionary<string, NewEmbedding>();

    // 3. Call the model before the transaction opens
    if (plan.ToEmbed.Count > 0)
    {
        var vectors = await generator.GenerateAsync(plan.ToEmbed.Select(c => profile.FormatDocument(c.Text)));

        foreach (var (chunk, embedding) in plan.ToEmbed.Zip(vectors))
        {
            if (embedding.Vector.Length != profile.Dimensions)
                throw new InvalidDataException(
                    $"{chunk.Key}: expected {profile.Dimensions} dimensions, got {embedding.Vector.Length}.");

            embeddings[chunk.Heading] = new NewEmbedding(
                IngestionPlanner.VectorHash(profile, chunk), embedding.Vector);
        }
    }

    await store.SaveAsync(profileId, plan.Document, plan.DocumentHash, plan.References, embeddings);
    saved++;
    embedded += embeddings.Count;
}

Console.WriteLine($"{documents.Count} documents, {documents.Sum(d => d.Chunks.Count)} chunks: " +
                  $"{saved} saved, {documents.Count - saved} unchanged, {removed.Count} removed; " +
                  $"{embedded} chunks embedded");