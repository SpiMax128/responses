// Grisu3 is a C# port of the shortest mode of double-conversion/fast-dtoa.cc, cached-powers.cc and diy-fp.h
// from https://github.com/google/double-conversion, which carry this notice with the copyright years 2012,
// 2006-2008 and 2010 respectively:
//
// Copyright 2012 the V8 project authors. All rights reserved.
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions are
// met:
//
//     * Redistributions of source code must retain the above copyright
//       notice, this list of conditions and the following disclaimer.
//     * Redistributions in binary form must reproduce the above
//       copyright notice, this list of conditions and the following
//       disclaimer in the documentation and/or other materials provided
//       with the distribution.
//     * Neither the name of Google Inc. nor the names of its
//       contributors may be used to endorse or promote products derived
//       from this software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
// A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
// OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
// SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
// LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
// DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
// THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
// (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
// OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
//
// The table of cached powers is computed at startup instead of being copied; it equals the one in cached-powers.cc.

using System.Numerics;

namespace Iqb.Responses;

/// <summary>
/// The Grisu3 algorithm by Florian Loitsch ("Printing Floating-Point Numbers Quickly and Accurately with Integers",
/// PLDI 2010), ported from the shortest mode of the double-conversion library that V8 uses for Number::toString.
/// It finds the shortest, closest decimal with 64-bit integer arithmetic and reports failure for the rare values
/// where that precision cannot prove the result, so callers fall back to exact arithmetic.
/// </summary>
internal static class Grisu3
{
    private const int MinimalTargetExponent = -60;
    private const int CachedPowersOffset = 348;
    private const int DecimalExponentDistance = 8;

    private static readonly uint[] SmallPowersOfTen =
        [0, 1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000];

    // 10^k for k = -348, -340, ..., 340, each as a 64-bit significand (rounded to nearest) and binary exponent.
    private static readonly (ulong Significand, int BinaryExponent, int DecimalExponent)[] CachedPowers =
        CreateCachedPowers();

    /// <summary>
    /// Tries to find the shortest decimal that reads back as the positive double or float
    /// <paramref name="mantissa"/> × 2^<paramref name="exponent"/>, as <see cref="DoubleConversion.ShortestDigits(double)"/>
    /// describes it, writing at most <see cref="DoubleConversion.MaxShortestDigits"/> digits. The rounding interval
    /// follows from the mantissa and exponent, so this serves both precisions.
    /// </summary>
    internal static bool TryShortest(
        ulong mantissa, int exponent, bool asymmetric, Span<char> digits, out int length, out int pointPosition)
    {
        var w = Normalize(mantissa, exponent);

        // The boundaries of the rounding interval, normalized to the exponent of the upper one.
        var plus = Normalize((mantissa << 1) + 1, exponent - 1);
        var minus = asymmetric
            ? new DiyFp((mantissa << 2) - 1, exponent - 2)
            : new DiyFp((mantissa << 1) - 1, exponent - 1);
        minus = new DiyFp(minus.F << (minus.E - plus.E), plus.E);

        // Scale by a cached power of ten so that the products' exponents lie in [-60, -32].
        var (tenMk, mk) = CachedPowerForMinimalBinaryExponent(MinimalTargetExponent - (w.E + 64));

        if (!DigitGen(Multiply(minus, tenMk), Multiply(w, tenMk), Multiply(plus, tenMk), digits, out length, out var kappa))
        {
            pointPosition = 0;
            return false;
        }
        pointPosition = length - mk + kappa;
        return true;
    }

    /// <summary>
    /// Generates the digits of a number in the interval (<paramref name="low"/>, <paramref name="high"/>), as few as
    /// possible and as close to <paramref name="w"/> as possible. All three share one exponent in [-60, -32].
    /// </summary>
    private static bool DigitGen(DiyFp low, DiyFp w, DiyFp high, Span<char> buffer, out int length, out int kappa)
    {
        // low, w and high are imprecise by at most one unit; widen the interval so that it surely contains the
        // exact one, and verify in RoundWeed that the result also lies in the exact interval.
        ulong unit = 1;
        var tooLow = new DiyFp(low.F - unit, low.E);
        var tooHigh = new DiyFp(high.F + unit, high.E);
        var unsafeInterval = tooHigh.F - tooLow.F;
        var oneShift = -w.E;
        var oneF = 1UL << oneShift;
        var integrals = (uint)(tooHigh.F >> oneShift);
        var fractionals = tooHigh.F & (oneF - 1);
        var (divisor, divisorExponentPlusOne) = BiggestPowerTen(integrals, 64 - oneShift);
        kappa = divisorExponentPlusOne;
        length = 0;

        while (kappa > 0)
        {
            var digit = integrals / divisor;
            buffer[length++] = (char)('0' + digit);
            integrals %= divisor;
            kappa--;
            var rest = ((ulong)integrals << oneShift) + fractionals;
            if (rest < unsafeInterval)
            {
                return RoundWeed(buffer, length, tooHigh.F - w.F, unsafeInterval, rest, (ulong)divisor << oneShift, unit);
            }
            divisor /= 10;
        }

        while (true)
        {
            fractionals *= 10;
            unit *= 10;
            unsafeInterval *= 10;
            var digit = (int)(fractionals >> oneShift);
            buffer[length++] = (char)('0' + digit);
            fractionals &= oneF - 1;
            kappa--;
            if (fractionals < unsafeInterval)
            {
                return RoundWeed(buffer, length, (tooHigh.F - w.F) * unit, unsafeInterval, fractionals, oneF, unit);
            }
        }
    }

