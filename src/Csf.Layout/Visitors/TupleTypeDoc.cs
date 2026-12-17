using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a tuple type as a generic argument list is laid out
/// (<see cref="TypeArgumentListDoc"/>): on one line while it fits, otherwise one element per
/// line one level in with <c>)</c> on the last. Each element's type is built in turn, so a
/// list nested in it chops only if its line still does not fit.
/// </summary>
internal static class TupleTypeDoc
{
    /// <summary>The tuple type as a group. Call only when <see cref="CanChop"/> holds.</summary>
    public static Doc Build(
        TupleTypeSyntax tuple)
    {
        var elementDocs
            = tuple
                .Elements
                .Select(
                    ElementDoc)
                .ToList();

        return ArgumentListVisitor
            .ChoppedOrFlat(
                elementDocs,
                ArgumentListVisitor.RoundBrackets,
                TypeReferenceVisitor
                    .Render(
                        tuple));
    }

    // `Identifier.Text` so `@class` keeps its `@`.
    private static Doc ElementDoc(
        TupleElementSyntax element)
        => element
            .Identifier
            .IsKind(
                SyntaxKind.None)
            ? TypeReferenceVisitor
                .Build(
                    element
                        .Type)
            : new DocConcat(
                [
                    TypeReferenceVisitor
                        .Build(
                            element
                                .Type),
                    new DocText(
                        $" {element.Identifier.Text}"),
                ]);

    /// <summary>
    /// True when <paramref name="tuple"/> may be rebuilt from its elements: nothing but
    /// whitespace between its tokens (a comment would have no place in a rebuilt list), and
    /// not in an interpolation hole. Any other tuple type stays the one-line text it was.
    /// </summary>
    public static bool CanChop(
        TupleTypeSyntax tuple)
        => CanRebuild
            .FromParts(
                tuple);
}
