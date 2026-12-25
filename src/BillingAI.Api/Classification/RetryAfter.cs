namespace BillingAI.Api.Classification;

public static class RetryAfter
{
    // Spreads callers over 100% to 150% of the base, so clients that were all told
    // "10 seconds" at the same moment come back between 10 and 15 seconds.
    // "At least N seconds" is what Retry-After means, so adding is always safe
    public static int Spread(int seconds, Random? random = null) =>
        seconds + (random ?? Random.Shared).Next(0, seconds / 2 + 1);
}
