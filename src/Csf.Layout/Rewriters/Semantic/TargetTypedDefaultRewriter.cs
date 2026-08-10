using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Folds an explicit <c>default(T)</c> (<see cref="DefaultExpressionSyntax"/>) into the
/// bare target-typed <c>default</c> literal (<see cref="LiteralExpressionSyntax"/> of
/// <see cref="SyntaxKind.DefaultLiteralExpression"/>) — <c>int x = default(int)</c> →
/// <c>int x = default</c> — but ONLY inside a variable / field declaration whose
/// explicitly-declared type is exactly <c>T</c>. The declared type already states the
/// type; spelling it again inside <c>default(T)</c> is noise. The bare <c>default</c>
/// literal is a C# 7.1 feature, so this rewriter is gated in
/// <see cref="SemanticRewriterPipeline.Build"/>.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS CRUX — type EQUALITY, not assignability. The bare <c>default</c> literal
/// target-types to the <em>declared</em> type, so the fold is sound only when the type
/// inside <c>default(T)</c> EXACTLY equals the declared type. <c>int x = default(int)</c>
/// is safe, but the following must be KEPT:
/// <list type="bullet">
///   <item><c>object o = default(int)</c> — declared <c>object</c> ≠ <c>int</c>; the bare
///     <c>default</c> would be <c>null</c>, not boxed <c>0</c>.</item>
///   <item><c>int? x = default(int)</c> — declared <c>int?</c> ≠ <c>int</c>; the values
///     coincide here, but the symbols differ, so the equality guard rejects it and we do
///     not reason about value equivalence at all.</item>
/// </list>
/// Equality is proven through the <see cref="SemanticModel"/> via
/// <see cref="SymbolEqualityComparer.Default"/> (both type symbols non-null and neither an
/// error type); any mismatch, unresolved type, or <c>dynamic</c> KEEPS the explicit form.
/// This is POSITIVE proof only — csf's per-file compilation can be incomplete, so absence
/// of evidence is never treated as proof, and <see cref="Csf.Cli.RoundTripCheck"/> is
/// syntactic and would NOT catch a semantic mistake here; the type-equality guard is the
/// safety net.
/// </para>
/// <para>
/// SCOPE: a <see cref="VariableDeclarationSyntax"/> — locals AND fields — with an
/// EXPLICIT declared type. A <c>var</c> declaration is skipped entirely: <c>var</c> is not
/// a type to compare against, and <c>var x = default</c> is in any case illegal (CS8716,
/// the bare <c>default</c> has no type to infer). Argument (<c>M(default(T))</c>), return
/// (<c>return default(T)</c>), and assignment (<c>x = default(T)</c>) contexts are out of
/// scope: each would need its own target-type proof (parameter / return / left-hand-side
/// type), which this v1 deliberately does not attempt. Each declarator of an explicit
/// multi-variable declaration is checked independently against the shared declared type.
/// </para>
/// </remarks>
public sealed class TargetTypedDefaultRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public TargetTypedDefaultRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    // The bare `default` literal, carrying over the original `default(T)` expression's
    // trivia so surrounding spacing and comments survive. The Doc renderer re-derives
    // internal layout regardless.
    private static LiteralExpressionSyntax BuildDefaultLiteral(
        DefaultExpressionSyntax defaultExpression)
        => LiteralExpression(
            SyntaxKind.DefaultLiteralExpression,
            Token(
                SyntaxKind.DefaultKeyword))
            .WithTriviaFrom(
                defaultExpression);

    // The fold is sound only when the type inside `default(T)` EXACTLY equals the declared
    // type — see the type-equality crux in the class remarks. Both types are resolved
    // through the SemanticModel; an unresolved (null) or error type on either side KEEPS
    // the explicit form (positive proof only).
    private bool DefaultTypeEqualsDeclaredType(
        TypeSyntax declaredType,
        DefaultExpressionSyntax defaultExpression)
    {
        var declaredTypeSymbol
            = _model
                .GetTypeInfo(
                    declaredType)
                .Type;

        var defaultType
            = _model
                .GetTypeInfo(
                    defaultExpression)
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

    private VariableDeclaratorSyntax FoldDeclarator(
        TypeSyntax declaredType,
        VariableDeclaratorSyntax originalDeclarator,
        VariableDeclaratorSyntax visitedDeclarator)
    {
        if (originalDeclarator
                .Initializer is not
            {
                Value: DefaultExpressionSyntax defaultExpression
            })
        {
            return visitedDeclarator;
        }

        if (!DefaultTypeEqualsDeclaredType(
            declaredType,
            defaultExpression))
        {
            return visitedDeclarator;
        }

        return visitedDeclarator
            .WithInitializer(
                visitedDeclarator
                    .Initializer!
                    .WithValue(
                        BuildDefaultLiteral(
                            defaultExpression)));
    }

    public override SyntaxNode? VisitVariableDeclaration(
        VariableDeclarationSyntax node)
    {
        var variableDeclarationSyntax
            = (VariableDeclarationSyntax)base
                .VisitVariableDeclaration(
                    node)!;

        // `var x = default(T)` is left alone: `var` is not a type to prove equality
        // against, and `var x = default` would not even compile (CS8716).
        if (node.Type.IsVar)
        {
            return variableDeclarationSyntax;
        }

        // Each declarator is checked independently against the shared declared type: only
        // the initializers whose `default(T)` matches the type are folded. The original
        // `node` is read for type queries (the visited copy is detached from the
        // SemanticModel); the folded value is spliced into the visited declarator so any
        // inner rewrites survive.
        var variableDeclaratorSyntaxes
            = variableDeclarationSyntax
                .Variables
                .Select(
                    (visitedDeclarator, index) =>
                        FoldDeclarator(
                            node
                                .Type,
                            node
                                .Variables[index],
                            visitedDeclarator));

        return variableDeclarationSyntax
            .WithVariables(
                SeparatedList(
                    variableDeclaratorSyntaxes,
                    variableDeclarationSyntax
                        .Variables
                        .GetSeparators()));
    }
}
