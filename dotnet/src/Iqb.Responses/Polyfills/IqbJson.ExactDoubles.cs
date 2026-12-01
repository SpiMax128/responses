using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Iqb.Responses;

public static partial class IqbJson
{
    /// <summary>
    /// System.Text.Json on .NET Framework parses doubles through a parser that does not round numbers with more than
    /// 15 significant digits correctly, and writes them with 17 digits. The double properties of the IQB contracts
    /// therefore get <see cref="ExactDoubleJsonConverter"/>, like the double values that
    /// <see cref="ResponseValueJsonConverter"/> reads and writes on every target.
    /// </summary>
    /// <remarks>
    /// The converter is attached through the <see cref="JsonSerializerOptions.TypeInfoResolver"/>, so that the
    /// number handling of System.Text.Json and the types of the application are unaffected. Converters for doubles
    /// in <see cref="JsonSerializerOptions.Converters"/> and on the property itself keep precedence. Unlike on
    /// .NET 10, where these options leave the resolver unset, a resolver appended to the
    /// <see cref="JsonSerializerOptions.TypeInfoResolverChain"/> of a copy comes after this one.
    /// </remarks>
    static partial void UseExactDoubleProperties(JsonSerializerOptions options) =>
        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { UseExactDoubles } };

    private static void UseExactDoubles(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object || typeInfo.Type.Assembly != typeof(IqbJson).Assembly) return;
        foreach (var property in typeInfo.Properties)
        {
            if (property.CustomConverter is not null || HasDoubleConverter(typeInfo.Options, property.PropertyType)) continue;
            if (property.PropertyType == typeof(double))
                property.CustomConverter = new ExactDoubleJsonConverter(typeInfo, property);
            else if (property.PropertyType == typeof(double?))
                property.CustomConverter = new ExactNullableDoubleJsonConverter(typeInfo, property);
        }
    }

    private static bool HasDoubleConverter(JsonSerializerOptions options, Type propertyType) =>
        options.Converters.Any(converter => converter.CanConvert(propertyType) || converter.CanConvert(typeof(double)));
}

/// <summary>
/// Reads and writes a <see cref="double"/> property like <see cref="JsonValue.ReadDouble"/> and
/// <see cref="JsonValue.WriteDouble"/>, honoring its <see cref="JsonNumberHandling"/> as the built-in converter does.
/// </summary>
/// <remarks>
/// System.Text.Json applies number handling only in its own converters, so this converter resolves the handling of
/// its property itself, like System.Text.Json: from the property, else its declaring type, else the property's type,
/// else the options. It reads them when it runs, after all resolver modifiers have configured the contract.
/// </remarks>
internal sealed class ExactDoubleJsonConverter(JsonTypeInfo declaringType, JsonPropertyInfo property)
    : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Read(ref reader, Handling(declaringType, property));

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        Write(writer, value, Handling(declaringType, property));

    internal static JsonNumberHandling Handling(JsonTypeInfo declaringType, JsonPropertyInfo property) =>
        property.NumberHandling ?? declaringType.NumberHandling ??
        property.Options.GetTypeInfo(property.PropertyType).NumberHandling ?? property.Options.NumberHandling;

    internal static double Read(ref Utf8JsonReader reader, JsonNumberHandling handling)
    {
        if (reader.TokenType != JsonTokenType.String) return JsonValue.ReadDouble(ref reader);

        var text = reader.GetString()!;
        // Like System.Text.Json, either flag admits the named literals.
        if ((handling & (JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)) != 0)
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
        // Without a message, System.Text.Json reports its own, with the property's type and path.
        throw new JsonException();
    }

    internal static void Write(Utf8JsonWriter writer, double value, JsonNumberHandling handling)
    {
        // Like System.Text.Json, either flag writes non-finite values as named literals.
        if (!double.IsFinite(value) &&
            (handling & (JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowNamedFloatingPointLiterals)) != 0)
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

/// <summary>Reads and writes a nullable <see cref="double"/> property like <see cref="ExactDoubleJsonConverter"/>.</summary>
internal sealed class ExactNullableDoubleJsonConverter(JsonTypeInfo declaringType, JsonPropertyInfo property)
    : JsonConverter<double?>
{
    // null is read and written by System.Text.Json, as HandleNull is false.
    public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ExactDoubleJsonConverter.Read(ref reader, ExactDoubleJsonConverter.Handling(declaringType, property));

    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options) =>
        ExactDoubleJsonConverter.Write(writer, value!.Value, ExactDoubleJsonConverter.Handling(declaringType, property));
}
