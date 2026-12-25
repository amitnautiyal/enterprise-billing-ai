using System.ComponentModel;
using System.Text.Json.Serialization;

namespace BillingAI.Domain;

public record BillingInquiry(
    [property: Description("What the message is mainly about")] Category Category,
    [property: Description("How urgent the request is")] Urgency Urgency,
    [property: Description("Invoice or credit note numbers quoted in the message")] List<string> References,
    [property: Description("True if a human agent should handle this")] bool NeedsHuman,
    [property: Description("One-sentence summary in neutral wording")] string Summary);

[JsonConverter(typeof(JsonStringEnumConverter<Category>))]
public enum Category { Invoice, CreditNote, Refund, PaymentIssue, Other }

[JsonConverter(typeof(JsonStringEnumConverter<Urgency>))]
public enum Urgency { Low, Normal, High }
