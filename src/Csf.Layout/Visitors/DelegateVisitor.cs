using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a delegate declaration. A delegate is a one-line
/// declaration: <c>[modifiers] delegate ReturnType Name[&lt;T&gt;]([params]) [where ...];</c>
/// The parameter list chops per spec § 4.3 (chop_always); constraint clauses each
/// render on their own line indented one level below the header per § 4.6.
/// </summary>
/// <remarks>
/// Modifiers come in tree order (<see cref="Rewriters.ModifierOrderRewriter"/> has
/// already sorted them); the return type and type-parameter list render through
/// <see cref="TypeReferenceVisitor"/> and <see cref="TypeParameterVisitor"/>.
/// <see cref="Build"/> emits a
/// trailing hard line so consecutive top-level delegates stack one per line;
/// <see cref="BuildAsMember"/> omits it for use as a nested-type member.
/// Attribute lists render on their own lines via <see cref="AttributeVisitor"/>
/// per spec § 4.9.
/// </remarks>
internal static class DelegateVisitor
{
    public static Doc Build(
        DelegateDeclarationSyntax @delegate)
        => new DocConcat(
            [
                BuildAsMember(
                    @delegate),
                DocLine.Hard
            ]);

    public static Doc BuildAsMember(
        DelegateDeclarationSyntax @delegate)
        => new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        @delegate),
                AttributeVisitor
                    .Build(
                        @delegate.AttributeLists),
                new DocText(
                    HeaderText(
                        @delegate)),
                ParameterListVisitor
                    .Build(
                        @delegate.ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        @delegate.ConstraintClauses),
                new DocText(
                    ";"),
                CommentVisitor
                    .BuildTrailing(
                        @delegate),
            ]);

    private static string HeaderText(
        DelegateDeclarationSyntax @delegate)
    {
        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        var modifiers
            = @delegate.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        @delegate
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        var returnType
            = TypeReferenceVisitor
                .Render(
                    @delegate.ReturnType);

        var identifier
            = @delegate
                .Identifier
                .IdentifierText();

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    @delegate.TypeParameterList);

        return $"{modifiers}delegate {returnType} {identifier}{typeParameters}";
    }
}
