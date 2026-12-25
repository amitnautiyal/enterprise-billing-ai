using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BillingAI.Api.Classification;
using Xunit;

public class RequestIdTests
{
    // Remembers the X-Request-ID it was sent, then answers with a valid payload
    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? SeenId;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SeenId = request.Headers.GetValues("X-Request-ID").Single();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"category":"Invoice","urgency":"Normal","references":[],"needsHuman":false,"summary":"x"}""",
                    Encoding.UTF8, "application/json")
            });
        }
    }

    private static async Task<string?> SendOne()
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://test/") };
        await new PythonClassifierClient(http).ClassifyAsync("test", CancellationToken.None);
        return handler.SeenId;
    }

    [Fact]
    public async Task SendsTheCurrentTraceIdAsRequestId()
    {
        using var activity = new Activity("test-request").Start();   // becomes Activity.Current

        Assert.Equal(activity.TraceId.ToString(), await SendOne());
    }

    [Fact]
    public async Task WithNoTraceItSendsAFreshSafeId()
    {
        Activity.Current = null;

        // The same pattern Python enforces
        Assert.Matches(new Regex("^[A-Za-z0-9-]{8,64}$"), await SendOne());
    }
}
