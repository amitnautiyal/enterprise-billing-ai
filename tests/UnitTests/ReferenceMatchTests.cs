using BillingAI.Domain;

namespace BillingAI.UnitTests;

public class ReferenceMatchTests
{
    [Theory]
    [InlineData("", "", ReferenceOutcome.NoReference)]
    [InlineData("INV-1001", "INV-1001", ReferenceOutcome.Matched)]
    [InlineData("INV-1001,INV-9999", "INV-1001", ReferenceOutcome.PartlyMatched)]
    [InlineData("INV-9999", "", ReferenceOutcome.NotFound)]
    public void Classify_ReportsTheOutcome(string asked, string known, ReferenceOutcome expected) =>
        Assert.Equal(expected, ReferenceMatch.Classify(Split(asked), Split(known)));

    private static string[] Split(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);
}