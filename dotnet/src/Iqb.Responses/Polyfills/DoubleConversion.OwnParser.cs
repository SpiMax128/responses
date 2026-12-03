namespace Iqb.Responses;

internal static partial class DoubleConversion
{
    /// <summary>
    /// .NET Framework does not round numbers with more than 15 significant digits correctly, neither in
    /// <c>double.Parse</c> nor in System.Text.Json, so the netstandard2.0 build parses numbers itself.
    /// </summary>
    static partial void UseOwnParser(ref bool own) => own = true;
}
