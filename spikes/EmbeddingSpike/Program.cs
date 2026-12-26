using System.Diagnostics;
using System.Text.Json;
using BillingAI.AI;
using Microsoft.Extensions.AI;
using OllamaSharp;

// Run from the repo root, because this path is relative
var dataFolder = "evaluation/retrieval";
var corpus = Load<Document>(Path.Combine(dataFolder, "corpus.json"));
var queries = Load<Query>(Path.Combine(dataFolder, "queries.json"));

// A mistyped ID in a label would silently lower recall, so fail early
var knownIds = corpus.Select(d => d.Id).ToHashSet();
var badIds = queries.SelectMany(q => q.Relevant.Concat(q.Traps)).Where(id => !knownIds.Contains(id)).ToList();
if (knownIds.Count != corpus.Count || badIds.Count > 0)
    throw new InvalidDataException($"Duplicate document ID, or unknown label: {string.Join(", ", badIds)}");

Console.WriteLine($"{corpus.Count} documents, {queries.Count} queries");

foreach (var model in new[] { "embeddinggemma", "nomic-embed-text" })
foreach (var usePrefix in new[] { false, true })
{
    using IEmbeddingGenerator<string, Embedding<float>> generator =
        new OllamaApiClient(new Uri("http://localhost:11434"), model);

    var (queryPrefix, docPrefix) = !usePrefix ? ("", "")
        : model.StartsWith("nomic") ? ("search_query: ", "search_document: ")
        : ("task: search result | query: ", "title: none | text: ");

    // Keep model load time out of the latency figure
    await generator.GenerateAsync(["warm up"]);

    var watch = Stopwatch.StartNew();
    var docs = await generator.GenerateAsync(corpus.Select(d => docPrefix + d.Text));
    var asked = await generator.GenerateAsync(queries.Select(q => queryPrefix + q.Text));
    watch.Stop();

    // Exact search: score every document for every query, best first
    var outcomes = queries.Select((q, i) => new Outcome(q, corpus
        .Select((d, j) => (d.Id, Score: Similarity.Cosine(asked[i].Vector.Span, docs[j].Vector.Span)))
        .OrderByDescending(x => x.Score)
        .ThenBy(x => x.Id, StringComparer.Ordinal)
        .ToList())).ToList();

    // Recall and MRR are undefined for questions with no answer
    var answerable = outcomes.Where(o => o.Query.Relevant.Length > 0).ToList();

    Console.WriteLine($"\n=== {model} prefix={usePrefix} ({watch.ElapsedMilliseconds} ms) ===");
    Report("ALL", answerable);
    foreach (var group in answerable.GroupBy(o => o.Query.Category))
        Report(group.Key, group.ToList());

    Console.WriteLine("  Imperfect queries:");
    foreach (var o in answerable)
    {
        var relevant = o.Query.Relevant.ToHashSet();
        var trapped = RetrievalMetrics.TrapOutranksRelevant(o.Ids, relevant, o.Query.Traps.ToHashSet());

        if (!trapped && RetrievalMetrics.ReciprocalRank(o.Ids, relevant) == 1
            && RetrievalMetrics.RecallAtK(o.Ids, relevant, 3) == 1)
            continue;

        var top = string.Join("  ", o.Ranked.Take(3).Select(x => $"{x.Id} {x.Score:F3}"));
        Console.WriteLine($"    {o.Query.Id} want {string.Join(",", relevant)} got {top}{(trapped ? "  TRAP" : "")}");
    }

    // Could a score threshold separate "no answer" from real answers?
    var weakest = answerable.Min(o => o.Ranked.First(x => o.Query.Relevant.Contains(x.Id)).Score);
    Console.WriteLine($"  Lowest score of a first relevant document: {weakest:F3}");
    foreach (var o in outcomes.Where(o => o.Query.Relevant.Length == 0))
        Console.WriteLine($"  No-answer {o.Query.Id}: top {o.Ranked[0].Id} {o.Ranked[0].Score:F3}");
}

// Prints the averages for one group of queries
static void Report(string name, List<Outcome> group)
{
    double Recall(int k) => group.Average(o => RetrievalMetrics.RecallAtK(o.Ids, o.Query.Relevant.ToHashSet(), k));
    var mrr = group.Average(o => RetrievalMetrics.ReciprocalRank(o.Ids, o.Query.Relevant.ToHashSet()));

    var withTraps = group.Where(o => o.Query.Traps.Length > 0).ToList();
    var trapped = withTraps.Count(o => RetrievalMetrics.TrapOutranksRelevant(
        o.Ids, o.Query.Relevant.ToHashSet(), o.Query.Traps.ToHashSet()));

    Console.WriteLine($"  {name,-11} n={group.Count,2}  R@1 {Recall(1):F2}  R@3 {Recall(3):F2}  " +
                      $"R@5 {Recall(5):F2}  MRR {mrr:F2}  traps {trapped}/{withTraps.Count}");
}

// Reads one of the JSON files into a list
static List<T> Load<T>(string path) =>
    JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidDataException($"{path} is empty.");

record Document(string Id, string Text);

record Query(string Id, string Category, string Text, string[] Relevant, string[] Traps);

// One query with every document ranked against it
record Outcome(Query Query, List<(string Id, float Score)> Ranked)
{
    public List<string> Ids { get; } = Ranked.Select(x => x.Id).ToList();
}