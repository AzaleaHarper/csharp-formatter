using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a file's using directives. Plan 1: emit each using verbatim,
/// one per line, in author's order. Plan 3 will introduce the 4-block sort
/// (System / others / using-static / aliases).
/// </summary>
internal static class UsingsVisitor
{
    public static Doc Build(IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        if (usings.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var items = new List<Doc>(usings.Count * 2);
        foreach (var usingDirective in usings)
        {
            items.Add(new DocText(usingDirective.NormalizeWhitespace().ToFullString().TrimEnd()));
            items.Add(new DocLine(LineMode.Hard));
        }
        return new DocConcat(items);
    }
}
