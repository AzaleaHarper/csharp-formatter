namespace Csf.Domain;

/// <summary>
/// The numeric constants from the formatting spec (§ 2).
/// </summary>
public static class SpecConstants
{
    /// <summary>Indent width for .cs and .csx files (in spaces); no <c>.editorconfig</c> key changes it. Spec § 2.</summary>
    public const int IndentWidthCSharp
        = 4;

    /// <summary>Indent width for .cshtml and .razor files (in spaces); Razor formatting is not implemented (spec § 13).</summary>
    public const int IndentWidthRazor
        = 2;

    /// <summary>Maximum line width in columns. Spec § 2.</summary>
    public const int MaxLineLength
        = 80;
}
