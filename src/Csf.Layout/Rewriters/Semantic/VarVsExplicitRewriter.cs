using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites a local-variable declaration between an explicit type and <c>var</c>
/// (spec § 4.12). The rule: use <c>var</c> whenever Roslyn's inferred type
/// <em>equals</em> the declared type; keep the explicit type when it intentionally
/// widens to an interface, <c>object</c> or <c>dynamic</c> relative to the
/// initializer's concrete type.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: converting <em>to</em> <c>var</c> is only sound when the
/// initializer's type is inferable. The rewriter leaves a declaration unchanged
/// whenever:
/// </para>
/// <list type="bullet">
///   <item>there is no initializer (<c>int x;</c> — nothing to infer from);</item>
///   <item>
///     the statement declares multiple variables (<c>int a = 1, b = 2;</c> — a
///     single <c>var</c> would have to cover both);
///   </item>
///   <item>
///     the initializer's type cannot be resolved, is an error type, or is a type
///     with no explicit spelling (an anonymous type — for which <c>var</c> must
///     stay — never has an explicit-type form to widen to);
///   </item>
///   <item>
///     the initializer is a <c>null</c> literal, a default/target-typed
///     <c>new()</c>, a lambda or method group — Roslyn assigns these no standalone
///     type, so <c>var</c> would not compile.
///   </item>
///   <item>
///     the declaration is a <c>const</c> local — <c>const var</c> is invalid C#
///     (CS0822: implicitly-typed locals cannot be constant), so its explicit type
///     is always kept.
///   </item>
/// </list>
/// <para>
/// The rewriter only touches a <see cref="LocalDeclarationStatementSyntax"/>'s
/// declaration. <c>foreach</c>, <c>using</c>-resource, fixed-statement and pattern
/// declarations are out of scope — their <see cref="VariableDeclarationSyntax"/>
/// has no parent local-declaration statement, so it is skipped.
/// </para>
/// <para>
/// PIPELINE-INTERACTION GUARD: a local declared directly inside a
/// <see cref="SwitchSectionSyntax"/> is left explicit. The later
/// <c>CaseBodyBraceRewriter</c> brace-and-hoist pass can only hoist a shared
/// cross-section local when it has an <em>explicit</em> type — a <c>var</c>
/// declaration cannot be split from its initializer. Converting such a local to
/// <c>var</c> here would block that hoist and force the whole switch to stay
/// unbraced, so switch-section declarations are not rewritten.
/// </para>
/// <para>
/// When converting an explicit type to <c>var</c> the existing type node's trivia
/// is carried onto the <c>var</c> identifier so spacing is preserved; the layout
/// engine re-renders it afterwards.
/// </para>
/// </remarks>
public sealed class VarVsExplicitRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public VarVsExplicitRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    private static IdentifierNameSyntax BuildVarType(
        TypeSyntax existingType)
        => IdentifierName(
            Identifier(
                "var")
                .WithLeadingTrivia(
                    existingType
                        .GetLeadingTrivia())
                .WithTrailingTrivia(
                    existingType
                        .GetTrailingTrivia()));

    private VariableDeclarationSyntax ConvertToVarIfTypeMatches(
        VariableDeclarationSyntax originalDeclaration,
        VariableDeclarationSyntax visitedDeclaration)
    {
        if (originalDeclaration.Type.IsVar)
        {
            // Already `var`; the declaration compiled, so the inference is sound.
            return visitedDeclaration;
        }

        if (!InitializerTypeEqualsDeclaredType(
            originalDeclaration))
        {
            // Either the initializer's type is not inferable, or the declared type
            // intentionally widens to an interface / object / dynamic — keep explicit.
            return visitedDeclaration;
        }

        return visitedDeclaration
            .WithType(
                BuildVarType(
                    visitedDeclaration
                        .Type));
    }

    private bool InitializerTypeEqualsDeclaredType(
        VariableDeclarationSyntax variableDeclaration)
    {
        var declaredType
            = _model
                .GetTypeInfo(
                    variableDeclaration
                        .Type)
                .Type;

        if (!IsInferableType(
            declaredType))
        {
            return false;
        }

        var expressionSyntax
            = variableDeclaration
                .Variables[0]
                .Initializer!
                .Value;

        if (IsTargetTypedInitializer(expressionSyntax))
        {
            return false;
        }

        var initializerType
            = _model
                .GetTypeInfo(
                    expressionSyntax)
                .Type;

        if (!IsInferableType(
            initializerType))
        {
            return false;
        }

        // IncludeNullability: a declared type whose nullable annotation differs
        // from the initializer's (e.g. `IEnumerator<T>?[] xs = …` over a
        // non-nullable initializer) must stay explicit — `var` infers the
        // initializer's annotation and would drop the author's intent, so a later
        // `xs[i] = null` no longer compiles (CS8625/CS8604).
        return SymbolEqualityComparer
            .IncludeNullability
            .Equals(
                declaredType,
                initializerType);
    }

    private static bool IsInferableType(
        ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        if (type.TypeKind == TypeKind.Error)
        {
            return false;
        }

        // An anonymous type has no explicit spelling and cannot be a `var` target
        // mismatch — but it also is not a problem here: `var` is mandatory for it.
        // A pointer type's spelling round-trips, so it stays inferable.
        return type.SpecialType != SpecialType.System_Void;
    }

    /// <summary>
    /// Reports whether the initializer has no standalone type and only acquires one
    /// from the assignment target — so <c>var</c> would not compile. These are the
    /// <c>null</c> literal, <c>default</c> / target-typed <c>new()</c>, lambdas,
    /// method groups, collection expressions and <c>stackalloc</c> expressions.
    /// </summary>
    /// <remarks>
    /// <c>stackalloc int[N]</c> and <c>stackalloc[] { ... }</c> are target-typed:
    /// assigned to <c>Span&lt;T&gt;</c> they become a span, but without a target
    /// they fall back to <c>T*</c> — a pointer requires an <c>unsafe</c> context
    /// (CS0214). Roslyn does report <c>T*</c> as the standalone type, and the
    /// <see cref="IsInferableType"/> guard treats pointers as inferable, so we
    /// must reject these syntactic forms explicitly.
    /// </remarks>
    private static bool IsTargetTypedInitializer(
        ExpressionSyntax initializer)
        => initializer
            .IsKind(
                SyntaxKind.CollectionExpression)
            || initializer
                .IsKind(
                    SyntaxKind.DefaultLiteralExpression)
            || initializer
                .IsKind(
                    SyntaxKind.ImplicitObjectCreationExpression)
            || initializer
                .IsKind(
                    SyntaxKind.ImplicitStackAllocArrayCreationExpression)
            || initializer
                .IsKind(
                    SyntaxKind.NullLiteralExpression)
            || initializer
                .IsKind(
                    SyntaxKind.ParenthesizedLambdaExpression)
            || initializer
                .IsKind(
                    SyntaxKind.SimpleLambdaExpression)
            || initializer
                .IsKind(
                    SyntaxKind.StackAllocArrayCreationExpression);

    /// <summary>
    /// Reports whether the local declaration carries the <c>const</c> modifier.
    /// A <c>const</c> local must keep its explicit type — <c>const var</c> is
    /// invalid C# (CS0822: implicitly-typed variables cannot be constant).
    /// </summary>
    private static bool IsConstDeclaration(
        LocalDeclarationStatementSyntax localDeclaration)
        => localDeclaration
            .Modifiers
            .Any(
                SyntaxKind.ConstKeyword);

    private static bool IsConvertibleLocalDeclaration(
        VariableDeclarationSyntax variableDeclaration)
    {
        if (variableDeclaration
                .Parent is not LocalDeclarationStatementSyntax localDeclaration)
        {
            return false;
        }

        if (localDeclaration.Parent is SwitchSectionSyntax)
        {
            return false;
        }

        if (IsConstDeclaration(localDeclaration))
        {
            return false;
        }

        if (variableDeclaration.Variables.Count != 1)
        {
            return false;
        }

        if (variableDeclaration.Type.IsKind(SyntaxKind.RefType))
        {
            return false;
        }

        return variableDeclaration
            .Variables[0]
            .Initializer is not null;
    }

    public override SyntaxNode? VisitVariableDeclaration(
        VariableDeclarationSyntax node)
    {
        var variableDeclarationSyntax
            = (VariableDeclarationSyntax)base
                .VisitVariableDeclaration(
                    node)!;

        if (!IsConvertibleLocalDeclaration(
            node))
        {
            return variableDeclarationSyntax;
        }

        return ConvertToVarIfTypeMatches(
            node,
            variableDeclarationSyntax);
    }
}
