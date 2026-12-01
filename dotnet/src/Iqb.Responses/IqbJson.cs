using System.Text.Json;
using System.Text.Json.Serialization;

namespace Iqb.Responses;

/// <summary>Provides the JSON options required by the IQB wire contracts.</summary>
public static class IqbJson
{
    /// <summary>Gets shared camel-case JSON options with IQB union-value converters.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new ResponseValueJsonConverter());
        options.Converters.Add(new ScalarUnionJsonConverter());
        options.Converters.Add(new ExactDoubleJsonConverter());
        return options;
    }

    internal static T Clone<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, Options);
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new JsonException("Could not clone the supplied value.");
    }
}

public sealed class ScalarUnionJsonConverter : JsonConverter<object>
{
    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        JsonValue.ReadScalar(ref reader);

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        JsonValue.Write(writer, value, options);
}

public sealed class ResponseValueJsonConverter : JsonConverter<object>
{
    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return JsonValue.ReadScalar(ref reader);
        }

        var result = new List<object?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            result.Add(JsonValue.ReadScalar(ref reader));
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        JsonValue.Write(writer, value, options);
}

internal static class JsonValue
{
    internal static object? ReadScalar(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => ReadDouble(ref reader),
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw new JsonException($"Unsupported JSON value token {reader.TokenType}.")
    };

    /// <summary>
    /// Reads a JSON number with <see cref="DoubleConversion.TryParse(ReadOnlySpan{char}, out double)"/>, so that
    /// every target rounds it identically. System.Text.Json parses through the runtime, which on .NET Framework does
    /// not round numbers with more than 15 significant digits correctly.
    /// </summary>
    internal static double ReadDouble(ref Utf8JsonReader reader)
    {
        // Other tokens are rejected by GetDouble exactly as without this converter.
        if (reader.TokenType != JsonTokenType.Number) return reader.GetDouble();
        ReadOnlySpan<byte> bytes = reader.HasValueSequence
            ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence)
            : reader.ValueSpan;
        // JSON number tokens are ASCII.
        Span<char> text = bytes.Length <= 64 ? stackalloc char[bytes.Length] : new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++) text[i] = (char)bytes[i];
        // Every JSON number token is valid input; numbers beyond the double range become infinities, as before.
        if (!DoubleConversion.TryParse(text, out var value))
            throw new JsonException("Invalid JSON number.");
        return value;
    }

    /// <summary>
    /// Writes a JSON number in the text form of System.Text.Json on .NET 10, but with digits from
    /// <see cref="DoubleConversion.ToRoundTripString"/>, so that every target and runtime version writes the same text
    /// and the number reads back as the same double.
    /// </summary>
    internal static void WriteDouble(Utf8JsonWriter writer, double value)
    {
        if (double.IsFinite(value))
        {
            Span<char> text = stackalloc char[DoubleConversion.MaxRoundTripLength];
            writer.WriteRawValue(text.Slice(0, DoubleConversion.FormatRoundTrip(value, text)), skipInputValidation: true);
        }
        else
        {
            writer.WriteNumberValue(value); // rejects NaN and infinities as before
        }
    }

    /// <summary>
    /// Writes a JSON number as System.Text.Json does on .NET 10, with the shortest digits that read back as the float.
    /// On .NET Framework it writes nine significant digits, so 0.1f would read back as 0.100000001.
    /// </summary>
    internal static void WriteSingle(Utf8JsonWriter writer, float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            writer.WriteNumberValue(value); // rejects NaN and infinities as before
            return;
        }
        Span<char> text = stackalloc char[DoubleConversion.MaxRoundTripLength];
        writer.WriteRawValue(text.Slice(0, DoubleConversion.FormatRoundTrip(value, text)), skipInputValidation: true);
    }

    internal static void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case byte number:
                writer.WriteNumberValue(number);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case float number:
                WriteSingle(writer, number);
                break;
            case double number:
                WriteDouble(writer, number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case IEnumerable<object?> values:
                writer.WriteStartArray();
                foreach (var item in values)
                {
                    Write(writer, item, options);
                }
                writer.WriteEndArray();
                break;
            default:
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
                break;
        }
    }
}

/// <summary>
/// Reads and writes <see cref="double"/> properties like <see cref="JsonValue.ReadDouble"/> and
/// <see cref="JsonValue.WriteDouble"/>, honoring <see cref="JsonSerializerOptions.NumberHandling"/> as the built-in
/// converter does.
/// </summary>
internal sealed class ExactDoubleJsonConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) return JsonValue.ReadDouble(ref reader);

        var handling = options.NumberHandling;
        var text = reader.GetString()!;
        if ((handling & JsonNumberHandling.AllowNamedFloatingPointLiterals) != 0)
        {
            switch (text)
            {
                case "NaN": return double.NaN;
                case "Infinity": return double.PositiveInfinity;
                case "-Infinity": return double.NegativeInfinity;
            }
        }
        // Like System.Text.Json, numbers in strings must be finite.
        if ((handling & JsonNumberHandling.AllowReadingFromString) != 0 &&
            DoubleConversion.TryParse(text, out var value) && double.IsFinite(value))
            return value;
        throw new JsonException($"The JSON value could not be converted to {typeof(double)}.");
    }

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        var handling = options.NumberHandling;
        if (!double.IsFinite(value) && (handling & JsonNumberHandling.AllowNamedFloatingPointLiterals) != 0)
        {
            writer.WriteStringValue(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");
        }
        else if (double.IsFinite(value) && (handling & JsonNumberHandling.WriteAsString) != 0)
        {
            // Written raw, because WriteStringValue would escape the '+' of exponents.
            Span<char> text = stackalloc char[DoubleConversion.MaxRoundTripLength + 2];
            text[0] = '"';
            var length = DoubleConversion.FormatRoundTrip(value, text.Slice(1)) + 1;
            text[length++] = '"';
            writer.WriteRawValue(text.Slice(0, length), skipInputValidation: true);
        }
        else
        {
            JsonValue.WriteDouble(writer, value);
        }
    }
}
