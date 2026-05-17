using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared helpers for working with Roslyn's <see cref="SeparatedSyntaxList{TNode}"/>.
/// Roslyn exposes one fewer separator than items when the input has no trailing
/// comma; equal counts mean the author wrote a trailing <c>,</c>. Consolidating
/// this across visitors avoids drift in the (minor but easy to typo) predicate
/// logic.
/// </summary>
internal static class SeparatedListExtensions
{
    public static bool HasTrailingComma<T>(
        this SeparatedSyntaxList<T> list)
        where T : SyntaxNode
        => list.GetSeparators().Count() == list.Count;
}
