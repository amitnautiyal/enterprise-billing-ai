using System.Net;
using System.Text.Json;
using BillingAI.Api.Classification;
using Xunit;

public class PythonFailureMappingTests
{
    private static FailureDecision Map(Exception ex) =>
        PythonFailureMapper.Map(ex, CancellationToken.None, CancellationToken.None,
            defaultRetryAfter: 8);

    [Theory]
    [InlineData(503, 10, 503, 10)]      // header passed through
    [InlineData(503, null, 503, 8)]     // no header: our default
    [InlineData(503, 86400, 503, 300)]  // silly header: capped
    [InlineData(504, null, 504, null)]
    [InlineData(500, null, 500, null)]
    [InlineData(422, null, 500, null)]  // our bug, not the user's
    [InlineData(499, null, 502, null)]  // never tell a connected user they left
    [InlineData(502, null, 502, null)]
    public void MapsUpstreamStatus(int upstream, int? upstreamRetry, int expected, int? expectedRetry)
    {
        TimeSpan? delay = upstreamRetry is { } s ? TimeSpan.FromSeconds(s) : null;

        var decision = Map(new PythonServiceException((HttpStatusCode)upstream, delay));

        Assert.Equal(expected, decision.Status);
        Assert.Equal(expectedRetry, decision.RetryAfterSeconds);
    }

    [Fact]
    public void ConnectionFailureIs503WithRetryAfter()
    {
        var decision = Map(new HttpRequestException("connection refused"));

        Assert.Equal(503, decision.Status);
        Assert.Equal(8, decision.RetryAfterSeconds);
    }

    [Fact]
    public void ContractViolationIs502() =>
        Assert.Equal(502, Map(new JsonException()).Status);

    private sealed class LeakyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("CANARY-4111 internal host db-prod-7")
            };
            response.Headers.Add("Retry-After", "10");
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task ClientKeepsRetryAfterAndDropsTheBody()
    {
        using var http = new HttpClient(new LeakyHandler()) { BaseAddress = new Uri("http://test/") };

        var ex = await Assert.ThrowsAsync<PythonServiceException>(() =>
            new PythonClassifierClient(http).ClassifyAsync("test", CancellationToken.None));

        Assert.Equal(TimeSpan.FromSeconds(10), ex.RetryAfter);
        Assert.DoesNotContain("CANARY", ex.ToString());   // nothing from the body survived
    }
}
