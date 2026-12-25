using System.Diagnostics;
using BillingAI.Api.Classification;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

static class Parity
{
    // The two REAL classifiers, built by hand around real clients. Nothing is faked
    public static (IInquiryClassifier InProcess, IInquiryClassifier Python) Build(string model)
    {
        var ollama = new HttpClient { BaseAddress = new Uri("http://localhost:11434/"), Timeout = TimeSpan.FromMinutes(5) };
        IChatClient chat = new OllamaApiClient(ollama, model);
        var inProcess = new InProcessClassifier(chat,
            Microsoft.Extensions.Options.Options.Create(new AiOptions { MaxOutputTokens = 300, TimeoutSeconds = 60 }));

        var pythonHttp = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8000/"), Timeout = TimeSpan.FromSeconds(70) };
        var python = new PythonInquiryClassifier(new PythonClassifierClient(pythonHttp),
            Microsoft.Extensions.Options.Options.Create(new PythonClassifierOptions()));

        return (inProcess, python);
    }

    // One message, each path three times. Attempt 1 may be cold; 2 and 3 are warm
    public static async Task Preflight(string model)
    {
        var (inProcess, python) = Build(model);
        const string message = "Where is INV-1001?";

        foreach (var (name, classifier) in new[] { ("InProcess", inProcess), ("Python", python) })
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                var timer = Stopwatch.StartNew();
                var o = await classifier.ClassifyAsync(message, CancellationToken.None);
                Console.WriteLine($"{name,-9} #{attempt} model={o.Model} in={o.InputTokens} out={o.OutputTokens} " +
                                  $"finish={o.FinishReason ?? "-"} sec={timer.Elapsed.TotalSeconds:F2} " +
                                  $"raw={o.Inquiry.Category}/{o.Inquiry.Urgency}/{o.Inquiry.NeedsHuman}");
            }
        }
    }
}
