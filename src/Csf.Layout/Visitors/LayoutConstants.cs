using Csf.Domain;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared constants and small Doc factories used by multiple visitors. Today this is
/// the blank-line factory used by <see cref="TypeVisitor"/> (inter-member blank per
/// spec § 4.8) and <see cref="BlockVisitor"/> (around control-transfer per spec
/// § 4.8). Plan 2 / Task 23 introduced <see cref="DocBlankLine"/> as a first-class
/// IR primitive — this factory just returns the shared singleton.
/// </summary>
internal static class LayoutConstants
{
    /// <summary>A blank line — emitted as a newline at clamped-zero indent.</summary>
    public static Doc BlankLine()
        => DocBlankLine.Instance;
}
