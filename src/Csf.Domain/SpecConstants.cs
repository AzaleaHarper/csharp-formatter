namespace Csf.Domain;

/// <summary>
/// The numeric constants from the design spec (§ 4.2). Hard-coded — there is no config.
/// </summary>
public static class SpecConstants
{
    /// <summary>Indent width for .cs and .csx files (in spaces). Spec § 4.2.</summary>
    public const int IndentWidthCSharp
        = 4;

    /// <summary>Indent width for .cshtml and .razor files (in spaces). Spec § 4.2.</summary>
    public const int IndentWidthRazor
        = 2;

    /// <summary>Maximum line width in columns. Spec § 4.2.</summary>
    public const int MaxLineLength
        = 80;
}
