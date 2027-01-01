using System.Text.RegularExpressions;

namespace BillingAI.Domain;

public static partial class BillingReferences
{
    // Two forms: INV-1001 / CN-77, or "invoice 1001" (also "invoice #1001", "invoice no. 1001").
    // The unprefixed form needs exactly four digits and no decimal part, so amounts are less likely to match.
    // [0-9] rather than \d: \d also matches non-Latin digits, which our varchar column can't hold
    [GeneratedRegex(
        @"\b(?:(?<prefix>INV|CN)-(?<number>[0-9]+)|invoice\s*(?:(?:number|no\.?)\s*)?#?\s*(?<number>[0-9]{4})(?![.,][0-9]))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    // Upper case and de-duplicated, in order of first appearance
    public static List<string> Extract(string text) =>
        Pattern().Matches(text).Select(Normalise).Distinct().ToList();

    // No prefix captured means the "invoice 1001" form
    private static string Normalise(Match match)
    {
        var prefix = match.Groups["prefix"] is { Success: true } group ? group.Value.ToUpperInvariant() : "INV";
        return $"{prefix}-{match.Groups["number"].Value}";
    }
}