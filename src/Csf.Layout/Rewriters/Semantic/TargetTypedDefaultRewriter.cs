using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds <c>default(T)</c> into the target-typed <c>default</c> literal (spec § 12) inside a
/// variable or field declaration whose declared type is exactly <c>T</c>. The literal is a
/// C# 7.1 feature, so the rule is language-version gated in
/// <see cref="SemanticRewriterPipeline.Build"/>.
/// </summary>
/// <remarks>
/// The bare literal target-types to the declared type, so the fold needs type equality, not
/// assignability: <c>object o = default(int)</c> would become <c>null</c> instead of a boxed
/// <c>0</c>, and <c>int? x = default(int)</c> is rejected too rather than reasoning about
/// value equivalence. An unresolved or error type on either side keeps the explicit form,
/// because csf's per-file compilation can be incomplete and the round-trip check is
/// syntactic, so it would not catch a semantic mistake here.
/// </remarks>
public sealed class TargetTypedDefaultRewriter
    : TargetTypedInitializerFolder<DefaultExpressionSyntax>
{
    public TargetTypedDefaultRewriter(
        SemanticModel model)
        : base(
            model) { }

    protected override ExpressionSyntax FoldToTargetTyped(
        DefaultExpressionSyntax value)
        => LiteralExpression(
            SyntaxKind.DefaultLiteralExpression,
            Token(
                SyntaxKind.DefaultKeyword))
            .WithTriviaFrom(
                value);

    protected override bool MatchesDeclaredType(
        TypeSyntax declaredType,
        DefaultExpressionSyntax value)
    {
        var declaredTypeSymbol
            = Model
                .GetTypeInfo(
                    declaredType)
                .Type;

        var defaultType
            = Model
                .GetTypeInfo(
                    value)
                .Type;

        if (declaredTypeSymbol is null
            || defaultType is null)
        {
            return false;
        }

        if (declaredTypeSymbol.TypeKind is TypeKind.Error
            || defaultType.TypeKind is TypeKind.Error
            || declaredTypeSymbol.TypeKind is TypeKind.Dynamic
            || defaultType.TypeKind is TypeKind.Dynamic)
        {
            return false;
        }

        return SymbolEqualityComparer
            .Default
            .Equals(
                declaredTypeSymbol,
                defaultType);
    }
}
