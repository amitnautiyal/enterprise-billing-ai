using System.Text.Json.Serialization;

namespace BillingAI.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ReferenceOutcome>))]
public enum ReferenceOutcome { NoReference, Matched, PartlyMatched, NotFound }

public static class ReferenceMatch
{
    // Compares the references in a query with those that exist in the store
    public static ReferenceOutcome Classify(IReadOnlyList<string> asked, IReadOnlyCollection<string> known)
    {
        if (asked.Count == 0) return ReferenceOutcome.NoReference;

        var found = asked.Count(known.Contains);
        if (found == 0) return ReferenceOutcome.NotFound;

        return found == asked.Count ? ReferenceOutcome.Matched : ReferenceOutcome.PartlyMatched;
    }
}