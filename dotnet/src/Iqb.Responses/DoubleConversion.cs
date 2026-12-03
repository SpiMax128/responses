using System.Globalization;
using System.Numerics;
using System.Text;

namespace Iqb.Responses;

/// <summary>
/// Exact conversions between <see cref="double"/> and decimal text that behave identically on every runtime.
/// .NET Framework neither formats nor parses doubles with more than 15 significant digits correctly, so the
/// netstandard2.0 build cannot rely on the runtime for ECMAScript-compatible results.
/// </summary>
internal static partial class DoubleConversion
{
    /// <summary>
    /// Whether numbers are parsed with <see cref="TryParse(ReadOnlySpan{char}, out double)"/> instead of the runtime:
    /// set in <c>Polyfills/DoubleConversion.OwnParser.cs</c> for netstandard2.0. The runtime parser of .NET 10 is
    /// exact, that of .NET Framework is not.
    /// </summary>
    internal static bool UsesOwnParser { get; } = GetUsesOwnParser();

    private static bool GetUsesOwnParser()
    {
        var own = false;
        UseOwnParser(ref own);
        return own;
    }

    static partial void UseOwnParser(ref bool own);

    /// <summary>
    /// Parses decimal text that the caller has already scanned: with <c>double.TryParse</c> or, where
    /// <see cref="UsesOwnParser"/>, with <see cref="TryParse(string, out double)"/>.
    /// </summary>
    internal static bool TryParseNumber(string text, out double value) => UsesOwnParser
        ? TryParse(text, out value)
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static readonly BigInteger TwoPow52 = BigInteger.One << 52;
    private static readonly BigInteger TwoPow53 = BigInteger.One << 53;

    private static readonly double[] ExactPowersOfTen =
    [
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11,
        1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22
    ];

    /// <summary>The significant digits <see cref="TryParse(ReadOnlySpan{char}, out double)"/> evaluates: 768 and a sticky digit.</summary>
    private const int MaxExactDigits = 769;

    /// <summary>The most digits <see cref="ShortestDigits(double, Span{char}, out int)"/> writes.</summary>
    internal const int MaxShortestDigits = 18;

    /// <summary>
    /// Returns the digits of the shortest decimal that reads back as the finite, positive <paramref name="value"/>;
    /// among equally short ones the closest, and on a tie the even one, as ECMAScript's Number::toString requires.
    /// The value equals <c>0.Digits × 10^PointPosition</c>.
    /// </summary>
    internal static (string Digits, int PointPosition) ShortestDigits(double value)
    {
        Span<char> digits = stackalloc char[MaxShortestDigits];
        var length = ShortestDigits(value, digits, out var pointPosition);
        return (digits.Slice(0, length).ToString(), pointPosition);
    }

    /// <summary>
    /// Writes the digits described by <see cref="ShortestDigits(double)"/> to <paramref name="digits"/>, which holds
    /// at least <see cref="MaxShortestDigits"/> characters, and returns their number.
    /// </summary>
    /// <remarks>
    /// Like V8, this tries the fast Grisu3 algorithm first and falls back to exact integer arithmetic for the
    /// few values (about 0.5 %) for which Grisu3 cannot guarantee the result.
    /// </remarks>
    internal static int ShortestDigits(double value, Span<char> digits, out int pointPosition)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var biasedExponent = (int)((bits >> 52) & 0x7FF);
        var fraction = bits & 0xFFFFFFFFFFFFFL;
        var mantissa = biasedExponent == 0 ? fraction : fraction | (1L << 52);
        var exponent = biasedExponent == 0 ? -1074 : biasedExponent - 1075;
        // At an exact power of two the next smaller double is only half as far away as the next larger one.
        var asymmetric = fraction == 0 && biasedExponent > 1;
        if (Grisu3.TryShortest((ulong)mantissa, exponent, asymmetric, digits, out var length, out pointPosition))
            return length;

