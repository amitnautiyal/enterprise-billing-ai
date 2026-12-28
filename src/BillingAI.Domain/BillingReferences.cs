using System.Text.RegularExpressions;

namespace BillingAI.Domain;

public static partial class BillingReferences
{
    // [0-9] rather than \d: \d also matches non-Latin digits, which our varchar column can't hold
    [GeneratedRegex(@"\b(?:INV|CN)-[0-9]+\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    // Upper case and de-duplicated, in order of first appearance
    public static List<string> Extract(string text) =>
        Pattern().Matches(text).Select(x => x.Value.ToUpperInvariant()).Distinct().ToList();
}