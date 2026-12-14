using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

/// <summary>How server answers are read and request bodies written.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        // A missing "required" field or a null where the model says there can't be one fails that
        // object, so a list wrapped in LossyListConverter drops it instead of showing nonsense.
        RespectNullableAnnotations = true,
    };
}

/// <summary>
/// Reads a JSON array, silently dropping elements that don't fit, so one odd item on the server
/// can't break a whole screen. A missing, null or non-array value reads as an empty list.
/// </summary>
public sealed class LossyListConverter<T> : JsonConverter<List<T>>
{
    public override bool HandleNull => true;

    public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var list = new List<T>();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return list;
        }
        using var doc = JsonDocument.ParseValue(ref reader);
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            try
            {
                if (element.Deserialize<T>(options) is { } value) list.Add(value);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.AsEnumerable(), options);
}

/// <summary>A value servers send either as text or as a number ("2021" or 2021).</summary>
public sealed class FlexibleStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                var number = reader.GetDouble();
                return number == Math.Round(number)
                    ? ((long)number).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            case JsonTokenType.Null:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
