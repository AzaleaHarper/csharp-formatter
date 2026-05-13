using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a field declaration. Handles both
/// <see cref="FieldDeclarationSyntax"/> (regular and <c>const</c> fields) and
/// <see cref="EventFieldDeclarationSyntax"/> (the <c>event EventHandler Foo;</c>
/// shape, NOT the property-like accessor form). Spec § 4.6 — modifier order is
/// preserved as authored in Plan 2; Plan 3 normalizes.
/// </summary>
/// <remarks>
/// Field declarations are leaves: the entire declaration body is rendered on a single
/// line via <see cref="SyntaxNodeExtensions.NormalizeWhitespace{TNode}"/> for canonical
/// spacing (e.g. spaces around <c>=</c>, spaces after commas in
/// <c>private int _x, _y, _z;</c>). The visitor emits NO leading or trailing newline;
/// <see cref="TypeVisitor"/> arranges separation between members and inserts the
/// blank-line-after-content rule from spec § 4.8.
/// </remarks>
internal static class FieldVisitor
{
    public static Doc Build(BaseFieldDeclarationSyntax field)
    {
        return new DocConcat(
            [
                CommentVisitor.BuildLeading(field),
                AttributeVisitor.Build(field.AttributeLists),
                new DocText(BodyText(field)),
                CommentVisitor.BuildTrailing(field),
            ]);
    }

    private static string BodyText(BaseFieldDeclarationSyntax field)
    {
        // Strip attribute lists from the rendered text — AttributeVisitor already
        // emitted them on their own lines. Stripping leading / trailing trivia keeps
        // the NormalizeWhitespace output as a single bare statement.
        var withoutAttributes = field.WithAttributeLists(default).WithoutTrivia();
        return withoutAttributes.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim();
    }
}
