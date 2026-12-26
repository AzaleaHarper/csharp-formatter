using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

internal static class SeparatedListExtensions
{
    /// <summary>
    /// True when a comma follows the item at <paramref name="index"/>: always between two
    /// items, and after the last one only where the tree holds a trailing comma.
    /// </summary>
    public static bool HasCommaAfter<T>(
        this SeparatedSyntaxList<T> list,
        int index)
        where T : SyntaxNode
        => index < list.SeparatorCount;
}
