using System.Text.Json;
using System.Text.Json.Serialization;
using BillingAI.Domain;

namespace BillingAI.Api.Classification;

public static class PythonContractJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,                              // "NeedsHuman" is not "needsHuman"
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,     // like extra="forbid"
        RespectRequiredConstructorParameters = true,                      // missing field = error
        RespectNullableAnnotations = true,                                // null for a non-nullable = error
        NumberHandling = JsonNumberHandling.Strict,                       // the Web preset allows numbers written as strings
        // Converters listed here win over the [JsonConverter] attribute on the enum types
        Converters = { new ExactEnumConverter<Category>(), new ExactEnumConverter<Urgency>() }
    };
}

// The built-in string enum converter always reads names case-insensitively,
// so an exact match needs a converter of our own
public sealed class ExactEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly Dictionary<string, T> ByName =
        Enum.GetValues<T>().ToDictionary(v => v.ToString(), StringComparer.Ordinal);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && ByName.TryGetValue(reader.GetString()!, out var value))
        {
            return value;
        }

        // No value in the message: it came from another system and may end up in a log
        throw new JsonException($"Invalid value for {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
