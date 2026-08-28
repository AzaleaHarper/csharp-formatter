using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method declaration. Spec § 4.3 (chop_always parameter list),
/// § 4.5 (Allman braces), § 4.6 (block-bodied only — expression bodies <c>=&gt; expr;</c>
/// are rewritten to <c>{ return expr; }</c> by Plan 3, so this visitor refuses them).
/// Bodies with statements are out of scope until Phase C / Task 11 lands
/// <c>BlockVisitor</c>; this visitor throws for that case.
/// </summary>
/// <remarks>
/// Modifier order, type-parameter list, and constraint clauses are preserved as
/// authored (no rewriting). Plan 3 normalizes modifier order (Task 20). Constraint
/// clauses each render on their own line indented one level below the method header.
/// The visitor does NOT emit a trailing newline; the enclosing <see cref="TypeVisitor"/>
/// arranges separation between members.
/// </remarks>
internal static class MethodVisitor
{
    public static Doc Build(
        MethodDeclarationSyntax method)
    {
        return new DocConcat(
            [
                CommentVisitor
                    .BuildLeading(
                        method),
                AttributeVisitor
                    .Build(
                        method.AttributeLists),
                BuildBetweenAttributesAndKeyword(
                    method),
                new DocText(
                    HeaderText(
                        method)),
                ParameterListVisitor
                    .Build(
                        method.ParameterList),
                ConstraintClauseVisitor
                    .Build(
                        method.ConstraintClauses),
                MethodBodyDoc
                    .Build(
                        method),
                CommentVisitor
                    .BuildTrailing(
                        method),
            ]);
    }

    // A comment or directive stranded between a method's attribute lists and its
    // first modifier / return-type token is parked in the leading trivia of THAT
    // token — never in the method's own leading trivia (which begins at the first
    // attribute's `[`). Route it here so the comment survives round-trip.
    private static Doc BuildBetweenAttributesAndKeyword(
        MethodDeclarationSyntax method)
    {
        if (method.AttributeLists.Count == 0)
        {
            return DocEmpty.Instance;
        }

        return CommentVisitor
            .BuildLeading(
                FirstModifierOrReturnTypeToken(
                    method));
    }

    private static SyntaxToken FirstModifierOrReturnTypeToken(
        MethodDeclarationSyntax method)
        => method.Modifiers.Count > 0
            ? method
                .Modifiers[0]
            : method
                .ReturnType
                .GetFirstToken();

    private static string HeaderText(
        MethodDeclarationSyntax method)
    {
        // Modifiers: preserved in author order (Plan 3 normalizes).
        var modifiers
            = method.Modifiers.Count == 0
                ? ""
                : string.Join(" ", method.Modifiers.Select(m => m.ValueText)) + """ """;

        // Return type + type parameter list go through the central renderers (Task 20)
        // so canonicalization (e.g. `int[,]` not `int[, ]`) stays consistent across visitors.
        var returnType
            = TypeReferenceVisitor
                .Render(
                    method.ReturnType);

        var typeParameters
            = TypeParameterVisitor
                .Render(
                    method.TypeParameterList);

        // An explicitly-implemented interface member qualifies the name with the
        // interface: `void IDisposable.Dispose()`. Dropping it silently changes the
        // member from an interface implementation to an ordinary method.
        var explicitInterface
            = ExplicitInterfaceVisitor
                .Render(
                    method.ExplicitInterfaceSpecifier);

        var identifier
            = method
                .Identifier
                .ValueText;

        return $"{modifiers}{returnType} {explicitInterface}{identifier}{typeParameters}";
    }
}
