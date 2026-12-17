using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an event with explicit <c>add</c>/<c>remove</c> accessors,
/// Allman-braced (spec § 5). An event field (<c>public event EventHandler X;</c>) is
/// rendered by <see cref="FieldVisitor"/>.
/// </summary>
internal static class EventVisitor
{
    public static Doc Build(
        EventDeclarationSyntax eventDecl)
    {
        // Roslyn parses an event without an accessor list as an EventFieldDeclaration,
        // so AccessorList is never null here.
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        eventDecl),
                AttributeVisitor
                    .Build(
                        eventDecl
                            .AttributeLists),
                HeadDoc(
                    eventDecl),
                AccessorListVisitor
                    .Build(
                        eventDecl
                            .AccessorList!),
                CommentVisitor
                    .BuildTrailing(
                        eventDecl),
            ]);
    }

    private static Doc HeadDoc(
        EventDeclarationSyntax eventDecl)
    {
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    eventDecl
                        .ExplicitInterfaceSpecifier);

        var identifier
            = eventDecl
                .Identifier
                .IdentifierText();

        return DeclarationHeadDoc
            .Build(
                afterName: DocEmpty.Instance,
                name: $"{explicitInterface}{identifier}",
                prefix: $"{DeclarationHeadDoc
                    .ModifiersText(
                        eventDecl
                            .Modifiers)}event ",
                type: eventDecl
                    .Type);
    }
}
