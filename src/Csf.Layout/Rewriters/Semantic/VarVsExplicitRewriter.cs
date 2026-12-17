using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites an explicitly typed local declaration to <c>var</c> when the initializer's type
/// equals the declared type (spec § 12); a declaration that widens to an interface,
/// <c>object</c> or <c>dynamic</c> keeps its explicit type.
/// </summary>
/// <remarks>
/// <para>
/// Only a single-variable declaration with an initializer whose type Roslyn resolves on its
/// own can become <c>var</c>: a <c>null</c> literal, <c>default</c>, target-typed
/// <c>new()</c>, lambda or method group has no standalone type, so <c>var</c> would not
/// compile.
/// </para>
/// <para>
/// A local declared directly inside a <see cref="SwitchSectionSyntax"/> is left explicit:
/// the later <c>CaseBodyBraceRewriter</c> can hoist a local shared across sections only when
/// its type is explicit, since a <c>var</c> declaration cannot be split from its
/// initializer, and a blocked hoist would keep the whole switch unbraced.
/// </para>
/// </remarks>
public sealed class VarVsExplicitRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public VarVsExplicitRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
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

        if (IsConstDeclaration(
            localDeclaration))
        {
            return false;
        }

        if (variableDeclaration.Variables.Count != 1)
        {
            return false;
        }

        if (variableDeclaration
            .Type
            .IsKind(
                SyntaxKind.RefType))
        {
            return false;
        }

        return variableDeclaration
            .Variables[0]
            .Initializer is not null;
    }

    // `const var` is invalid C# (CS0822), so a const local always keeps its explicit type.
    private static bool IsConstDeclaration(
        LocalDeclarationStatementSyntax localDeclaration)
        => localDeclaration
            .Modifiers
            .Any(
                SyntaxKind.ConstKeyword);

    private VariableDeclarationSyntax ConvertToVarIfTypeMatches(
        VariableDeclarationSyntax originalDeclaration,
        VariableDeclarationSyntax visitedDeclaration)
    {
        if (originalDeclaration
            .Type
            .IsVar)
        {
            return visitedDeclaration;
        }

        if (!InitializerTypeEqualsDeclaredType(
            originalDeclaration))
        {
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

        if (IsTargetTypedInitializer(
            expressionSyntax))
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

        // IncludeNullability: `var` infers the initializer's nullable annotation, so a
        // declared type that differs only in annotation (`T?[] xs = nonNullable`) must stay
        // explicit or a later `xs[i] = null` stops compiling.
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

        // An anonymous type needs no exclusion: `var` is already mandatory for it.
        return type.SpecialType != SpecialType.System_Void;
    }

    // `stackalloc` is listed although Roslyn reports a standalone type for it: that type is
    // `T*`, which `var` would adopt and which needs an unsafe context (CS0214), whereas the
    // explicit `Span<T>` target keeps it safe.
    private static bool IsTargetTypedInitializer(
        ExpressionSyntax initializer)
        => initializer
            .Kind() is SyntaxKind.CollectionExpression
                or SyntaxKind.DefaultLiteralExpression
                or SyntaxKind.ImplicitObjectCreationExpression
                or SyntaxKind.ImplicitStackAllocArrayCreationExpression
                or SyntaxKind.NullLiteralExpression
                or SyntaxKind.ParenthesizedLambdaExpression
                or SyntaxKind.SimpleLambdaExpression
                or SyntaxKind.StackAllocArrayCreationExpression;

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
}
