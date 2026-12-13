using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// A tuple type in a type, <c>(A First, B Second)</c>, fits-or-chop as a generic argument list
/// does (<see cref="TypeArgumentListDoc"/>; her ruling 2026-12-13): on one line while that
/// fits, otherwise one element per line one level in, the closing <c>)</c> on the last one's
/// line. A tuple type has two elements or more, the lists that chop. Each element's type is
/// built in turn, so a list nested in it chops only if its line still does not fit; a
/// declaration's name then goes one level deeper than the elements
/// (<see cref="DeclarationHeadDoc"/>).
/// <code>
///     private readonly (
///         ShipmentEventType EventType,
///         NotificationKind Notification)[]
///             notificationMappings;
/// </code>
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

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: ArgumentListVisitor
                    .BuildChopped(
                        argumentDocs: elementDocs,
                        brackets: (
                            "(",
                            ")"),
                        closeLeading: DocEmpty.Instance,
                        linePrefix: "",
                        openParenTrailing: DocEmpty.Instance,
                        separatorComments: elementDocs
                            .Select(_ => (Doc)DocEmpty.Instance)
                            .ToList()),
                WhenFlat: new DocText(
                    TypeReferenceVisitor
                        .Render(
                            tuple))));
    }

    // An element: its type, built so a list in it may chop, then its name when it has one, as
    // written (`@class` keeps its `@`).
    private static Doc ElementDoc(
        TupleElementSyntax element)
        => element
            .Identifier
            .IsKind(
                SyntaxKind.None)
            ? TypeReferenceVisitor
                .Build(
                    element.Type)
            : new DocConcat(
                [
                    TypeReferenceVisitor
                        .Build(
                            element.Type),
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
        => !SemanticContext.InFlatInterpolationHole
            && CommentVisitor
                .HasNothingButWhitespaceInside(
                    tuple);
}
