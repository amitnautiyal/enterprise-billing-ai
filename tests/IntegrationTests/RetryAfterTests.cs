using BillingAI.Api.Classification;
using Xunit;

public class RetryAfterTests
{
    [Fact]
    public void SpreadStaysBetweenBaseAndOneAndAHalfTimes()
    {
        var results = Enumerable.Range(0, 2000).Select(_ => RetryAfter.Spread(10)).ToList();

        Assert.All(results, r => Assert.InRange(r, 10, 15));
        Assert.True(results.Distinct().Count() > 1);    // it really varies
    }

    [Fact]
    public void ABaseOfOneIsNotChanged() => Assert.Equal(1, RetryAfter.Spread(1));
}
