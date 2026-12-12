using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an event declaration with explicit <c>add</c>/<c>remove</c>
/// accessors (<see cref="EventDeclarationSyntax"/>). Spec § 4.5 / § 4.10: header on
/// its own line, Allman accessor block. The simpler event-field shape
/// (<see cref="EventFieldDeclarationSyntax"/>, <c>public event EventHandler X;</c>)
/// is rendered by <see cref="FieldVisitor"/>.
/// </summary>
/// <remarks>
/// Reuses <see cref="AccessorListVisitor"/>: the accessor list is keyword-agnostic and
/// works identically for property <c>get</c>/<c>set</c>/<c>init</c> and event
/// <c>add</c>/<c>remove</c>. Non-empty accessor block bodies throw
/// <see cref="NotImplementedException"/> until Task 11 (Phase C / <c>BlockVisitor</c>).
/// </remarks>
internal static class EventVisitor
{
    public static Doc Build(
        EventDeclarationSyntax eventDecl)
    {
        // Events with explicit accessors must have a non-null accessor list — Roslyn
        // would otherwise classify the declaration as an EventFieldDeclaration.
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        eventDecl),
                AttributeVisitor
                    .Build(
                        eventDecl.AttributeLists),
                new DocText(
                    HeaderText(
                        eventDecl)),
                AccessorListVisitor
                    .Build(
                        eventDecl
                            .AccessorList!),
                CommentVisitor
                    .BuildTrailing(
                        eventDecl),
            ]);
    }

    private static string HeaderText(
        EventDeclarationSyntax eventDecl)
    {
        // Modifiers preserved in author order; Plan 3 normalizes.
        var modifiers
            = eventDecl.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        eventDecl
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var type
            = TypeReferenceVisitor
                .Render(
                    eventDecl.Type);

        // An explicitly-implemented interface event qualifies the name with the
        // interface: `event Action ISink.Done`. Dropping it silently changes the
        // member from an interface implementation to an ordinary event.
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    eventDecl.ExplicitInterfaceSpecifier);

        var identifier
            = eventDecl
                .Identifier
                .ValueText;

        return $"{modifiers}event {type} {explicitInterface}{identifier}";
    }
}
