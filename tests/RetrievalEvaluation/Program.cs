using System.Text.Json;
using BillingAI.AI;
using BillingAI.Domain;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OllamaSharp;

var configuration = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();
var connectionString = configuration.GetConnectionString("BillingAI")
    ?? throw new InvalidOperationException("Set ConnectionStrings:BillingAI in user secrets or the environment.");

// Tuning questions only. The held-out file is deliberately not read here
var questions = JsonSerializer.Deserialize<List<Question>>(
        File.ReadAllText("evaluation/rag/questions.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web))!
    .Where(q => q.Relevant.Length > 0)
    .ToList();

var documents = MarkdownChunker.LoadDirectory("corpus/documents");
var chunkCount = documents.Sum(d => d.Chunks.Count);
var principals = documents.ToDictionary(d => d.Id, d => d.Principals);

var profile = EmbeddingProfile.Gemma;
var profileId = await new SqlRetrievalStore(connectionString).GetOrCreateProfileAsync(profile);
var store = new SqlRagStore(connectionString);

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), profile.ModelName);
var vectors = await generator.GenerateAsync(questions.Select(q => profile.FormatQuery(q.Text)));

// Stop if the index doesn't hold exactly what the corpus holds
var indexed = await store.SearchAsync(profileId, vectors[0].Vector, 1000);
if (indexed.Count != chunkCount)
    throw new InvalidDataException($"Index has {indexed.Count} chunks, corpus has {chunkCount}. Run ingestion.");

Console.WriteLine($"{questions.Count} tuning questions, {chunkCount} chunks, model {profile.ModelName}");

foreach (var (name, filtered) in new[] { ("no filter", false), ("reference filter", true) })
{
    var rows = new List<(Question Question, List<string> Keys, int Forbidden)>();

    for (var i = 0; i < questions.Count; i++)
    {
        var references = filtered ? BillingReferences.Extract(questions[i].Text) : null;
        var hits = await store.SearchAsync(profileId, vectors[i].Vector, chunkCount, references);

        // What the caller holds, compared with each top-5 document's principals
        var caller = questions[i].Caller;
        string[] held = caller == "support" ? ["role:support"] : ["role:customer", $"customer:{caller}"];
        var forbidden = hits.Take(5).Count(h => !principals[h.DocumentId].Intersect(held).Any());

        rows.Add((questions[i], hits.Select(h => h.Key).ToList(), forbidden));
    }

    double Recall(int k) => rows.Average(r => RetrievalMetrics.RecallAtK(r.Keys, r.Question.Relevant.ToHashSet(), k));
    var mrr = rows.Average(r => RetrievalMetrics.ReciprocalRank(r.Keys, r.Question.Relevant.ToHashSet()));

    Console.WriteLine($"\n--- {name} ---");
    Console.WriteLine($"R@1 {Recall(1):F2}  R@3 {Recall(3):F2}  R@5 {Recall(5):F2}  MRR {mrr:F2}");
    Console.WriteLine($"Forbidden chunks in top 5: {rows.Sum(r => r.Forbidden)}, " +
                      $"across {rows.Count(r => r.Forbidden > 0)} questions");

    // Every question whose first result is wrong. IDs and section names only, no question text
    foreach (var r in rows.Where(r => !r.Question.Relevant.Contains(r.Keys[0])))
    {
        var rank = r.Keys.FindIndex(k => r.Question.Relevant.Contains(k)) + 1;
        Console.WriteLine($"  {r.Question.Id} {r.Question.Category,-10} first relevant at " +
                          $"{(rank == 0 ? "none" : rank)}; top: {string.Join(" | ", r.Keys.Take(3))}");
    }
}

record Question(string Id, string Category, string Caller, string Text, string[] Relevant);