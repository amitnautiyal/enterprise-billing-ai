using System.Diagnostics;
using BillingAI.Api.Classification;
using BillingAI.Domain;

static class ParityRun
{
    private sealed record Call(string Side, int Pass, int Index, ClassificationOutcome? Outcome, string? Error, double Seconds);

    public static async Task Run(string model, Case[] tuned, Case[] heldOut, Func<BillingInquiry, Case, bool[]> score)
    {
        var (inProcess, python) = Parity.Build(model);
        (string Name, IInquiryClassifier Classifier)[] sides = [("InProcess", inProcess), ("Python", python)];
        Case[] cases = [.. tuned, .. heldOut];

        using var file = new StreamWriter("parity-results.txt") { AutoFlush = true };
        void Log(string line) { Console.WriteLine(line); file.WriteLine(line); }
        Log($"model={model} dotnet_prompt_hash={InquiryPromptText.Hash} started={DateTime.Now:s}");

        // Warm-up: one unrecorded call per side (model load, connection, JIT)
        foreach (var s in sides)
        {
            await s.Classifier.ClassifyAsync("Where is INV-1001?", CancellationToken.None);
        }

        var calls = new List<Call>();
        for (var pass = 1; pass <= 3; pass++)
        {
            for (var i = 0; i < cases.Length; i++)
            {
                for (var k = 0; k < 2; k++)
                {
                    // Alternate who goes first, so neither side always benefits from going second
                    var (name, classifier) = sides[(pass + i + k) % 2];
                    ClassificationOutcome? outcome = null;
                    string? error = null;
                    var timer = Stopwatch.StartNew();
                    try { outcome = await classifier.ClassifyAsync(cases[i].Input, CancellationToken.None); }
                    catch (ClassificationFailedException ex) { error = ex.Decision.Reason; }

                    if (outcome is not null && outcome.Model != model)
                    {
                        throw new InvalidOperationException($"{name} reported model '{outcome.Model}', expected '{model}'.");
                    }

                    calls.Add(new Call(name, pass, i, outcome, error, timer.Elapsed.TotalSeconds));
                }
            }
        }

        // Scores, raw and guarded separately. Column order: category, urgency, needsHuman, references
        foreach (var (setName, start, n) in new[] { ("tuned", 0, tuned.Length), ("held-out", tuned.Length, heldOut.Length) })
        {
            foreach (var (side, _) in sides)
            {
                for (var pass = 1; pass <= 3; pass++)
                {
                    int[] raw = new int[4], guarded = new int[4];
                    var failed = 0;
                    foreach (var call in calls.Where(c => c.Side == side && c.Pass == pass && c.Index >= start && c.Index < start + n))
                    {
                        if (call.Outcome is null) { failed++; continue; }
                        var expected = cases[call.Index];
                        var (g, _) = InquiryPolicy.Apply(call.Outcome.Inquiry, expected.Input);
                        var r = score(call.Outcome.Inquiry, expected);
                        var gs = score(g, expected);
                        for (var f = 0; f < 4; f++) { if (r[f])
                            {
                                raw[f]++;
                            }

                            if (gs[f])
                            {
                                guarded[f]++;
                            }
                        }
                    }
                    Log($"{setName,-8} {side,-9} pass {pass}: raw {string.Join(",", raw)} | guarded {string.Join(",", guarded)} (of {n}) failed={failed}");
                }
            }
        }

        // Per-case differences
        var identical = new List<int>();
        for (var i = 0; i < cases.Length; i++)
        {
            var mine = calls.Where(c => c.Index == i).ToList();
            var inTokens = mine.Select(c => c.Outcome?.InputTokens).Distinct().ToList();
            var outTokens = mine.Select(c => c.Outcome?.OutputTokens).Distinct().Count();

            if (inTokens.Count > 1)
            {
                Log($"case {i + 1}: input tokens differ: {string.Join(",", inTokens)}");
            }

            if (mine.All(c => c.Outcome is not null) && mine.Select(Text).Distinct().Count() == 1 && outTokens == 1)
            {
                identical.Add(i);
                continue;
            }

            Log($"case {i + 1} DIFFERS: {cases[i].Input}");
            foreach (var (side, _) in sides)
            {
                var results = mine.Where(c => c.Side == side)
                    .Select(c => $"{Text(c)} out={c.Outcome?.OutputTokens}").Distinct().ToList();
                Log($"    {side,-9} {(results.Count > 1 ? "NOT REPEATABLE " : "")}{string.Join(" ; ", results)}");
            }
        }

        // Latency only for cases where all six outputs matched
        Log($"identical on all 6 calls: {identical.Count} of {cases.Length}");
        foreach (var (side, _) in sides)
        {
            var secs = calls.Where(c => c.Side == side && identical.Contains(c.Index))
                .Select(c => c.Seconds).Order().ToList();
            if (secs.Count > 0)
            {
                Log($"{side,-9} median sec={(secs[(secs.Count - 1) / 2] + secs[secs.Count / 2]) / 2:F2} (n={secs.Count})");
            }
        }
    }

    private static string Text(Call c) => c.Outcome is null
        ? $"FAILED({c.Error})"
        : $"{c.Outcome.Inquiry.Category}/{c.Outcome.Inquiry.Urgency}/{c.Outcome.Inquiry.NeedsHuman}/" +
          $"[{string.Join(",", c.Outcome.Inquiry.References ?? [])}]";
}
