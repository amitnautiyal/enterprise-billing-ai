namespace BillingAI.AI;

public static class RetrievalMetrics
{
    // Fraction of the relevant documents that appear in the top k
    public static double RecallAtK(IReadOnlyList<string> ranked, IReadOnlySet<string> relevant, int k)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        RequireRelevant(relevant);

        var top = ranked.Take(k).ToHashSet();
        return relevant.Count(top.Contains) / (double)relevant.Count;
    }

    // 1 / position of the first relevant document; 0 if none was returned
    public static double ReciprocalRank(IReadOnlyList<string> ranked, IReadOnlySet<string> relevant)
    {
        RequireRelevant(relevant);

        var position = FirstPosition(ranked, relevant);
        return position is null ? 0 : 1.0 / position.Value;
    }

    // True when a known wrong answer is ranked above every right one
    public static bool TrapOutranksRelevant(
        IReadOnlyList<string> ranked, IReadOnlySet<string> relevant, IReadOnlySet<string> traps)
    {
        RequireRelevant(relevant);

        var trap = FirstPosition(ranked, traps);
        var hit = FirstPosition(ranked, relevant);
        return trap is not null && (hit is null || trap < hit);
    }

    // 1-based position of the first ranked ID found in the set
    private static int? FirstPosition(IReadOnlyList<string> ranked, IReadOnlySet<string> ids)
    {
        for (var i = 0; i < ranked.Count; i++)
            if (ids.Contains(ranked[i]))
                return i + 1;

        return null;
    }

    // With nothing relevant, these measures are undefined, not zero
    private static void RequireRelevant(IReadOnlySet<string> relevant)
    {
        if (relevant.Count == 0)
            throw new ArgumentException("At least one relevant document is required.", nameof(relevant));
    }
}