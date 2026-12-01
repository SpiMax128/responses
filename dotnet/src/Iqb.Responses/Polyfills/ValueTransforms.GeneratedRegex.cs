using System.Reflection;
using System.Text.RegularExpressions;

namespace Iqb.Responses;

/// <summary>
/// Implements the <see cref="GeneratedRegexAttribute"/> methods of <see cref="ValueTransforms"/> for netstandard2.0,
/// where the regular-expression source generator does not run, with the patterns of their attributes.
/// </summary>
internal static partial class ValueTransforms
{
    private static readonly Regex WhiteSpacePattern = FromAttribute(nameof(WhiteSpaceRegex));
    private static readonly Regex StrictNumberPattern = FromAttribute(nameof(StrictNumberRegex));
    private static readonly Regex ParseFloatPattern = FromAttribute(nameof(ParseFloatRegex));

    private static partial Regex WhiteSpaceRegex() => WhiteSpacePattern;

    private static partial Regex StrictNumberRegex() => StrictNumberPattern;

    private static partial Regex ParseFloatRegex() => ParseFloatPattern;

    private static Regex FromAttribute(string methodName)
    {
        var method = typeof(ValueTransforms).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!;
        return new Regex(method.GetCustomAttribute<GeneratedRegexAttribute>()!.Pattern, RegexOptions.Compiled);
    }
}
