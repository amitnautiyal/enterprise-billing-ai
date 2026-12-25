// PythonClassifyResponse.cs
// What Python's /classify actually sends: the five BillingInquiry fields, flat, plus optional metadata.
// Adjust the first five parameters to match your BillingInquiry record exactly.
using System.Text.Json;
using BillingAI.Domain;

public sealed record PythonClassifyResponse(
    Category Category,
    Urgency Urgency,
    List<string> References,
    bool NeedsHuman,
    string Summary,
    string? Model = null,         // a default value makes the parameter optional
                                  // under RespectRequiredConstructorParameters
    PythonUsage? Usage = null)
{
    // Back to the Domain type the guard and the endpoint already use
    public BillingInquiry ToInquiry() => new(Category, Urgency, References, NeedsHuman, Summary);

    public void Validate()
    {
        // The serializer checks types, not ranges. A negative count would corrupt cost accounting later
        if (Usage is { InputTokens: < 0 } or { OutputTokens: < 0 })
        {
            throw new JsonException("The classifier returned invalid usage.");   // never echo the value
        }
    }
}

public sealed record PythonUsage(long InputTokens, long OutputTokens);
