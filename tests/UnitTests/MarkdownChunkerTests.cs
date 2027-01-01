using System.Text.Json;
using BillingAI.AI;

namespace BillingAI.UnitTests;

public class MarkdownChunkerTests
{
    private static string Doc(string body = "## One\n\nFirst.\n\n## Two\n\nSecond.",
        string access = "access: role:support, customer:C001") =>
        $"---\nid: D1\ntitle: Title\ntype: faq\n{access}\n---\n\n# Title\n\n{body}\n";

    [Fact]
    public void Parse_MakesOneChunkPerSection()
    {
        var document = MarkdownChunker.Parse(Doc(), "test.md");

        Assert.Equal(["role:support", "customer:C001"], document.Principals);
        Assert.Equal(["D1#One", "D1#Two"], document.Chunks.Select(c => c.Key));
        Assert.Equal("Title\nOne\n\nFirst.", document.Chunks[0].Text);
    }

    [Fact]
    public void Parse_GivesSameChunksForCrlfAndLf() =>
        Assert.Equal(
            MarkdownChunker.Parse(Doc(), "lf.md").Chunks,
            MarkdownChunker.Parse(Doc().Replace("\n", "\r\n"), "crlf.md").Chunks);

    [Theory]
    [InlineData("")]
    [InlineData("access:")]
    public void Parse_GrantsNobodyWithoutAccess(string access) =>
        Assert.Empty(MarkdownChunker.Parse(Doc(access: access), "test.md").Principals);

    [Theory]
    [InlineData("## A\n\nx", "acess: role:support")]                       // misspelt key
    [InlineData("## A\n\nx", "access: support")]                           // not a principal
    [InlineData("## A\n\nx\n\n## A\n\ny", "access: role:support")]         // repeated heading
    [InlineData("Intro.\n\n## A\n\nx", "access: role:support")]            // text would be lost
    [InlineData("## A\n\n## B\n\ny", "access: role:support")]              // empty section
    public void Parse_RejectsBadInput(string body, string access) =>
        Assert.Throws<InvalidDataException>(() => MarkdownChunker.Parse(Doc(body, access), "test.md"));

    [Fact]
    public void Parse_RejectsOverlongSection() =>
        Assert.Throws<InvalidDataException>(() => MarkdownChunker.Parse(
            Doc("## A\n\n" + new string('x', MarkdownChunker.MaxChunkCharacters)), "test.md"));

    [Fact]
    public void Corpus_Has12DocumentsAnd27Chunks()
    {
        var documents = LoadCorpus();

        Assert.Equal(12, documents.Count);
        Assert.Equal(27, documents.Sum(d => d.Chunks.Count));
    }

    // Checks that labels exist; it scores nothing, so it is safe for the held-out file
    [Fact]
    public void QuestionLabels_AllMatchAChunk()
    {
        var keys = LoadCorpus().SelectMany(d => d.Chunks).Select(c => c.Key).ToHashSet();

        foreach (var file in new[] { "questions.json", "questions-heldout.json" })
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "evaluation", "rag", file)));
            foreach (var question in json.RootElement.EnumerateArray())
                foreach (var label in question.GetProperty("relevant").EnumerateArray())
                    Assert.Contains(label.GetString()!, keys);
        }
    }

    private static List<CorpusDocument> LoadCorpus() =>
        MarkdownChunker.LoadDirectory(Path.Combine(Root(), "corpus", "documents"));

    // Walk up from the test output folder to the folder holding the solution
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "BillingAI.slnx")))
            folder = folder.Parent;

        return folder?.FullName ?? throw new DirectoryNotFoundException("BillingAI.slnx was not found.");
    }
}