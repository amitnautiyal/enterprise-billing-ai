using BillingAI.AI;

namespace BillingAI.UnitTests;

public class EmbeddingProfileTests
{
    // A changed prefix means re-embedding, so it should never change by accident
    [Fact]
    public void Gemma_AppliesTheDay2Prefixes()
    {
        Assert.Equal("title: none | text: abc", EmbeddingProfile.Gemma.FormatDocument("abc"));
        Assert.Equal("task: search result | query: abc", EmbeddingProfile.Gemma.FormatQuery("abc"));
    }
}