        var (exactDigits, exactPointPosition) = ShortestDigitsExact(mantissa, exponent, asymmetric);
        exactDigits.AsSpan().CopyTo(digits);
        pointPosition = exactPointPosition;
        return exactDigits.Length;
    }

    /// <summary>
    /// Returns the digits of the shortest decimal that reads back as the finite, positive <see cref="float"/>
    /// <paramref name="value"/>, like <see cref="ShortestDigits(double)"/>.
    /// </summary>
    internal static (string Digits, int PointPosition) ShortestDigits(float value)
    {
        Span<char> digits = stackalloc char[MaxShortestDigits];
        var length = ShortestDigits(value, digits, out var pointPosition);
        return (digits.Slice(0, length).ToString(), pointPosition);
    }

    /// <summary>
    /// Writes the digits described by <see cref="ShortestDigits(float)"/> to <paramref name="digits"/>, which holds
    /// at least <see cref="MaxShortestDigits"/> characters, and returns their number.
    /// </summary>
    /// <remarks>
    /// Like the single-precision shortest mode of double-conversion, this runs Grisu3 on the rounding interval of the
    /// float and falls back to exact integer arithmetic where Grisu3 cannot guarantee the result.
    /// </remarks>
    internal static int ShortestDigits(float value, Span<char> digits, out int pointPosition)
    {
        var bits = BitConverter.SingleToInt32Bits(value);
        var biasedExponent = (bits >> 23) & 0xFF;
        var fraction = bits & 0x7FFFFF;
        var mantissa = biasedExponent == 0 ? fraction : fraction | (1 << 23);
        var exponent = biasedExponent == 0 ? -149 : biasedExponent - 150;
        // At an exact power of two the next smaller float is only half as far away as the next larger one.
        var asymmetric = fraction == 0 && biasedExponent > 1;
        if (Grisu3.TryShortest((ulong)mantissa, exponent, asymmetric, digits, out var length, out pointPosition))
            return length;

        var (exactDigits, exactPointPosition) = ShortestDigitsExact(mantissa, exponent, asymmetric);
        exactDigits.AsSpan().CopyTo(digits);
        pointPosition = exactPointPosition;
        return exactDigits.Length;
    }

    /// <summary>
    /// Returns the digits of the shortest decimal that reads back as the positive binary floating-point number
    /// <paramref name="mantissa"/> × 2^<paramref name="exponent"/>; among equally short ones the closest, and on a tie
    /// the even one. <paramref name="asymmetric"/> marks exact powers of two above the smallest normal.
    /// </summary>
    /// <remarks>The free-format algorithm of Burger and Dybvig, using exact integer arithmetic.</remarks>
    internal static (string Digits, int PointPosition) ShortestDigitsExact(long mantissa, int exponent, bool asymmetric)
    {
        // A reader rounding half to even maps the interval boundaries to this value iff its mantissa is even.
        var inclusive = (mantissa & 1) == 0;
        var value = mantissa * Math.Pow(2, exponent);

        // value = r / s; the boundaries of its rounding interval are (r - mMinus) / s and (r + mPlus) / s.
        BigInteger r, s, mPlus, mMinus;
        if (exponent >= 0)
        {
            var ulp = BigInteger.One << exponent;
            if (asymmetric)
            {
                r = mantissa * ulp * 4; s = 4; mPlus = ulp * 2; mMinus = ulp;
            }
            else
            {
                r = mantissa * ulp * 2; s = 2; mPlus = ulp; mMinus = ulp;
            }
        }
        else if (asymmetric)
        {
            r = new BigInteger(mantissa) * 4; s = BigInteger.One << (2 - exponent); mPlus = 2; mMinus = BigInteger.One;
        }
        else
        {
            r = new BigInteger(mantissa) * 2; s = BigInteger.One << (1 - exponent); mPlus = BigInteger.One; mMinus = BigInteger.One;
        }

        // Scale so that 0.1 <= upper boundary < 1, i.e. the first generated digit is the leading one.
        var pointPosition = (int)Math.Ceiling(Math.Log10(value) - 1e-10);
        if (pointPosition >= 0)
        {
            s *= BigInteger.Pow(10, pointPosition);
        }
        else
        {
            var scale = BigInteger.Pow(10, -pointPosition);
            r *= scale; mPlus *= scale; mMinus *= scale;
        }
        while (ReachesOne(r + mPlus))
        {
            s *= 10;
            pointPosition++;
        }
        while (!ReachesOne((r + mPlus) * 10))
        {
            r *= 10; mPlus *= 10; mMinus *= 10;
            pointPosition--;
        }

        var digits = new StringBuilder(17);
        while (true)
        {
            r *= 10; mPlus *= 10; mMinus *= 10;
            var digit = (int)BigInteger.DivRem(r, s, out r);
            var lowerFits = inclusive ? r <= mMinus : r < mMinus;
            var upperFits = ReachesOne(r + mPlus);
            if (!lowerFits && !upperFits)
            {
                digits.Append((char)('0' + digit));
                continue;
            }
            if (lowerFits && upperFits)
            {
                var comparison = (r * 2).CompareTo(s);
                if (comparison > 0 || (comparison == 0 && digit % 2 == 1)) digit++;
            }
            else if (upperFits)
            {
                digit++;
            }
            digits.Append((char)('0' + digit));
            return (digits.ToString(), pointPosition);
        }

        bool ReachesOne(BigInteger numerator) => inclusive ? numerator >= s : numerator > s;
    }

    /// <summary>
    /// Formats the finite <paramref name="value"/> exactly as <c>double.ToString("R")</c> does on .NET Core 3.0 and
    /// later (<c>"1E+21"</c>, <c>"1E-07"</c>, <c>"0.0001"</c>, <c>"-0"</c>), but with the digits of
    /// <see cref="ShortestDigits(double)"/>: .NET 10 up to 10.0.14 misformats some exact powers of two, and .NET Framework
    /// emits up to 17 digits that are not always correctly rounded and drops the sign of negative zero.
    /// </summary>
    internal static string ToRoundTripString(double value)
    {
        Span<char> text = stackalloc char[MaxRoundTripLength];
        return text.Slice(0, FormatRoundTrip(value, text)).ToString();
    }

    /// <summary>The most characters <see cref="FormatRoundTrip(double, Span{char})"/> writes.</summary>
    internal const int MaxRoundTripLength = 40;

    /// <summary>
    /// Writes <see cref="ToRoundTripString"/>'s text to <paramref name="destination"/>, which holds at least
    /// <see cref="MaxRoundTripLength"/> characters, and returns its length.
    /// </summary>
    internal static int FormatRoundTrip(double value, Span<char> destination)
    {
        var negative = value < 0 || (value == 0d && BitConverter.DoubleToInt64Bits(value) < 0);
        if (value == 0d) return FormatRoundTrip(negative, "0".AsSpan(), 1, 17, destination);
        Span<char> digits = stackalloc char[MaxShortestDigits];
        var digitCount = ShortestDigits(Math.Abs(value), digits, out var pointPosition);
        return FormatRoundTrip(negative, digits.Slice(0, digitCount), pointPosition, 17, destination);
    }

    /// <summary>
    /// Writes the finite <paramref name="value"/> as <c>float.ToString("R")</c> does on .NET Core 3.0 and later
    /// (<c>"0.1"</c>, <c>"1E+10"</c>), and returns the length; see <see cref="FormatRoundTrip(double, Span{char})"/>.
    /// </summary>
    internal static int FormatRoundTrip(float value, Span<char> destination)
    {
        var negative = value < 0 || (value == 0f && float.IsNegativeInfinity(1f / value));
        if (value == 0f) return FormatRoundTrip(negative, "0".AsSpan(), 1, 9, destination);
        Span<char> digits = stackalloc char[MaxShortestDigits];
        var digitCount = ShortestDigits(Math.Abs(value), digits, out var pointPosition);
        return FormatRoundTrip(negative, digits.Slice(0, digitCount), pointPosition, 9, destination);
    }

    /// <summary>
    /// Writes <c>0.<paramref name="digits"/> × 10^<paramref name="pointPosition"/></c> in the layout of the "R"
    /// format, which switches to exponential notation above <paramref name="maxRoundTripDigits"/> integer digits and
    /// below 0.0001.
    /// </summary>
    private static int FormatRoundTrip(
        bool negative, ReadOnlySpan<char> digits, int pointPosition, int maxRoundTripDigits, Span<char> destination)
    {
        var length = 0;
        if (negative) destination[length++] = '-';
        var digitCount = digits.Length;
        if (pointPosition > maxRoundTripDigits || pointPosition < -3)
        {
            destination[length++] = digits[0];
            if (digitCount > 1)
            {
                destination[length++] = '.';
                Append(destination, ref length, digits.Slice(1));
            }
            var exponent = pointPosition - 1;
            destination[length++] = 'E';
            destination[length++] = exponent < 0 ? '-' : '+';
            exponent = Math.Abs(exponent);
            if (exponent >= 100) destination[length++] = (char)('0' + exponent / 100);
            destination[length++] = (char)('0' + exponent / 10 % 10);
            destination[length++] = (char)('0' + exponent % 10);
        }
        else if (pointPosition <= 0)
        {
            destination[length++] = '0';
            destination[length++] = '.';
            for (var i = 0; i < -pointPosition; i++) destination[length++] = '0';
            Append(destination, ref length, digits);
        }
        else if (pointPosition >= digitCount)
        {
            Append(destination, ref length, digits);
            for (var i = digitCount; i < pointPosition; i++) destination[length++] = '0';
        }
        else
        {
            Append(destination, ref length, digits.Slice(0, pointPosition));
            destination[length++] = '.';
            Append(destination, ref length, digits.Slice(pointPosition));
        }
        return length;

        static void Append(Span<char> destination, ref int length, ReadOnlySpan<char> text)
        {
            text.CopyTo(destination.Slice(length));
            length += text.Length;
        }
    }

    /// <summary>
    /// Parses ASCII decimal text (<c>[+-]digits[.digits][e[+-]digits]</c>, either digit part may be empty but not
    /// both) to the nearest double, rounding half to even; overflow yields an infinity. The results equal those of
    /// <c>double.TryParse</c> on .NET Core 3.0 and later, but unlike the runtime this is exact on .NET Framework too.
    /// </summary>
    internal static bool TryParse(string text, out double value) => TryParse(text.AsSpan(), out value);

    /// <inheritdoc cref="TryParse(string, out double)"/>
    internal static bool TryParse(ReadOnlySpan<char> text, out double value)
    {
        value = 0d;
        var position = 0;
        var negative = false;
        if (position < text.Length && text[position] is '+' or '-')
        {
            negative = text[position] == '-';
            position++;
        }

        var integerStart = position;
        while (position < text.Length && IsAsciiDigit(text[position])) position++;
        var integerDigits = text.Slice(integerStart, position - integerStart);
        var fractionDigits = ReadOnlySpan<char>.Empty;
        if (position < text.Length && text[position] == '.')
        {
            var fractionStart = ++position;
            while (position < text.Length && IsAsciiDigit(text[position])) position++;
            fractionDigits = text.Slice(fractionStart, position - fractionStart);
        }
        var totalDigits = integerDigits.Length + fractionDigits.Length;
        if (totalDigits == 0) return false;

        long decimalExponent = -fractionDigits.Length;
        if (position < text.Length && text[position] is 'e' or 'E')
        {
            position++;
            var negativeExponent = false;
            if (position < text.Length && text[position] is '+' or '-')
            {
                negativeExponent = text[position] == '-';
                position++;
            }
            var exponentStart = position;
            var exponent = 0L;
            while (position < text.Length && IsAsciiDigit(text[position]))
            {
                // Saturate; any exponent this large already decides between zero and infinity.
                if (exponent < 1_000_000_000L) exponent = exponent * 10 + (text[position] - '0');
                position++;
            }
            if (position == exponentStart) return false;
            decimalExponent += negativeExponent ? -exponent : exponent;
        }
        if (position != text.Length) return false;

        // The significant digits are those from the first to the last non-zero one.
        var first = 0;
        while (first < totalDigits && DigitAt(integerDigits, fractionDigits, first) == '0') first++;
        var last = totalDigits - 1;
        while (last >= first && DigitAt(integerDigits, fractionDigits, last) == '0') last--;
        var digitCount = last - first + 1;
        decimalExponent += totalDigits - 1 - last;

        double magnitude;
        if (digitCount <= 0 || digitCount + decimalExponent < -324)
        {
            // Zero, or below 10^-324, less than half the smallest subnormal.
            magnitude = 0d;
        }
        else if (digitCount - 1 + decimalExponent > 309)
        {
            magnitude = double.PositiveInfinity;
        }
        else if (digitCount <= 15 && decimalExponent is >= -22 and <= 22)
        {
            // Both operands are exact doubles, so a single correctly rounded operation gives the result.
            var significand = 0L;
            for (var i = first; i <= last; i++)
                significand = significand * 10 + (DigitAt(integerDigits, fractionDigits, i) - '0');
            magnitude = decimalExponent < 0
                ? significand / ExactPowersOfTen[-decimalExponent]
                : significand * ExactPowersOfTen[decimalExponent];
        }
        else if (digitCount <= 19 && decimalExponent is >= -19 and <= 19)
        {
            // The significand and the power of ten fit into unsigned longs, so 128-bit integers round exactly.
            var significand = 0UL;
            for (var i = first; i <= last; i++)
                significand = significand * 10 + (ulong)(DigitAt(integerDigits, fractionDigits, i) - '0');
            magnitude = FromSmallDecimal(significand, (int)decimalExponent);
        }
        else
        {
            // No midpoint between two doubles has more than 767 significant digits. Replacing all digits after the
            // first 768 by a single 1 (the dropped tail ends in a non-zero digit) therefore keeps the result exact
            // and bounds the cost for arbitrarily long input.
            var truncated = digitCount > MaxExactDigits;
            if (truncated)
            {
                decimalExponent += digitCount - MaxExactDigits;
                digitCount = MaxExactDigits;
            }
            BigInteger digits;
            if (digitCount <= 19)
            {
                // Up to 19 digits fit into an unsigned long.
                var significand = 0UL;
                for (var i = first; i <= last; i++)
                    significand = significand * 10 + (ulong)(DigitAt(integerDigits, fractionDigits, i) - '0');
                digits = significand;
            }
            else
            {
                var significandText = new char[digitCount];
                for (var i = 0; i < digitCount; i++) significandText[i] = DigitAt(integerDigits, fractionDigits, first + i);
                if (truncated) significandText[digitCount - 1] = '1';
                digits = BigInteger.Parse(new string(significandText), NumberStyles.None, CultureInfo.InvariantCulture);
            }
            magnitude = decimalExponent < 0
                ? FromRatio(digits, PowerOfTen((int)-decimalExponent))
                : FromRatio(digits * PowerOfTen((int)decimalExponent), BigInteger.One);
        }
        value = negative ? -magnitude : magnitude;
        return true;
    }

    private static readonly ulong[] UInt64PowersOfTen =
    [
        1UL, 10UL, 100UL, 1000UL, 10000UL, 100000UL, 1000000UL, 10000000UL, 100000000UL, 1000000000UL,
        10000000000UL, 100000000000UL, 1000000000000UL, 10000000000000UL, 100000000000000UL, 1000000000000000UL,
        10000000000000000UL, 100000000000000000UL, 1000000000000000000UL, 10000000000000000000UL
    ];

    /// <summary>
    /// Rounds the positive <paramref name="significand"/> × 10^<paramref name="exponent"/>, with
    /// |<paramref name="exponent"/>| ≤ 19, to the nearest double, half to even, like <see cref="FromRatio"/> but with
    /// 128-bit integers: the product, or a quotient of at least 54 bits and its remainder, is exact.
    /// </summary>
    private static double FromSmallDecimal(ulong significand, int exponent)
    {
        unchecked
        {
            // The value is (high, low) × 2^-shift, plus a fraction below that if inexact.
            ulong high, low;
            int shift;
            bool inexact;
            if (exponent >= 0)
            {
                low = Multiply(significand, UInt64PowersOfTen[exponent], out high);
                shift = 0;
                inexact = false;
            }
            else
            {
                // Long division of significand × 2^shift. The remainder stays below the divisor, so it can take as
                // many further bits at once as the divisor leaves free; only 10^19 > 2^63 leaves none, and there a
                // doubled remainder that overflows is above the divisor.
                var divisor = UInt64PowersOfTen[-exponent];
                var divisorLength = BitLength(divisor);
                shift = Math.Max(0, 54 + divisorLength - BitLength(significand));
                var quotient = significand / divisor;
                var remainder = significand - quotient * divisor;
                for (var remaining = shift; remaining > 0;)
                {
                    var step = Math.Min(remaining, 63 - divisorLength);
                    if (step > 0)
                    {
                        remainder <<= step;
                        var digit = remainder / divisor;
                        quotient = (quotient << step) | digit;
                        remainder -= digit * divisor;
                        remaining -= step;
                    }
                    else
                    {
                        var overflow = remainder >> 63 != 0;
                        remainder <<= 1;
                        quotient <<= 1;
                        if (overflow || remainder >= divisor)
                        {
                            remainder -= divisor;
                            quotient |= 1;
                        }
                        remaining--;
                    }
                }
                high = 0;
                low = quotient;
                inexact = remainder != 0;
            }

            // Keep the top 53 bits and round by the next bit and any bits or fraction below it.
            var length = high != 0 ? 64 + BitLength(high) : BitLength(low);
            var extra = length - 53;
            ulong mantissa;
            var roundUp = false;
            if (extra <= 0)
            {
                mantissa = low << -extra;
            }
            else
            {
                mantissa = extra < 64 ? (low >> extra) | (high << (64 - extra)) : high >> (extra - 64);
                var roundBit = extra - 1 < 64 ? (low >> (extra - 1)) & 1 : (high >> (extra - 65)) & 1;
                var sticky = inexact || AnyBitBelow(high, low, extra - 1);
                roundUp = roundBit != 0 && (sticky || (mantissa & 1) != 0);
            }
            var binaryExponent = extra - shift;
            if (roundUp && ++mantissa == 1UL << 53)
            {
                mantissa >>= 1;
                binaryExponent++;
            }
            // From 10^-4 to below 2^128, every result is a normal double.
            return BitConverter.Int64BitsToDouble(
                ((long)(binaryExponent + 52 + 1023) << 52) | (long)(mantissa - (1UL << 52)));
        }
    }

    /// <summary>Returns the low 64 bits of <paramref name="a"/> × <paramref name="b"/> and the high ones in <paramref name="high"/>.</summary>
    private static ulong Multiply(ulong a, ulong b, out ulong high)
    {
        unchecked
        {
            ulong aLow = (uint)a, aHigh = a >> 32, bLow = (uint)b, bHigh = b >> 32;
            var lowLow = aLow * bLow;
            var lowHigh = aLow * bHigh;
            var highLow = aHigh * bLow;
            var middle = (lowLow >> 32) + (uint)lowHigh + (uint)highLow;
            high = aHigh * bHigh + (lowHigh >> 32) + (highLow >> 32) + (middle >> 32);
            return (middle << 32) | (uint)lowLow;
        }
    }

    /// <summary>Whether any of the lowest <paramref name="count"/> bits of (<paramref name="high"/>, <paramref name="low"/>) is set.</summary>
    private static bool AnyBitBelow(ulong high, ulong low, int count) =>
        count <= 0 ? false
        : count < 64 ? (low & ((1UL << count) - 1)) != 0
        : low != 0 || (count > 64 && (high & ((1UL << (count - 64)) - 1)) != 0);

    private static int BitLength(ulong value)
    {
        var bits = 0;
        for (; value > 0; value >>= 1) bits++;
        return bits;
    }

    private static readonly BigInteger[] SmallPowersOfTen = CreateSmallPowersOfTen();

    private static BigInteger[] CreateSmallPowersOfTen()
    {
        var powers = new BigInteger[64];
        powers[0] = BigInteger.One;
        for (var i = 1; i < powers.Length; i++) powers[i] = powers[i - 1] * 10;
        return powers;
    }

    private static BigInteger PowerOfTen(int exponent) =>
        exponent < SmallPowersOfTen.Length ? SmallPowersOfTen[exponent] : BigInteger.Pow(10, exponent);

    private static char DigitAt(ReadOnlySpan<char> integerDigits, ReadOnlySpan<char> fractionDigits, int index) =>
        index < integerDigits.Length ? integerDigits[index] : fractionDigits[index - integerDigits.Length];

    /// <summary>Rounds the positive rational <paramref name="numerator"/> / <paramref name="denominator"/> to the nearest double, half to even.</summary>
    private static double FromRatio(BigInteger numerator, BigInteger denominator)
    {
        // Find the binary exponent for which the quotient is a 53-bit mantissa (fewer bits only when subnormal).
        // The quotient lies in [2^(difference - 1), 2^(difference + 1)); one comparison decides which half.
        var difference = BitLength(numerator) - BitLength(denominator);
        var belowPower = difference >= 0 ? numerator < denominator << difference : numerator << -difference < denominator;
        var binaryExponent = Math.Max(difference - (belowPower ? 1 : 0) - 52, -1074);
        while (true)
        {
            var scaledNumerator = binaryExponent >= 0 ? numerator : numerator << -binaryExponent;
            var scaledDenominator = binaryExponent >= 0 ? denominator << binaryExponent : denominator;
            var quotient = BigInteger.DivRem(scaledNumerator, scaledDenominator, out var remainder);
            if (quotient >= TwoPow53)
            {
                binaryExponent++;
                continue;
            }
            if (quotient < TwoPow52 && binaryExponent > -1074)
            {
                binaryExponent--;
                continue;
            }

            var comparison = (remainder * 2).CompareTo(scaledDenominator);
            if (comparison > 0 || (comparison == 0 && !quotient.IsEven)) quotient++;
            if (quotient == TwoPow53)
            {
                quotient = TwoPow52;
                binaryExponent++;
            }
            if (binaryExponent > 971) return double.PositiveInfinity;

            var mantissa = (long)quotient;
            var bits = mantissa < (1L << 52)
                ? mantissa
                : ((long)(binaryExponent + 1075) << 52) | (mantissa - (1L << 52));
            return BitConverter.Int64BitsToDouble(bits);
        }
    }

    private static int BitLength(BigInteger value)
    {
        if (value <= ulong.MaxValue) return BitLength((ulong)value);
        var bytes = value.ToByteArray();
        var length = (bytes.Length - 1) * 8;
        for (int top = bytes[bytes.Length - 1]; top > 0; top >>= 1) length++;
        return length;
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
}
