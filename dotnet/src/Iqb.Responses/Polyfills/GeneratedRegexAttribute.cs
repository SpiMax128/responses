namespace System.Text.RegularExpressions;

/// <summary>
/// Stands in for the attribute of the regular-expression source generator, which netstandard2.0 lacks. The
/// methods it marks are implemented in <c>ValueTransforms.GeneratedRegex.cs</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class GeneratedRegexAttribute(string pattern) : Attribute
{
    public string Pattern { get; } = pattern;
}
