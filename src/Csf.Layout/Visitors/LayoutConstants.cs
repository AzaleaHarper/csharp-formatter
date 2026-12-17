using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Doc factories shared by several visitors.
/// </summary>
internal static class LayoutConstants
{
    /// <summary>The shared blank-line Doc (spec § 8).</summary>
    public static Doc BlankLine()
        => DocBlankLine.Instance;
}
