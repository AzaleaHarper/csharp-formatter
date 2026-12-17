using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Helpers for <see cref="SeparatedSyntaxList{TNode}"/>.
/// </summary>
internal static class SeparatedListExtensions
{
    /// <summary>
    /// True when the list ends in a trailing comma: Roslyn exposes one fewer separator than
    /// items otherwise.
    /// </summary>
    public static bool HasTrailingComma<T>(
        this SeparatedSyntaxList<T> list)
        where T : SyntaxNode
        => list
            .GetSeparators()
            .Count()
        == list.Count;
}
