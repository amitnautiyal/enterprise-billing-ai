using System.Diagnostics;
using System.Text.Json;
using BillingAI.AI;
using BillingAI.Infrastructure;
using Microsoft.Extensions.AI;
using OllamaSharp;
using BillingAI.Domain;
using Microsoft.Extensions.Configuration;

// Later sources win, so an environment variable (as in CI) overrides the user secret
var configuration = new ConfigurationBuilder()
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();

var connectionString = configuration.GetConnectionString("BillingAI")
    ?? throw new InvalidOperationException("Set ConnectionStrings:BillingAI in user secrets or the environment.");

var corpus = Load<Document>("evaluation/retrieval/corpus.json");
var queries = Load<Query>("evaluation/retrieval/queries.json");

var profile = EmbeddingProfile.Gemma;
var store = new SqlRetrievalStore(connectionString);
var profileId = await store.GetOrCreateProfileAsync(profile);

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), profile.ModelName);

var docs = await generator.GenerateAsync(corpus.Select(d => profile.FormatDocument(d.Text)));
var asked = await generator.GenerateAsync(queries.Select(q => profile.FormatQuery(q.Text)));

// The first database call pays for connecting and compiling, so keep it out of the timing
await store.SearchAsync(profileId, asked[0].Vector, corpus.Count);

var memory = new List<Outcome>();
var sql = new List<Outcome>();
var watch = new Stopwatch();
var largestDifference = 0.0;
var differentOrder = new List<string>();

for (var i = 0; i < queries.Count; i++)
{
    var inMemory = corpus
        .Select((d, j) => (d.Id, Score: (double)Similarity.Cosine(asked[i].Vector.Span, docs[j].Vector.Span)))
        .OrderByDescending(x => x.Score)
        .ThenBy(x => x.Id, StringComparer.Ordinal)
        .ToList();

    watch.Start();
    var hits = await store.SearchAsync(profileId, asked[i].Vector, corpus.Count);
    watch.Stop();

    if (hits.Count != corpus.Count)
        throw new InvalidDataException($"Expected {corpus.Count} rows, got {hits.Count}. Run ingestion first.");

    // Convert distance back to similarity, so both sides use the same scale
    var fromSql = hits.Select(h => (Id: h.DocumentId, Score: 1 - h.Distance)).ToList();

    var scores = inMemory.ToDictionary(x => x.Id, x => x.Score);
    largestDifference = Math.Max(largestDifference, fromSql.Max(x => Math.Abs(x.Score - scores[x.Id])));

    if (!inMemory.Select(x => x.Id).SequenceEqual(fromSql.Select(x => x.Id)))
        differentOrder.Add(queries[i].Id);

    memory.Add(new Outcome(queries[i], inMemory.Select(x => x.Id).ToList()));
    sql.Add(new Outcome(queries[i], fromSql.Select(x => x.Id).ToList()));
}

Report("In memory", memory);
Report("SQL exact", sql);
Console.WriteLine($"Largest score difference: {largestDifference:E2}");
Console.WriteLine($"Queries with a different order: {(differentOrder.Count == 0 ? "none" : string.Join(",", differentOrder))}");
Console.WriteLine($"Average SQL search: {watch.Elapsed.TotalMilliseconds / queries.Count:F1} ms");

var modes = new (string Name, bool Filter, bool General)[]
{
    ("no filter", false, false), ("strict", true, false), ("with general", true, true)
};

Console.WriteLine("\n--- Filter comparison ---");
foreach (var mode in modes)
{
    var outcomes = new List<Outcome>();
    for (var i = 0; i < queries.Count; i++)
    {
        var references = mode.Filter ? BillingReferences.Extract(queries[i].Text) : null;
        var hits = await store.SearchAsync(profileId, asked[i].Vector, corpus.Count, references, mode.General);
        outcomes.Add(new Outcome(queries[i], hits.Select(h => h.DocumentId).ToList()));
    }
    Report(mode.Name, outcomes);
}

// Cases the Day 2 set doesn't cover; kept out of queries.json so the baseline stays comparable
string[] probes =
[
    "Was I charged twice for invoice INV-9999?",
    "Was I charged twice for invoice 1002?",
    "I was charged twice for INV-1002. Will I get the money back?"
];
var probeVectors = await generator.GenerateAsync(probes.Select(profile.FormatQuery));

for (var i = 0; i < probes.Length; i++)
{
    var references = BillingReferences.Extract(probes[i]);
    var known = await store.FindKnownReferencesAsync(profileId, references);
    Console.WriteLine($"\n{probes[i]}  [{ReferenceMatch.Classify(references, known)}]");

    foreach (var mode in modes)
    {
        var hits = await store.SearchAsync(profileId, probeVectors[i].Vector, 3,
            mode.Filter ? references : null, mode.General);
        var top = string.Join("  ", hits.Select(h => $"{h.DocumentId} {1 - h.Distance:F3}"));
        Console.WriteLine($"  {mode.Name,-13} {(hits.Count == 0 ? "(nothing)" : top)}");
    }
}

// Same measures as Day 2; questions with no answer are left out
static void Report(string name, List<Outcome> all)
{
    var answerable = all.Where(o => o.Query.Relevant.Length > 0).ToList();
    Print($"{name}, all", answerable);
    Print($"{name}, identifier", answerable.Where(o => o.Query.Category == "identifier").ToList());
}

static void Print(string name, List<Outcome> group)
{
    double Recall(int k) => group.Average(o => RetrievalMetrics.RecallAtK(o.Ids, o.Query.Relevant.ToHashSet(), k));
    var mrr = group.Average(o => RetrievalMetrics.ReciprocalRank(o.Ids, o.Query.Relevant.ToHashSet()));
    var withTraps = group.Where(o => o.Query.Traps.Length > 0).ToList();
    var trapped = withTraps.Count(o => RetrievalMetrics.TrapOutranksRelevant(
        o.Ids, o.Query.Relevant.ToHashSet(), o.Query.Traps.ToHashSet()));

    Console.WriteLine($"{name,-22} n={group.Count,2}  R@1 {Recall(1):F2}  R@3 {Recall(3):F2}  " +
                      $"R@5 {Recall(5):F2}  MRR {mrr:F2}  traps {trapped}/{withTraps.Count}");
}

static List<T> Load<T>(string path) =>
    JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidDataException($"{path} is empty.");

record Document(string Id, string Text);
record Query(string Id, string Category, string Text, string[] Relevant, string[] Traps);
record Outcome(Query Query, List<string> Ids);