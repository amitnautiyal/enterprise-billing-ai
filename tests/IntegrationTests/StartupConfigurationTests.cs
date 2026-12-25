using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

// Collects every formatted log message so a test can search it
internal sealed class ListLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new ListLogger(Messages);
    public void Dispose() { }

    private sealed class ListLogger(ConcurrentQueue<string> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Enqueue(formatter(state, exception));
    }
}

public class StartupConfigurationTests
{
    // A host with the given in-memory settings and every log message captured
    private static WebApplicationFactory<Program> HostWith(
        ListLoggerProvider logs, Dictionary<string, string?> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
            b.ConfigureLogging(l => l.AddProvider(logs));
        });

    [Fact]
    public void LogsTheActiveProvider_AndNeverCredentials()
    {
        var logs = new ListLoggerProvider();
        using var factory = HostWith(logs, new()
        {
            ["Classification:Provider"] = "Python",
            ["Ai:Endpoint"] = "http://user:CANARY-AI@ollama.test:11434/",
            ["PythonClassifier:BaseUrl"] = "http://user:CANARY-PY@python.test:8000/",
        });

        _ = factory.Server;                            // starts the host, which runs Program

        // Positive control: the line exists, exactly once
        var line = Assert.Single(logs.Messages, m => m.StartsWith("Effective configuration"));
        Assert.Contains("classifier=Python", line);
        Assert.Contains("ollama.test:11434", line);
        Assert.Contains("python.test:8000", line);
        Assert.DoesNotContain("CANARY", string.Join("\n", logs.Messages));   // the whole log, not just our line
    }

    [Fact]
    public void InvalidProvider_IsLoggedBeforeStartupFails()
    {
        var logs = new ListLoggerProvider();
        using var factory = HostWith(logs, new() { ["Classification:Provider"] = "7" });

        Assert.ThrowsAny<Exception>(() => factory.Server);   // validation stops the host

        Assert.Contains(logs.Messages, m => m.Contains("classifier=7"));
    }
}
