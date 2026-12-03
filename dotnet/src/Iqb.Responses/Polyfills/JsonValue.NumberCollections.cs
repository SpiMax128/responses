using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Iqb.Responses;

internal static partial class JsonValue
{
    /// <summary>
    /// System.Text.Json on .NET Framework writes floats with nine and doubles with seventeen significant digits, so the
    /// clone in <see cref="CodingFactory.Code"/> would read 0.1f in a <c>float[]</c> or <c>List&lt;float&gt;</c> response
    /// value back as 0.100000001. Sequences of float, double and their nullable forms (any
    /// <see cref="IEnumerable{T}"/>, <see cref="Memory{T}"/> and <see cref="ReadOnlyMemory{T}"/>) are therefore written
    /// here, with the text and the number handling of System.Text.Json on .NET 10.
    /// </summary>
    /// <remarks>
    /// Sequences whose type has a converter of its own, from an attribute or the options, and sequences whose element
    /// type has a converter in the options are left to System.Text.Json, as are sequences under a custom
    /// <see cref="ReferenceHandler"/>. So are objects such as dictionaries, which are no valid response values.
    /// </remarks>
    static partial void WriteNumberCollection(Utf8JsonWriter writer, object value, JsonSerializerOptions options, ref bool written)
    {
        written = value switch
        {
            IEnumerable<float> numbers => TryWriteNumbers(writer, value, numbers, options),
            IEnumerable<float?> numbers => TryWriteNumbers(writer, value, numbers, options),
            IEnumerable<double> numbers => TryWriteNumbers(writer, value, numbers, options),
            IEnumerable<double?> numbers => TryWriteNumbers(writer, value, numbers, options),
            ReadOnlyMemory<float> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable(numbers), options),
            ReadOnlyMemory<float?> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable(numbers), options),
            ReadOnlyMemory<double> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable(numbers), options),
            ReadOnlyMemory<double?> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable(numbers), options),
            Memory<float> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable<float>(numbers), options),
            Memory<float?> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable<float?>(numbers), options),
            Memory<double> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable<double>(numbers), options),
            Memory<double?> numbers => TryWriteNumbers(writer, value, MemoryMarshal.ToEnumerable<double?>(numbers), options),
            _ => false
        };
    }

    private static bool TryWriteNumbers<T>(Utf8JsonWriter writer, object value, IEnumerable<T> numbers, JsonSerializerOptions options)
    {
        var type = value.GetType();
        var numberType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        // System.Text.Json looks up converter attributes without inheritance.
        if (type.IsDefined(typeof(JsonConverterAttribute), inherit: false) ||
            options.Converters.Any(converter =>
                converter.CanConvert(type) || converter.CanConvert(typeof(T)) || converter.CanConvert(numberType)))
        {
            return false;
        }

        // With preserved references, System.Text.Json wraps collections other than arrays and value types in an object
        // with an id. Write calls it for each value anew, so the id is always 1; other reference handlers are left to it.
        var preserved = options.ReferenceHandler is not null && options.ReferenceHandler != ReferenceHandler.IgnoreCycles &&
            !type.IsArray && !type.IsValueType;
        if (preserved && options.ReferenceHandler != ReferenceHandler.Preserve) return false;

        // Like System.Text.Json for a value it serializes: the handling of the sequence type, else of the options.
        var handling = options.GetTypeInfo(type).NumberHandling ?? options.NumberHandling;
        if (preserved)
        {
            writer.WriteStartObject();
            writer.WriteString("$id", "1");
            writer.WritePropertyName("$values");
        }
        writer.WriteStartArray();
        foreach (var number in numbers)
        {
            switch (number)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case float single:
                    WriteNumber(writer, single, isSingle: true, handling);
                    break;
                case double dbl:
                    WriteNumber(writer, dbl, isSingle: false, handling);
                    break;
            }
        }
        writer.WriteEndArray();
        if (preserved) writer.WriteEndObject();
        return true;
    }

    /// <summary>
    /// Writes a float (<paramref name="isSingle"/>, exactly representable as <paramref name="value"/>) or a double with
    /// <paramref name="handling"/> as System.Text.Json does on .NET 10.
    /// </summary>
    internal static void WriteNumber(Utf8JsonWriter writer, double value, bool isSingle, JsonNumberHandling handling)
    {
        // Like System.Text.Json, either flag writes non-finite values as named literals.
        if (!double.IsFinite(value) &&
            (handling & (JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowNamedFloatingPointLiterals)) != 0)
        {
            writer.WriteStringValue(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");
        }
        else if (double.IsFinite(value) && (handling & JsonNumberHandling.WriteAsString) != 0)
        {
            Span<char> text = stackalloc char[DoubleConversion.MaxRoundTripLength];
            var length = isSingle
                ? DoubleConversion.FormatRoundTrip((float)value, text)
                : DoubleConversion.FormatRoundTrip(value, text);
            // Like System.Text.Json, without escaping the '+' of exponents, as the default encoder would.
            writer.WriteStringValue(JsonEncodedText.Encode(text.Slice(0, length), JavaScriptEncoder.UnsafeRelaxedJsonEscaping));
        }
        else if (isSingle)
        {
            WriteSingle(writer, (float)value);
        }
        else
        {
            WriteDouble(writer, value);
        }
    }
}
