using System.Text.RegularExpressions;

namespace BillingAI.AI;

public sealed record DocumentChunk(string DocumentId, int Ordinal, string Heading, string Text)
{
    // Same form as the "relevant" labels in the question files
    public string Key => $"{DocumentId}#{Heading}";
}

public sealed record CorpusDocument(string Id, string Title, string Type,
    IReadOnlyList<string> Principals, IReadOnlyList<DocumentChunk> Chunks);

public static partial class MarkdownChunker
{
    // A guard, not a splitter: fail loudly instead of letting the model truncate a long section
    public const int MaxChunkCharacters = 2000;

    private static readonly string[] Keys = ["id", "title", "type", "access"];

    [GeneratedRegex(@"^(role:[a-z]+|customer:C[0-9]+)$")]
    private static partial Regex PrincipalPattern();

    public static List<CorpusDocument> LoadDirectory(string path)
    {
        var documents = Directory.GetFiles(path, "*.md")
            .Order(StringComparer.Ordinal)
            .Select(file => Parse(File.ReadAllText(file), Path.GetFileName(file)))
            .ToList();

        // An empty folder must never look like "every document was removed"
        if (documents.Count == 0)
            throw new InvalidDataException($"No documents found in {path}.");
        if (documents.DistinctBy(d => d.Id).Count() != documents.Count)
            throw new InvalidDataException($"Two files in {path} have the same id.");

        return documents;
    }

    // "source" is only used to name the file in error messages
    public static CorpusDocument Parse(string markdown, string source)
    {
        InvalidDataException Fail(string reason) => new($"{source}: {reason}");

        // Same chunks, and so the same hashes, whether Git checked out CRLF or LF
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');

        var end = lines[0] == "---" ? Array.IndexOf(lines, "---", 1) : -1;
        if (end < 0) throw Fail("front matter is missing or not closed.");

        var fields = new Dictionary<string, string>();
        foreach (var line in lines[1..end].Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var parts = line.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !Keys.Contains(parts[0]) || !fields.TryAdd(parts[0], parts[1]))
                throw Fail($"unknown, repeated or malformed front matter line '{line}'.");
        }

        string Required(string key) =>
            fields.TryGetValue(key, out var value) && value.Length > 0 ? value : throw Fail($"'{key}' is required.");

        var id = Required("id");
        var title = Required("title");
        var type = Required("type");

        var principals = fields.GetValueOrDefault("access", "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .ToList();
        if (principals.Any(p => !PrincipalPattern().IsMatch(p)))
            throw Fail("'access' contains an unrecognised principal.");

        var chunks = new List<DocumentChunk>();
        string? heading = null;
        var body = new List<string>();

        // Turns the section collected so far into a chunk
        void Close()
        {
            if (heading is null) return;

            var content = string.Join('\n', body).Trim();
            if (content.Length == 0) throw Fail($"section '{heading}' is empty.");
            if (chunks.Any(c => c.Heading == heading)) throw Fail($"heading '{heading}' is repeated.");

            var text = $"{title}\n{heading}\n\n{content}";
            if (text.Length > MaxChunkCharacters) throw Fail($"section '{heading}' is too long.");

            chunks.Add(new DocumentChunk(id, chunks.Count, heading, text));
        }

        foreach (var line in lines[(end + 1)..])
        {
            if (line.StartsWith("## "))
            {
                Close();
                heading = line[3..].Trim();
                body.Clear();
            }
            else if (heading is not null)
                body.Add(line);
            else if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith("# "))
                throw Fail("text before the first '##' heading would be lost.");
        }
        Close();

        if (chunks.Count == 0) throw Fail("no '##' sections.");

        return new CorpusDocument(id, title, type, principals, chunks);
    }
}