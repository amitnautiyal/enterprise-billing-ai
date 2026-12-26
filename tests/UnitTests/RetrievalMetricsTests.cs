using BillingAI.AI;

namespace BillingAI.UnitTests;

public class RetrievalMetricsTests
{
    private static HashSet<string> Set(params string[] ids) => [.. ids];

    // The three queries you worked by hand
    private static readonly (string[] Ranked, HashSet<string> Relevant)[] Worked =
    [
        (["D5", "D2", "D1", "D3", "D4"], Set("D2")),
        (["D1", "D3", "D5", "D4", "D2"], Set("D1", "D4")),
        (["D3", "D1", "D2", "D4", "D5"], Set("D3"))
    ];

    [Fact]
    public void WorkedExample_MeanRecallAt1() =>
        Assert.Equal(0.5, Worked.Average(q => RetrievalMetrics.RecallAtK(q.Ranked, q.Relevant, 1)), 6);

    [Fact]
    public void WorkedExample_MeanRecallAt3() =>
        Assert.Equal(5.0 / 6, Worked.Average(q => RetrievalMetrics.RecallAtK(q.Ranked, q.Relevant, 3)), 6);

    [Fact]
    public void WorkedExample_Mrr() =>
        Assert.Equal(5.0 / 6, Worked.Average(q => RetrievalMetrics.ReciprocalRank(q.Ranked, q.Relevant)), 6);

    [Fact]
    public void WrongInvoiceFirst_LooksPerfectAtRecall3_ButIsATrap()
    {
        string[] ranked = ["INV-1002", "INV-1001"];
        var relevant = Set("INV-1001");

        Assert.Equal(0, RetrievalMetrics.RecallAtK(ranked, relevant, 1));
        Assert.Equal(1, RetrievalMetrics.RecallAtK(ranked, relevant, 3));
        Assert.True(RetrievalMetrics.TrapOutranksRelevant(ranked, relevant, Set("INV-1002")));
    }

    [Fact]
    public void TrapBelowRelevant_IsNotCounted() =>
        Assert.False(RetrievalMetrics.TrapOutranksRelevant(
            ["INV-1001", "INV-1002"], Set("INV-1001"), Set("INV-1002")));

    [Fact]
    public void KBelowOne_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RetrievalMetrics.RecallAtK(["D1"], Set("D1"), 0));

    [Fact]
    public void NoRelevantDocuments_Throws() =>
        Assert.Throws<ArgumentException>(
            () => RetrievalMetrics.ReciprocalRank(["D1"], Set()));
}