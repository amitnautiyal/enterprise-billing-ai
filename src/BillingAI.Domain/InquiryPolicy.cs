using System.Text.RegularExpressions;

namespace BillingAI.Domain;

public static class InquiryPolicy
{
    public static (BillingInquiry Result, List<string> Adjustments) Apply(BillingInquiry m, string input)
    {
        var adjustments = new List<string>();

        var refs = Regex.Matches(input, @"\b(?:INV|CN)-\d+\b", RegexOptions.IgnoreCase)
            .Select(x => x.Value.ToUpperInvariant()).Distinct().ToList();

        if (!new HashSet<string>(m.References ?? [], StringComparer.OrdinalIgnoreCase).SetEquals(refs))
        {
            adjustments.Add("references replaced by pattern match");
        }

        var category = m.Category;
        if (category == Category.Other && refs.Count > 0)
        {
            category = refs[0].StartsWith("CN-") ? Category.CreditNote : Category.Invoice;
            adjustments.Add("category changed from Other: a billing reference is present");
        }

        var needsHuman = m.NeedsHuman;
        var urgency = m.Urgency;
        if (!needsHuman && refs.Count > 0)
        {
            needsHuman = true;
            adjustments.Add("needsHuman forced: a billing reference is present");

            if (urgency == Urgency.Low)
            {
                urgency = Urgency.Normal;
                adjustments.Add("urgency raised from Low: the model disagreed with the reference evidence");
            }
        }

        return (m with { Category = category, Urgency = urgency, NeedsHuman = needsHuman, References = refs },
                adjustments);
    }
}
