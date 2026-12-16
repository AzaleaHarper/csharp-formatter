using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method declaration. Spec § 4.3 (chop_always parameter list),
/// § 4.5 (Allman braces), § 4.6. The body — block, expression body or bare <c>;</c> —
/// renders through <see cref="MethodBodyDoc"/>.
/// </summary>
/// <remarks>
/// Modifiers come in tree order (<see cref="Rewriters.ModifierOrderRewriter"/> has
/// already sorted them); the type-parameter list and constraint clauses are preserved
/// as authored. Constraint clauses each render on their own line indented one level
/// below the method header.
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

    private static string HeaderText(
        MethodDeclarationSyntax method)
    {
        // Modifiers in tree order; ModifierOrderRewriter has already sorted them.
        var modifiers
            = method.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        method
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        // Return type + type parameter list go through the central renderers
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
                .IdentifierText();

        return $"{modifiers}{returnType} {explicitInterface}{identifier}{typeParameters}";
    }
}
