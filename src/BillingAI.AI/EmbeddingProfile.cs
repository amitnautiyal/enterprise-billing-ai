namespace BillingAI.AI;

// Everything that must match between stored vectors and query vectors
public sealed record EmbeddingProfile(string ModelName, int Dimensions, string DocumentTemplate, string QueryTemplate)
{
    // The Day 2 choice
    public static EmbeddingProfile Gemma { get; } =
        new("embeddinggemma", 768, "title: none | text: {0}", "task: search result | query: {0}");

    public string FormatDocument(string text) => DocumentTemplate.Replace("{0}", text);

    public string FormatQuery(string text) => QueryTemplate.Replace("{0}", text);
}