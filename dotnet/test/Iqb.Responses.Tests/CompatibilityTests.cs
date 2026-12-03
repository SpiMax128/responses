using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Xunit;

namespace Iqb.Responses.Tests;

public sealed class CompatibilityTests
{
    [Theory]
    [InlineData(null, 0d)]
    [InlineData("", 0d)]
    [InlineData(" 1 234,5 ", 1234.5d)]
    [InlineData(true, 1d)]
    [InlineData(false, 0d)]
    [InlineData("not numeric", null)]
    public void Number_conversion_matches_reference(object? input, double? expected) =>
        Assert.Equal(expected, ValueTransforms.GetValueAsNumber(input));

    [Fact]
    public void Numeric_and_string_runtime_types_are_supported()
    {
        Assert.Equal(2d, ValueTransforms.GetValueAsNumber(2f));
        Assert.Equal(2d, ValueTransforms.GetValueAsNumber(2));
        Assert.Equal(2d, ValueTransforms.GetValueAsNumber(2L));
        Assert.Null(ValueTransforms.GetValueAsNumber(new object()));
        Assert.Null(ValueTransforms.ParseFloatPrefix(null));
        Assert.Equal(12.5d, ValueTransforms.ParseFloatPrefix(" 12.5suffix"));
        Assert.Null(ValueTransforms.ParseFloatPrefix("suffix"));
        Assert.Equal("2", ValueTransforms.GetValueAsString(2f));
        Assert.Equal("2", ValueTransforms.GetValueAsString(2));
        Assert.Equal("2", ValueTransforms.GetValueAsString(2L));
        Assert.Equal("9223372036854776000", ValueTransforms.GetValueAsString(long.MaxValue));
        Assert.Equal("true", ValueTransforms.GetValueAsString(true));
        Assert.Null(ValueTransforms.GetValueAsString(new object()));
        Assert.Equal("abc", ValueTransforms.GetValueAsString(" A B C ", ["REMOVE_ALL_SPACES", "TO_LOWER_CASE"]));
        Assert.Equal("a b", ValueTransforms.GetValueAsString("  a   b ", ["REMOVE_DISPENSABLE_SPACES"]));
    }

    [Theory]
    [InlineData(1e21, "1e+21")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(1e-6, "0.000001")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(1_000_000_000_000_000_100d, "1000000000000000100")]
    [InlineData(9223372036854775808d, "9223372036854776000")]
    [InlineData(-9223372036854775808d, "-9223372036854776000")]
    [InlineData(1d / 3d, "0.3333333333333333")]
    [InlineData(0.1d + 0.2d, "0.30000000000000004")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(double.MaxValue, "1.7976931348623157e+308")]
    // Exact powers of two have an asymmetric round-trip interval; .NET's "R" format gets these wrong.
    [InlineData(2.9802322387695312e-8, "2.9802322387695312e-8")]
    [InlineData(7.120236347223045e-307, "7.120236347223045e-307")]
    [InlineData(-0d, "0")]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    [InlineData(double.NegativeInfinity, "-Infinity")]
    public void Number_formatting_matches_ECMAScript(double value, string expected) =>
        Assert.Equal(expected, ValueTransforms.NumberToString(value));

    // The expected values are C# literals, which the compiler rounds correctly independent of the test runtime.
    [Theory]
    [InlineData("0.1", 0.1d)]
    [InlineData("-.5e-3", -0.0005d)]
    [InlineData("1e23", 1e23d)]
    [InlineData("9007199254740993", 9007199254740992d)]
    [InlineData("9007199254740995", 9007199254740996d)]
    [InlineData("0.30000000000000004", 0.30000000000000004d)]
    [InlineData("2.9802322387695312e-8", 2.9802322387695312e-8d)]
    [InlineData("7.120236347223045e-307", 7.120236347223045e-307d)]
    [InlineData("2.2250738585072011e-308", 2.2250738585072011e-308d)]
    [InlineData("2.4703282292062327e-324", 0d)]
    [InlineData("2.4703282292062328e-324", 5e-324d)]
    [InlineData("1.7976931348623158e308", double.MaxValue)]
    [InlineData("1.7976931348623159e308", double.PositiveInfinity)]
    [InlineData("1e400", double.PositiveInfinity)]
    [InlineData("1e-400", 0d)]
    [InlineData("00012.3400e002", 1234d)]
    [InlineData("0.14285714285714285", 0.14285714285714285d)]
    [InlineData("9007199254740993.5", 9007199254740994d)]
    [InlineData("18014398509481985", 18014398509481984d)]
    [InlineData("18014398509481986", 18014398509481984d)]
    [InlineData("18014398509481990", 18014398509481992d)]
    [InlineData("1234567890123456789", 1234567890123456789d)]
    [InlineData("9999999999999999999e19", 9.999999999999999999e37d)]
    [InlineData("18446744073709551615e-19", 1.8446744073709551615d)]
    [InlineData("1.234567890123456e-4", 1.234567890123456e-4d)]
    public void Number_parsing_is_correctly_rounded(string text, double expected)
    {
        Assert.True(DoubleConversion.TryParse(text, out var actual));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("-")]
    [InlineData("e5")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData(" 1")]
    [InlineData("١")]
    public void Number_parsing_rejects_malformed_text(string text) =>
        Assert.False(DoubleConversion.TryParse(text, out _));

