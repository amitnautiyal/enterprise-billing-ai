using BillingAI.Api.Classification;
using Xunit;

public class ClassifierClockTests
{
    // Never answers. It only ends when something cancels it.
    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    // In each row one clock is 200 ms and the others are 30 s, so we know who should win
    [Theory]
    [InlineData(200, 30_000, 30_000, ClassifierClock.Caller)]
    [InlineData(30_000, 200, 30_000, ClassifierClock.EndpointDeadline)]
    [InlineData(30_000, 30_000, 200, ClassifierClock.HttpClientTimeout)]
    public async Task IdentifiesWhichClockFired(
        int callerMs, int deadlineMs, int httpMs, ClassifierClock expected)
    {
        using var http = new HttpClient(new HangingHandler())
        {
            BaseAddress = new Uri("http://test/"),
            Timeout = TimeSpan.FromMilliseconds(httpMs)
        };
        var client = new PythonClassifierClient(http);

        // Same shape as the endpoint: a deadline source linked to the caller's token
        using var caller = new CancellationTokenSource(callerMs);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        deadline.CancelAfter(deadlineMs);

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.ClassifyAsync("test", deadline.Token));

        Assert.Equal(expected, ClassifierClocks.Identify(ex, caller.Token, deadline.Token));
    }
}