    /// <summary>
    /// Moves the last digit towards w while that brings the number closer to it, and reports whether the result is
    /// provably the closest shortest decimal inside the exact rounding interval.
    /// </summary>
    private static bool RoundWeed(
        Span<char> buffer, int length, ulong distanceTooHighW, ulong unsafeInterval, ulong rest, ulong tenKappa, ulong unit)
    {
        var smallDistance = distanceTooHighW - unit;
        var bigDistance = distanceTooHighW + unit;
        while (rest < smallDistance &&
               unsafeInterval - rest >= tenKappa &&
               (rest + tenKappa < smallDistance || smallDistance - rest >= rest + tenKappa - smallDistance))
        {
            buffer[length - 1]--;
            rest += tenKappa;
        }

        if (rest < bigDistance &&
            unsafeInterval - rest >= tenKappa &&
            (rest + tenKappa < bigDistance || bigDistance - rest > rest + tenKappa - bigDistance))
        {
            return false;
        }

        return 2 * unit <= rest && rest <= unsafeInterval - 4 * unit;
    }

    /// <summary>Returns the largest power of ten not above <paramref name="number"/> and its exponent plus one.</summary>
    private static (uint Power, int ExponentPlusOne) BiggestPowerTen(uint number, int numberBits)
    {
        // 1233 / 4096 approximates log10(2).
        var guess = ((numberBits + 1) * 1233 >> 12) + 1;
        if (number < SmallPowersOfTen[guess]) guess--;
        return (SmallPowersOfTen[guess], guess);
    }

    /// <summary>
    /// Returns the smallest cached power of ten whose binary exponent is at least <paramref name="minExponent"/>;
    /// the table's spacing keeps it within 28 above, as the target range [-60, -32] requires.
    /// </summary>
    private static (DiyFp Power, int DecimalExponent) CachedPowerForMinimalBinaryExponent(int minExponent)
    {
        const double d1Log2Of10 = 0.30102999566398114; // 1 / log2(10)
        var k = (int)Math.Ceiling((minExponent + 63) * d1Log2Of10);
        var index = (CachedPowersOffset + k - 1) / DecimalExponentDistance + 1;
        var cached = CachedPowers[index];
        return (new DiyFp(cached.Significand, cached.BinaryExponent), cached.DecimalExponent);
    }

    private static (ulong, int, int)[] CreateCachedPowers()
    {
        var result = new (ulong, int, int)[87];
        for (var i = 0; i < result.Length; i++)
        {
            var decimalExponent = -CachedPowersOffset + i * DecimalExponentDistance;
            BigInteger numerator, denominator;
            if (decimalExponent >= 0)
            {
                numerator = BigInteger.Pow(10, decimalExponent);
                denominator = BigInteger.One;
            }
            else
            {
                numerator = BigInteger.One;
                denominator = BigInteger.Pow(10, -decimalExponent);
            }

            // Find the binary exponent e with 2^63 <= 10^k / 2^e < 2^64, then round the quotient to nearest.
            var binaryExponent = (int)Math.Floor(decimalExponent * 3.321928094887362) - 63;
            while (true)
            {
                var scaledNumerator = binaryExponent >= 0 ? numerator : numerator << -binaryExponent;
                var scaledDenominator = binaryExponent >= 0 ? denominator << binaryExponent : denominator;
                var quotient = BigInteger.DivRem(scaledNumerator, scaledDenominator, out var remainder);
                if (quotient >= BigInteger.One << 64)
                {
                    binaryExponent++;
                    continue;
                }
                if (quotient < BigInteger.One << 63)
                {
                    binaryExponent--;
                    continue;
                }
                if (remainder * 2 >= scaledDenominator) quotient++;
                if (quotient == BigInteger.One << 64)
                {
                    quotient >>= 1;
                    binaryExponent++;
                }
                result[i] = ((ulong)quotient, binaryExponent, decimalExponent);
                break;
            }
        }
        return result;
    }

    private static DiyFp Normalize(ulong f, int e)
    {
        while ((f & 0xFFC0000000000000UL) == 0)
        {
            f <<= 10;
            e -= 10;
        }
        while ((f & 0x8000000000000000UL) == 0)
        {
            f <<= 1;
            e--;
        }
        return new DiyFp(f, e);
    }

    /// <summary>Returns the upper 64 bits of the 128-bit product, rounded; the result is off by at most half a unit.</summary>
    private static DiyFp Multiply(DiyFp x, DiyFp y)
    {
        const ulong mask32 = 0xFFFFFFFFUL;
        var a = x.F >> 32;
        var b = x.F & mask32;
        var c = y.F >> 32;
        var d = y.F & mask32;
        var ac = a * c;
        var bc = b * c;
        var ad = a * d;
        var bd = b * d;
        var tmp = (bd >> 32) + (ad & mask32) + (bc & mask32) + (1UL << 31);
        return new DiyFp(ac + (ad >> 32) + (bc >> 32) + (tmp >> 32), x.E + y.E + 64);
    }

    /// <summary>The "do-it-yourself floating point" number <c>F × 2^E</c>.</summary>
    private readonly struct DiyFp(ulong f, int e)
    {
        public ulong F { get; } = f;
        public int E { get; } = e;
    }
}
