using BillingAI.AI;

namespace BillingAI.UnitTests;

public class IngestionPlannerTests
{
    private static readonly EmbeddingProfile Profile = EmbeddingProfile.Gemma;

    private static CorpusDocument Doc(string[]? principals = null, string second = "b") =>
        new("D1", "Title", "faq", principals ?? ["role:support", "role:customer"],
            [new DocumentChunk("D1", 0, "A", "a"), new DocumentChunk("D1", 1, "B", second)]);

    // Plans "now" against a store that holds the original document
    private static DocumentPlan PlanAgainstOriginal(CorpusDocument now, params string[] references)
    {
        var original = Doc();
        var stored = IngestionPlanner.Create(original, [], Profile, null, null);
        var vectors = original.Chunks.ToDictionary(c => c.Heading, c => IngestionPlanner.VectorHash(Profile, c));

        return IngestionPlanner.Create(now, references, Profile, stored.DocumentHash, vectors);
    }

    [Fact]
    public void NewDocument_IsSavedAndFullyEmbedded()
    {
        var plan = IngestionPlanner.Create(Doc(), [], Profile, null, null);

        Assert.True(plan.NeedsSave);
        Assert.Equal(2, plan.ToEmbed.Count);
    }

    [Fact]
    public void UnchangedDocument_IsSkipped() => Assert.False(PlanAgainstOriginal(Doc()).NeedsSave);

    [Fact]
    public void PrincipalOrder_DoesNotMatter() =>
        Assert.False(PlanAgainstOriginal(Doc(["role:customer", "role:support"])).NeedsSave);

    [Fact]
    public void AccessOnlyChange_IsSavedWithoutEmbedding()
    {
        var plan = PlanAgainstOriginal(Doc(["role:support"]));

        Assert.True(plan.NeedsSave);
        Assert.Empty(plan.ToEmbed);
    }

    [Fact]
    public void ReferenceChange_IsSavedWithoutEmbedding()
    {
        var plan = PlanAgainstOriginal(Doc(), "INV-1001");

        Assert.True(plan.NeedsSave);
        Assert.Empty(plan.ToEmbed);
    }

    [Fact]
    public void ChangedText_EmbedsOnlyThatChunk() =>
        Assert.Equal(["B"], PlanAgainstOriginal(Doc(second: "changed")).ToEmbed.Select(c => c.Heading));

    [Fact]
    public void MissingVector_IsFilledEvenIfTheDocumentIsUnchanged()
    {
        var stored = IngestionPlanner.Create(Doc(), [], Profile, null, null);

        var plan = IngestionPlanner.Create(Doc(), [], Profile, stored.DocumentHash, new Dictionary<string, byte[]>());

        Assert.True(plan.NeedsSave);
        Assert.Equal(2, plan.ToEmbed.Count);
    }
}