    [Fact]
    public void Number_formatting_and_parsing_round_trip_and_round_half_to_even()
    {
        var random = new Random(20261124);
        for (var i = 0; i < 20_000; i++)
        {
            var bits = (long)(random.NextDouble() * 0x7FEFFFFFFFFFFFFFL) + 1;
            var value = BitConverter.Int64BitsToDouble(bits);
            Assert.True(DoubleConversion.TryParse(ValueTransforms.ToShortestRoundTripString(value), out var parsed));
            Assert.Equal(bits, BitConverter.DoubleToInt64Bits(parsed));

            // The exact midpoint between value and its successor rounds to the one with the even mantissa.
            var biasedExponent = (int)((bits >> 52) & 0x7FF);
            var mantissa = biasedExponent == 0 ? bits & 0xFFFFFFFFFFFFFL : (bits & 0xFFFFFFFFFFFFFL) | (1L << 52);
            var exponent = (biasedExponent == 0 ? -1074 : biasedExponent - 1075) - 1;
            var twiceMidpoint = new System.Numerics.BigInteger(2 * mantissa + 1);
            var midpoint = exponent >= 0
                ? (twiceMidpoint << exponent).ToString()
                : (twiceMidpoint * System.Numerics.BigInteger.Pow(5, -exponent)) + "e" + exponent;
            Assert.True(DoubleConversion.TryParse(midpoint, out var rounded));
            Assert.Equal(bits % 2 == 0 ? bits : bits + 1, BitConverter.DoubleToInt64Bits(rounded));
        }
    }

    [Fact]
    public void Number_parsing_is_exact_for_long_input()
    {
        // Just above or below the exact midpoint between a double and its successor, with digits far beyond the
        // 768 that are evaluated exactly, the input rounds up or down respectively.
        var random = new Random(20261202);
        for (var i = 0; i < 2_000; i++)
        {
            var bits = (long)(random.NextDouble() * 0x7FEFFFFFFFFFFFFFL) + 1;
            var biasedExponent = (int)((bits >> 52) & 0x7FF);
            var mantissa = biasedExponent == 0 ? bits & 0xFFFFFFFFFFFFFL : (bits & 0xFFFFFFFFFFFFFL) | (1L << 52);
            var exponent = (biasedExponent == 0 ? -1074 : biasedExponent - 1075) - 1;
            var twiceMidpoint = new System.Numerics.BigInteger(2 * mantissa + 1);
            var digits = exponent >= 0 ? twiceMidpoint << exponent : twiceMidpoint * System.Numerics.BigInteger.Pow(5, -exponent);
            var decimalExponent = Math.Min(exponent, 0);
            var tailLength = random.Next(1, 2_000);

            var above = digits + new string('0', tailLength - 1) + "1e" + (decimalExponent - tailLength);
            Assert.True(DoubleConversion.TryParse(above, out var up));
            Assert.Equal(bits + 1, BitConverter.DoubleToInt64Bits(up));

            var below = (digits - 1) + new string('9', tailLength) + "e" + (decimalExponent - tailLength);
            Assert.True(DoubleConversion.TryParse(below, out var down));
            Assert.Equal(bits, BitConverter.DoubleToInt64Bits(down));
        }

        Assert.True(DoubleConversion.TryParse("0." + new string('3', 1_000_000), out var third));
        Assert.Equal(1d / 3d, third);
        Assert.True(DoubleConversion.TryParse(new string('9', 1_000_000) + "e-999700", out var large));
        Assert.Equal(1e300d, large);
    }

