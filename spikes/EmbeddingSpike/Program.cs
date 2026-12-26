using Microsoft.Extensions.AI;
using OllamaSharp;
using BillingAI.AI;

var model = args.Length > 0 ? args[0] : "embeddinggemma";
var usePrefix = args.Length > 1 && args[1] == "prefix";

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), model);

string[] inputs =
[
    "I was charged twice for invoice INV-1001",             // query
    "My card shows a duplicate payment for the same bill",  // A
    "I was not charged for invoice INV-1001",               // B: negation
    "Where can I download invoice INV-1002?",               // C
    "What are your office hours?",                          // D
    "Why was my bank account debited two times?",           // E: paraphrase, few shared words
    "I was charged twice for invoice INV-1002"              // F: only the invoice number differs
];

// Each model was trained with its own wording for queries and for documents
var (queryPrefix, docPrefix) = !usePrefix ? ("", "")
    : model.StartsWith("nomic") ? ("search_query: ", "search_document: ")
    : ("task: search result | query: ", "title: none | text: ");

// Index 0 is the query; everything else is treated as a stored document
var toEmbed = inputs.Select((text, i) => (i == 0 ? queryPrefix : docPrefix) + text).ToArray();
var result = await generator.GenerateAsync(toEmbed);

Console.WriteLine($"{model} prefix={usePrefix}");
var query = result[0].Vector.ToArray();
var ranked = Enumerable.Range(1, inputs.Length - 1)
    .Select(i => (Label: "ABCDEF"[i - 1], Text: inputs[i],
                  Score: Similarity.Cosine(query, result[i].Vector.Span)))
    .OrderByDescending(r => r.Score);

foreach (var r in ranked)
    Console.WriteLine($"{r.Label} {r.Score:F4}  {r.Text}");