namespace BillingAI.Api.Classification;

public enum ClassifierClock { Caller, EndpointDeadline, HttpClientTimeout, Unknown }

public static class ClassifierClocks
{
    public static ClassifierClock Identify(
        OperationCanceledException ex, CancellationToken caller, CancellationToken deadline)
    {
        if (caller.IsCancellationRequested)
        {
            return ClassifierClock.Caller;
        }

        if (deadline.IsCancellationRequested)
        {
            return ClassifierClock.EndpointDeadline;
        }
        // HttpClient marks its own timeout by putting a TimeoutException inside
        if (ex.InnerException is TimeoutException)
        {
            return ClassifierClock.HttpClientTimeout;
        }

        return ClassifierClock.Unknown;
    }
}