    [Fact]
    public void Json_numbers_round_trip_exactly()
    {
        const string json = "{\"id\":\"x\",\"status\":\"VALUE_CHANGED\",\"value\":[2.9802322387695312e-8,0.30000000000000004,-0]," +
                            "\"score\":7.120236347223045e-307}";
        var response = JsonSerializer.Deserialize<Response>(json, IqbJson.Options)!;
        var values = Assert.IsType<List<object?>>(response.Value);
        Assert.Equal(2.9802322387695312e-8d, values[0]);
        Assert.Equal(0.30000000000000004d, values[1]);
        Assert.Equal(7.120236347223045e-307d, response.Score);

        var clone = IqbJson.Clone(response);
        var cloned = Assert.IsType<List<object?>>(clone.Value);
        Assert.Equal(BitConverter.DoubleToInt64Bits(2.9802322387695312e-8d), BitConverter.DoubleToInt64Bits((double)cloned[0]!));
        Assert.Equal(BitConverter.DoubleToInt64Bits(0.30000000000000004d), BitConverter.DoubleToInt64Bits((double)cloned[1]!));
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0d), BitConverter.DoubleToInt64Bits((double)cloned[2]!));
        Assert.Equal(BitConverter.DoubleToInt64Bits(7.120236347223045e-307d), BitConverter.DoubleToInt64Bits(clone.Score!.Value));
    }

    [Theory]
    [InlineData(0d, "0")]
    [InlineData(-0d, "-0")]
    [InlineData(123.456d, "123.456")]
    [InlineData(-1.5d, "-1.5")]
    [InlineData(0.0001d, "0.0001")]
    [InlineData(0.00001d, "1E-05")]
    [InlineData(1e15d, "1000000000000000")]
    [InlineData(72057594037927936d, "72057594037927940")]
    [InlineData(1e17d, "1E+17")]
    [InlineData(1e21d, "1E+21")]
    [InlineData(0.30000000000000004d, "0.30000000000000004")]
    [InlineData(2.9802322387695312e-8d, "2.9802322387695312E-08")]
    [InlineData(7.120236347223045e-307d, "7.120236347223045E-307")]
    [InlineData(double.MaxValue, "1.7976931348623157E+308")]
    [InlineData(5e-324d, "5E-324")]
    public void Json_numbers_are_written_like_System_Text_Json_on_NET_10(double value, string expected)
    {
        var response = new Response { Id = "x", Status = ResponseStatus.Unset, Value = new List<object?> { value } };
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":[" + expected + "]}",
            JsonSerializer.Serialize(response, IqbJson.Options));

        // On .NET 10, System.Text.Json itself writes double properties; before 10.0.15 it misformats some exact
        // powers of two, so these are checked only for the values the library writes on every target.
        var isPowerOfTwo = (BitConverter.DoubleToInt64Bits(value) & 0xFFFFFFFFFFFFFL) == 0;
        if (!isPowerOfTwo)
        {
            Assert.EndsWith(",\"score\":" + expected + "}",
                JsonSerializer.Serialize(new Response { Id = "x", Score = value }, IqbJson.Options));
        }
    }

    [Fact]
    public void Json_numbers_keep_the_System_Text_Json_contract()
    {
        var overflow = JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"value\":[1e400,-1e400],\"score\":1e400}", IqbJson.Options)!;
        Assert.Equal([double.PositiveInfinity, double.NegativeInfinity], Assert.IsType<List<object?>>(overflow.Value));
        Assert.Equal(double.PositiveInfinity, overflow.Score);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":\"1\"}", IqbJson.Options));
        Assert.Null(JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":null}", IqbJson.Options)!.Score);
    }

    [Fact]
    public void Json_number_handling_applies_to_double_properties()
    {
        var reading = new JsonSerializerOptions(IqbJson.Options)
        {
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        double? Score(string json) =>
            JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":" + json + "}", reading)!.Score;
        Assert.Equal(1.5d, Score("\"1.5\""));
        Assert.Equal(0.30000000000000004d, Score("\"0.30000000000000004\""));
        Assert.Equal(1.5d, Score("1.5"));
        Assert.Equal(double.NaN, Score("\"NaN\""));
        Assert.Equal(double.NegativeInfinity, Score("\"-Infinity\""));
        Assert.Throws<JsonException>(() => Score("\"1.5x\""));
        Assert.Throws<JsonException>(() => Score("\"1e400\""));
        Assert.EndsWith(",\"score\":\"NaN\"}",
            JsonSerializer.Serialize(new Response { Id = "x", Score = double.NaN }, reading));

        var writing = new JsonSerializerOptions(IqbJson.Options) { NumberHandling = JsonNumberHandling.WriteAsString };
        Assert.EndsWith(",\"score\":\"0.30000000000000004\"}",
            JsonSerializer.Serialize(new Response { Id = "x", Score = 0.30000000000000004d }, writing));
        Assert.EndsWith(",\"score\":\"1E+21\"}", JsonSerializer.Serialize(new Response { Id = "x", Score = 1e21d }, writing));
        Assert.EndsWith(",\"score\":\"NaN\"}", JsonSerializer.Serialize(new Response { Id = "x", Score = double.NaN }, writing));

        // As in System.Text.Json, reading numbers from strings admits the named literals, too.
        var fromString = new JsonSerializerOptions(IqbJson.Options) { NumberHandling = JsonNumberHandling.AllowReadingFromString };
        Assert.Equal(double.PositiveInfinity,
            JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":\"Infinity\"}", fromString)!.Score);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":\"1e400\"}", fromString));
    }

    [Fact]
    public void Json_number_handling_of_properties_and_types_applies_to_double_properties()
    {
        static JsonSerializerOptions With(Action<JsonTypeInfo> modifier) => new(IqbJson.Options)
        {
            TypeInfoResolver = (IqbJson.Options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(modifier)
        };
        var property = With(typeInfo =>
        {
            if (typeInfo.Type != typeof(Response)) return;
            foreach (var info in typeInfo.Properties)
            {
                if (info.Name == "score") info.NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString;
            }
        });
        Assert.Equal(1.5d, JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":\"1.5\"}", property)!.Score);
        Assert.EndsWith(",\"score\":\"1.5\"}", JsonSerializer.Serialize(new Response { Id = "x", Score = 1.5d }, property));
        Assert.Null(JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":null}", property)!.Score);

        var type = With(typeInfo =>
        {
            if (typeInfo.Type == typeof(Response)) typeInfo.NumberHandling = JsonNumberHandling.AllowReadingFromString;
        });
        Assert.Equal(1.5d, JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"score\":\"1.5\"}", type)!.Score);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CodeData>("{\"id\":1,\"score\":\"1.5\"}", type));
    }

    [Fact]
    public void Json_numbers_of_other_types_keep_the_System_Text_Json_converters()
    {
        var value = JsonSerializer.Deserialize<NumberHandlingSample>("{\"value\":\"2.5\",\"values\":[\"1.5\",2]}", IqbJson.Options)!;
        Assert.Equal(2.5d, value.Value);
        Assert.Equal([1.5d, 2d], value.Values);
    }

    private sealed class NumberHandlingSample
    {
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public double Value { get; set; }

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public List<double> Values { get; set; } = [];
    }

    [Theory]
    [InlineData(0.1f, "0.1", 0.1d)]
    [InlineData(-2.5f, "-2.5", -2.5d)]
    [InlineData(-0f, "-0", -0d)]
    [InlineData(16777216f, "16777216", 16777216d)]
    [InlineData(1e10f, "1E+10", 1e10d)]
    [InlineData(float.MaxValue, "3.4028235E+38", 3.4028235e38d)]
    [InlineData(float.Epsilon, "1E-45", 1e-45d)]
    [InlineData(1.17549435e-38f, "1.1754944E-38", 1.1754944e-38d)]
    public void Float_values_are_written_like_System_Text_Json_on_NET_10(float value, string expected, double readBack)
    {
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":" + expected + "}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = value }, IqbJson.Options));
        var clone = IqbJson.Clone(new Response { Id = "x", Value = value });
        Assert.Equal(BitConverter.DoubleToInt64Bits(readBack), BitConverter.DoubleToInt64Bits((double)clone.Value!));
    }

    public static TheoryData<object, string> NumberCollections => new()
    {
        { new float[] { 0.1f, -2.5f, 1e10f }, "[0.1,-2.5,1E+10]" },
        { new List<float> { 0.1f, -2.5f, 1e10f }, "[0.1,-2.5,1E+10]" },
        { new float?[] { 0.1f, null, 1e10f }, "[0.1,null,1E+10]" },
        { new List<float?> { 0.1f, null, 1e10f }, "[0.1,null,1E+10]" },
        { new double[] { 0.1, -2.5, 1e300 }, "[0.1,-2.5,1E+300]" },
        { new List<double> { 0.1, -2.5, 1e300 }, "[0.1,-2.5,1E+300]" },
        { new double?[] { 0.1, null, 1e300 }, "[0.1,null,1E+300]" },
        { new List<double?> { 0.1, null, 1e300 }, "[0.1,null,1E+300]" },
        { new ReadOnlyMemory<float>([0.1f, -2.5f, 1e10f]), "[0.1,-2.5,1E+10]" },
        { new Memory<float>([0.1f, -2.5f, 1e10f]), "[0.1,-2.5,1E+10]" },
        { new ReadOnlyMemory<double>([0.1, -2.5, 1e300]), "[0.1,-2.5,1E+300]" },
        { new Memory<double?>([0.1, null, 1e300]), "[0.1,null,1E+300]" }
    };

    [Theory]
    [MemberData(nameof(NumberCollections))]
    public void Number_collections_are_written_like_System_Text_Json_on_NET_10(object value, string expected)
    {
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":" + expected + "}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = value }, IqbJson.Options));
    }

    public static TheoryData<JsonNumberHandling, object, string> NumberCollectionsWithNumberHandling => new()
    {
        { JsonNumberHandling.WriteAsString, new float[] { 0.1f, 1e10f }, "[\"0.1\",\"1E+10\"]" },
        { JsonNumberHandling.WriteAsString, new List<double?> { 0.1, null, 1e300 }, "[\"0.1\",null,\"1E+300\"]" },
        { JsonNumberHandling.WriteAsString, new double[] { double.NaN }, "[\"NaN\"]" },
        { JsonNumberHandling.AllowNamedFloatingPointLiterals, new float[] { 0.1f, float.NegativeInfinity }, "[0.1,\"-Infinity\"]" },
        { JsonNumberHandling.AllowNamedFloatingPointLiterals, new Memory<double>([double.PositiveInfinity]), "[\"Infinity\"]" },
        { JsonNumberHandling.AllowReadingFromString, new List<float> { 0.1f }, "[0.1]" }
    };

    [Theory]
    [MemberData(nameof(NumberCollectionsWithNumberHandling))]
    public void Number_collections_are_written_with_the_number_handling_of_System_Text_Json(
        JsonNumberHandling handling, object value, string expected)
    {
        var options = new JsonSerializerOptions(IqbJson.Options) { NumberHandling = handling };
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":" + expected + "}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = value }, options));
    }

    [Fact]
    public void Number_collections_are_written_by_the_converters_of_the_options()
    {
        var options = new JsonSerializerOptions(IqbJson.Options);
        options.Converters.Add(new FixedListConverter());
        options.Converters.Add(new FixedSingleConverter());
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":\"list\"}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new List<float> { 0.1f } }, options));
        Assert.Equal("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":[\"single\"]}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new float[] { 0.1f } }, options));
    }

    private sealed class FixedListConverter : JsonConverter<List<float>>
    {
        public override List<float> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, List<float> value, JsonSerializerOptions options) =>
            writer.WriteStringValue("list");
    }

    private sealed class FixedSingleConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            writer.WriteStringValue("single");
    }

    [Fact]
    public void Numbers_are_indented_like_other_values()
    {
        var options = new JsonSerializerOptions(IqbJson.Options) { WriteIndented = true, NewLine = "\n" };
        Assert.Equal("{\n  \"id\": \"x\",\n  \"status\": \"UNSET\",\n  \"value\": [\n    0.1,\n    2,\n    1E+21\n  ]\n}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new List<object> { 0.1, 2d, 1e21 } }, options));
        Assert.Equal("{\n  \"id\": \"x\",\n  \"status\": \"UNSET\",\n  \"value\": [\n    0.1,\n    1E+10\n  ]\n}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new float[] { 0.1f, 1e10f } }, options));
        options = new JsonSerializerOptions(options) { NumberHandling = JsonNumberHandling.WriteAsString };
        Assert.Equal("{\n  \"id\": \"x\",\n  \"status\": \"UNSET\",\n  \"value\": [\n    \"0.1\",\n    \"1E+10\"\n  ]\n}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new List<float> { 0.1f, 1e10f } }, options));
    }

    [Fact]
    public void Number_collections_keep_the_reference_metadata_of_System_Text_Json()
    {
        var options = new JsonSerializerOptions(IqbJson.Options) { ReferenceHandler = ReferenceHandler.Preserve };
        Assert.Equal("{\"$id\":\"1\",\"id\":\"x\",\"status\":\"UNSET\",\"value\":{\"$id\":\"1\",\"$values\":[0.1,null]}}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new List<float?> { 0.1f, null } }, options));
        Assert.Equal("{\"$id\":\"1\",\"id\":\"x\",\"status\":\"UNSET\",\"value\":[0.1]}",
            JsonSerializer.Serialize(new Response { Id = "x", Value = new float[] { 0.1f } }, options));
    }

    [Fact]
    public void Number_text_is_rounded_exactly_wherever_it_is_parsed()
    {
        // Only the digits after the 17th decide that this rounds up to 2^53 + 2.
        const string text = "9007199254740993.00000000000000000001";
        const double expected = 9007199254740994d;
        Assert.Equal(expected, ValueTransforms.GetValueAsNumber(text));
        Assert.Equal(expected, ValueTransforms.ParseFloatPrefix(text));
        Assert.Equal(expected, SolverExpression.Evaluate(text));
        Assert.Equal(expected, JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"value\":" + text + "}", IqbJson.Options)!.Value);
    }

    [Fact]
    public void Float_values_are_coded_like_their_text()
    {
        var coding = new VariableCodingData
        {
            Id = "x",
            SourceType = "BASE",
            Codes =
            [
                new CodeData
                {
                    Id = 1d,
                    Type = "FULL_CREDIT",
                    Score = 1d,
                    RuleSets = [new RuleSet { Rules = [new CodingRule { Method = "NUMERIC_MATCH", Parameters = ["0.1"] }] }]
                }
            ]
        };
        var result = CodingFactory.Code(new Response { Id = "x", Status = ResponseStatus.ValueChanged, Value = 0.1f }, coding);
        Assert.Equal(ResponseStatus.CodingComplete, result.Status);
        Assert.Equal(1d, result.Code);
    }

    public static TheoryData<object> NumberCollectionsWithOneTenth => new()
    {
        new float[] { 0.1f },
        new List<float> { 0.1f },
        new float?[] { 0.1f },
        new List<float?> { 0.1f },
        new double[] { 0.1 },
        new List<double> { 0.1 },
        new ReadOnlyMemory<float>([0.1f]),
        new Memory<float>([0.1f])
    };

    [Theory]
    [MemberData(nameof(NumberCollectionsWithOneTenth))]
    public void Number_collection_elements_are_coded_like_their_text(object value)
    {
        var coding = new VariableCodingData
        {
            Id = "x",
            SourceType = "BASE",
            Codes =
            [
                new CodeData
                {
                    Id = 1d,
                    Type = "FULL_CREDIT",
                    Score = 1d,
                    RuleSets =
                    [
                        new RuleSet
                        {
                            ValueArrayPos = "ANY_OPEN",
                            Rules = [new CodingRule { Method = "NUMERIC_MATCH", Parameters = ["0.1"] }]
                        }
                    ]
                }
            ]
        };
        var result = CodingFactory.Code(new Response { Id = "x", Status = ResponseStatus.ValueChanged, Value = value }, coding);
        Assert.Equal(ResponseStatus.CodingComplete, result.Status);
        Assert.Equal(1d, result.Code);
    }

    [Fact]
    public void Fast_shortest_digits_agree_with_exact_arithmetic()
    {
        static (string, int) Exact(double value)
        {
            var bits = BitConverter.DoubleToInt64Bits(value);
            var biasedExponent = (int)((bits >> 52) & 0x7FF);
            var fraction = bits & 0xFFFFFFFFFFFFFL;
            return DoubleConversion.ShortestDigitsExact(
                biasedExponent == 0 ? fraction : fraction | (1L << 52),
                biasedExponent == 0 ? -1074 : biasedExponent - 1075,
                fraction == 0 && biasedExponent > 1);
        }

        var values = new List<double> { double.Epsilon, double.MaxValue, 2.2250738585072014e-308, 2.2250738585072009e-308 };
        for (var exponent = -1074; exponent <= 1023; exponent++)
        {
            var power = Math.Pow(2, exponent);
            values.Add(power);
            values.Add(BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(power) + 1));
            if (exponent > -1074) values.Add(BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(power) - 1));
        }
        var random = new Random(20261201);
        for (var i = 0; i < 50_000; i++)
        {
            values.Add(BitConverter.Int64BitsToDouble((long)(random.NextDouble() * 0x7FEFFFFFFFFFFFFFL) + 1));
            values.Add(random.Next(1, 1_000_000) / Math.Pow(10, random.Next(0, 8)));
        }
        foreach (var value in values)
        {
            Assert.Equal(Exact(value), DoubleConversion.ShortestDigits(value));
        }
    }

    [Theory]
    [InlineData("İ", "i\u0307")]
    [InlineData("ΟΣ", "ος")]
    [InlineData("ΟΣΑ", "οσα")]
    [InlineData("AΣ\u0301", "aς\u0301")]
    public void Lowercasing_matches_ECMAScript(string value, string expected) =>
        Assert.Equal(expected, ValueTransforms.GetValueAsString(value, ["TO_LOWER_CASE"]));

    [Fact]
    public void Portable_regex_analysis_rejects_runtime_specific_patterns()
    {
        Assert.Equal(PortableRegexStatus.Portable, PortableRegex.Analyze("^[A-Za-z0-9 _.,-]*$"));
        Assert.Equal(PortableRegexStatus.Invalid, PortableRegex.Analyze("["));
        Assert.Equal(PortableRegexStatus.Unsupported, PortableRegex.Analyze("\\p{L}+"));
        Assert.Equal(PortableRegexStatus.Unsupported, PortableRegex.Analyze("(?=a)"));
        Assert.Equal(PortableRegexStatus.Unsupported, PortableRegex.Analyze("é"));
    }

    [Fact]
    public void String_transforms_cover_fragments_sorting_and_empty_values()
    {
        Assert.Equal("ab", ValueTransforms.TransformString(" A B ", ["IGNORE_ALL_SPACES", "IGNORE_CASE"]));
        Assert.Equal("a b", ValueTransforms.TransformString("  A   B ", ["IGNORE_DISPENSABLE_SPACES", "IGNORE_CASE"]));
        var fragments = Assert.IsType<List<object?>>(ValueTransforms.TransformString("A12", [], new Regex("([A-Z])(\\d+)", RegexOptions.None, TimeSpan.FromMilliseconds(500))));
        Assert.Equal(["A", "12"], fragments);
        Assert.Empty(Assert.IsType<List<object?>>(ValueTransforms.TransformString("none", [], new Regex("(\\d+)", RegexOptions.None, TimeSpan.FromMilliseconds(500)))));
        var sorted = Assert.IsType<List<object?>>(ValueTransforms.TransformValue(new List<object?> { "b", "a" }, string.Empty, true));
        Assert.Equal(["a", "b"], sorted);
        Assert.True(ValueTransforms.IsEmptyValue(new List<object?>()));
        Assert.True(ValueTransforms.IsArray(sorted));
        Assert.Equal(2, ValueTransforms.AsArray(sorted).Count);
    }

    [Theory]
    [InlineData("1 == 1", true)]
    [InlineData("1 != 2", true)]
    [InlineData("1 <= 2", true)]
    [InlineData("2 >= 1", true)]
    [InlineData("1 < 2", true)]
    [InlineData("2 > 1", true)]
    [InlineData("5 % 2", 1d)]
    [InlineData("+2", 2d)]
    [InlineData("(2 + .5) * 2", 5d)]
    [InlineData("1e2", 100d)]
    [InlineData("null == null", true)]
    [InlineData("true != false", true)]
    public void Solver_parser_supports_its_declared_grammar(string expression, object expected) =>
        Assert.Equal(expected, SolverExpression.Evaluate(expression));

    // Expected values are V8's Math.cbrt and Math.log2; .NET's Math.Cbrt and Math.Log2 differ in the last bit here.
    [Theory]
    [InlineData("cbrt(-486)", -7.86222418262669d)]
    [InlineData("cbrt(812)", 9.329363390985685d)]
    [InlineData("cbrt(3051.8446667361277)", 14.505102709418592d)]
    [InlineData("cbrt(-231)", -6.135792439661959d)]
    [InlineData("log2(2.723193961532422)", 1.4452997430777266d)]
    [InlineData("log2(0.8452806602443008)", -0.2424976530024595d)]
    [InlineData("log2(0.08035121792012412)", -3.637536298120694d)]
    [InlineData("log2(0.3622858030080264)", -1.4647998232701231d)]
    public void Solver_cbrt_and_log2_match_V8_exactly(string expression, double expected) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected),
            BitConverter.DoubleToInt64Bits((double)SolverExpression.Evaluate(expression)!));

    [Theory]
    [InlineData("garbage")]
    [InlineData("1 +")]
    [InlineData("1e")]
    [InlineData("true ? 1")]
    [InlineData("1 ? 2 : 3")]
    [InlineData("true + 1")]
    [InlineData("true false")]
    public void Solver_parser_rejects_invalid_input(string expression) =>
        Assert.Throws<FormatException>(() => SolverExpression.Evaluate(expression));

    [Fact]
    public void Solver_parser_enforces_limits()
    {
        Assert.Throws<FormatException>(() => SolverExpression.Evaluate(new string('1', 16_385)));
        Assert.Throws<FormatException>(() => SolverExpression.Evaluate(new string('(', 65) + "1" + new string(')', 65)));
    }

    [Fact]
    public void Json_writer_supports_scalar_union_runtime_types()
    {
        foreach (var value in new object[] { (byte)1, 2, 3L, 4f, 5d, 6m, "x", true })
        {
            var json = JsonSerializer.Serialize(new CodeData { Id = value }, IqbJson.Options);
            Assert.NotEmpty(json);
        }
        var custom = JsonSerializer.Serialize(new VariableValue { Value = DateTime.UnixEpoch, Label = string.Empty }, IqbJson.Options);
        Assert.Contains("1970", custom);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Response>("{\"id\":\"x\",\"status\":\"UNSET\",\"value\":{}}", IqbJson.Options));
    }

    [Fact]
    public void Derivation_handles_status_propagation_and_source_variants()
    {
        var manual = Coding("m", "MANUAL", "a", "b");
        Assert.Equal(ResponseStatus.PartlyDisplayed, CodingSchemeFactory.DeriveValue([], manual,
            [Response("a", ResponseStatus.Displayed), Response("b", ResponseStatus.NotReached)]).Status);
        Assert.Equal(ResponseStatus.CodingIncomplete, CodingSchemeFactory.DeriveValue([], manual,
            [Response("a", ResponseStatus.IntendedIncomplete), Response("b", ResponseStatus.IntendedIncomplete)]).Status);

        var copy = Coding("c", "COPY_VALUE", "a");
        Assert.Equal(ResponseStatus.DerivePending, CodingSchemeFactory.DeriveValue([], copy,
            [Response("a", ResponseStatus.DerivePending)]).Status);
        Assert.Null(CodingSchemeFactory.DeriveValue([], copy, [Response("a", ResponseStatus.ValueChanged, 0d)]).Value);

        var unknown = Coding("u", "UNKNOWN", "a");
        Assert.Equal(ResponseStatus.DeriveError, CodingSchemeFactory.DeriveValue([], unknown,
            [Response("a", ResponseStatus.CodingComplete)]).Status);

        var unique = Coding("q", "UNIQUE_VALUES", "a", "b");
        unique.SourceParameters!.Processing = ["TO_NUMBER"];
        var uniqueResult = CodingSchemeFactory.DeriveValue([], unique,
            [Response("a", ResponseStatus.CodingComplete, new List<object?> { "1", "2" }), Response("b", ResponseStatus.CodingComplete, new List<object?> { 1d, 3d })]);
        Assert.Equal(true, uniqueResult.Value);
    }

    [Theory]
    [InlineData("${a:4} + 1", null, ResponseStatus.NoCoding, 5d)]
    [InlineData("${a:INC} + 1", null, ResponseStatus.NoCoding, null)]
    [InlineData("${a:ERROR:3} + 1", "text", ResponseStatus.NoCoding, 4d)]
    [InlineData("${a:ERROR:INC} + 1", "text", ResponseStatus.NoCoding, null)]
    public void Solver_placeholder_policies_are_applied(string expression, object? value, string status, double? expected)
    {
        var sourceCoding = Coding("a", "BASE");
        var solver = Coding("d", "SOLVER", "a");
        solver.SourceParameters!.SolverExpression = expression;
        var result = CodingSchemeFactory.DeriveValue([sourceCoding, solver], solver, [Response("a", status, value)]);
        if (expected is not null) Assert.Equal(expected, result.Value);
        else Assert.Contains(result.Status, new[] { ResponseStatus.CodingIncomplete, ResponseStatus.DeriveError });
    }

    [Fact]
    public void Invalid_solver_tokens_and_fragments_fail_deterministically()
    {
        var source = Coding("a", "BASE");
        source.Fragmenting = "([A-Z])(\\d+)";
        foreach (var expression in new[] { "${a:}", "${a::INC}", "${a[bad]}", "${bad alias}", "${a:1:2:3}", "${missing} + 1" })
        {
            var solver = Coding("d", "SOLVER", "a");
            solver.SourceParameters!.SolverExpression = expression;
            Assert.Equal(ResponseStatus.DeriveError, CodingSchemeFactory.DeriveValue([source, solver], solver,
                [Response("a", ResponseStatus.NoCoding, "A12")]).Status);
        }
        var fragmentSolver = Coding("d", "SOLVER", "a");
        fragmentSolver.SourceParameters!.SolverExpression = "${a[1]} + 1";
        Assert.Equal(13d, CodingSchemeFactory.DeriveValue([source, fragmentSolver], fragmentSolver,
            [Response("a", ResponseStatus.NoCoding, "A12")]).Value);

        fragmentSolver.SourceParameters.SolverExpression = "${a[5]:9} + 1";
        Assert.Equal(10d, CodingSchemeFactory.DeriveValue([source, fragmentSolver], fragmentSolver,
            [Response("a", ResponseStatus.NoCoding, "A12")]).Value);
        source.Fragmenting = "[";
        fragmentSolver.SourceParameters.SolverExpression = "${a[0]} + 1";
        Assert.Equal(ResponseStatus.DeriveError, CodingSchemeFactory.DeriveValue([source, fragmentSolver], fragmentSolver,
            [Response("a", ResponseStatus.NoCoding, "A12")]).Status);
    }

    private static VariableCodingData Coding(string id, string sourceType, params string[] sources) => new()
    {
        Id = id,
        Alias = id,
        SourceType = sourceType,
        DeriveSources = [.. sources],
        SourceParameters = new VariableSourceParameters { Processing = [], SolverExpression = string.Empty },
        Processing = [],
        Codes = []
    };

    private static Response Response(string id, string status, object? value = null) => new() { Id = id, Status = status, Value = value };
}
