using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites <c>x == null</c> to <c>x is null</c> and <c>x != null</c> to <c>x is not null</c>,
/// whichever side the <c>null</c> is on (spec § 12).
/// </summary>
/// <remarks>
/// The pattern always tests reference identity, so the rewrite is sound only when the
/// comparison resolves to the built-in operator: a user-defined <c>operator ==</c> is called by
/// <c>x == null</c> and not by <c>x is null</c>. The compiler binds the built-in operator only
/// when no type its lookup searches declares one, so csf must also have seen every such type:
/// the operand is not <c>dynamic</c>, and its type, base classes and a type parameter's
/// constraints all resolve and none is a partial type of a one-file compilation.
/// </remarks>
public sealed class NullCheckToPatternRewriter
    : CSharpSyntaxRewriter
{
    private readonly bool _isNotPatternAllowed;

    private readonly SemanticModel _model;

    public NullCheckToPatternRewriter(
        SemanticModel model,
        bool notPatternAllowed = true)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;

        _isNotPatternAllowed
            = notPatternAllowed;
    }

    public override SyntaxNode? VisitBinaryExpression(
        BinaryExpressionSyntax node)
    {
        var binaryExpressionSyntax
            = (BinaryExpressionSyntax)base
                .VisitBinaryExpression(
                    node)!;

        if (!IsRewritableNullComparison(
            node))
        {
            return binaryExpressionSyntax;
        }

        // The `not` pattern needs C# 9 (CS8370 below); the constant pattern only C# 7.
        if (node
            .IsKind(
                SyntaxKind.NotEqualsExpression)
            && !_isNotPatternAllowed)
        {
            return binaryExpressionSyntax;
        }

        return BuildNullPattern(
            binaryExpressionSyntax);
    }

    private bool IsRewritableNullComparison(
        BinaryExpressionSyntax binaryExpression)
    {
        if (!IsEqualityComparison(
            binaryExpression))
        {
            return false;
        }

        if (!HasNullOperand(
            binaryExpression))
        {
            return false;
        }

        if (IsInsideExpressionTree(
            binaryExpression))
        {
            return false;
        }

        return ResolvesToBuiltinOperator(
            binaryExpression);
    }

    private static bool IsEqualityComparison(
        BinaryExpressionSyntax binaryExpression)
        => binaryExpression
            .IsKind(
                SyntaxKind.EqualsExpression)
            || binaryExpression
                .IsKind(
                    SyntaxKind.NotEqualsExpression);

    private static bool HasNullOperand(
        BinaryExpressionSyntax binaryExpression)
        => IsNullLiteral(
            binaryExpression
                .Left)
            || IsNullLiteral(
                binaryExpression
                    .Right);

    // An expression tree cannot contain an `is` pattern (CS8122).
    private bool IsInsideExpressionTree(
        SyntaxNode node)
    {
        for (
            SyntaxNode? syntaxNode = node;
            syntaxNode is not null;
            syntaxNode = syntaxNode.Parent)
        {
            if (syntaxNode is LambdaExpressionSyntax lambdaExpressionSyntax
                && IsConvertedToExpressionTree(
                    lambdaExpressionSyntax))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsConvertedToExpressionTree(
        LambdaExpressionSyntax lambda)
    {
        var iTypeSymbol
            = _model
                .GetTypeInfo(
                    lambda)
                .ConvertedType;

        // An expression-tree target is a class and an unresolved one is null or an error type,
        // so only a proven delegate target allows the rewrite.
        if (iTypeSymbol is null
            || iTypeSymbol.TypeKind != TypeKind.Delegate)
        {
            return true;
        }

        // csf's compilation can resolve an overload set differently from the full build: a
        // method group with both `Foo(Predicate<T>)` and `Foo(Expression<Predicate<T>>)` binds
        // to either, so any overload taking an Expression at the lambda's position counts.
        return LambdaArgumentHasExpressionOverload(
            lambda);
    }

    private bool LambdaArgumentHasExpressionOverload(
        LambdaExpressionSyntax lambda)
    {
        if (lambda
            .Parent is not ArgumentSyntax argument
            || argument
                .Parent is not ArgumentListSyntax argumentList
            || argumentList
                .Parent is not InvocationExpressionSyntax invocation)
        {
            return false;
        }

        var argumentIndex
            = argumentList
                .Arguments
                .IndexOf(
                    argument);

        return _model
            .GetMemberGroup(
                invocation
                    .Expression)
            .OfType<IMethodSymbol>()
            .Any(
                overload => ParameterTypeAt(
                    argumentIndex,
                    overload) is { } parameterType
                    && IsExpressionType(
                        parameterType));
    }

    private static ITypeSymbol? ParameterTypeAt(
        int index,
        IMethodSymbol method)
        => index >= 0
            && index < method.Parameters.Length
            ? method
                .Parameters[index]
                .Type
            : null;

    private static bool IsExpressionType(
        ITypeSymbol type)
    {
        for (
            ITypeSymbol? current = type;
            current is not null;
            current = current.BaseType)
        {
            if (current is INamedTypeSymbol
                {
                    Name: "Expression",
                    ContainingNamespace:
                    {
                        Name: "Expressions",
                        ContainingNamespace.Name: "Linq"
                    }
                })
            {
                return true;
            }
        }

        return false;
    }

    private bool ResolvesToBuiltinOperator(
        BinaryExpressionSyntax binaryExpression)
    {
        var iSymbol
            = _model
                .GetSymbolInfo(
                    binaryExpression)
                .Symbol;

        // A user-defined operator: `x == null` calls it, and `x is null` would not.
        if (iSymbol is not (null
            or IMethodSymbol
            {
                MethodKind: MethodKind.BuiltinOperator
            }))
        {
            return false;
        }

        // The compiler binds the built-in operator only when no type its lookup searches
        // declares `==`, so csf must have seen every one of them.
        return SeesEveryEqualityOperatorOf(
            _model
                .GetTypeInfo(
                    IsNullLiteral(
                        binaryExpression
                            .Left)
                        ? binaryExpression
                            .Right
                        : binaryExpression
                            .Left)
                .Type);
    }

    // A dynamic operand binds at run time; an unresolved type is declared in a file the
    // compilation does not hold; another part of a partial type may declare the operator.
    private bool SeesEveryEqualityOperatorOf(
        ITypeSymbol? type)
    {
        if (type is null
            or
            {
                TypeKind: TypeKind.Dynamic
            })
        {
            return false;
        }

        if (type is ITypeParameterSymbol typeParameter)
        {
            return typeParameter
                .ConstraintTypes
                .All(
                    SeesEveryEqualityOperatorOf);
        }

        for (
            ITypeSymbol? current = type;
            current is not null;
            current = current.BaseType)
        {
            if (current.TypeKind == TypeKind.Error
                || IsPartialTypeOfAOneFileCompilation(
                    current))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsPartialTypeOfAOneFileCompilation(
        ITypeSymbol type)
        => !_model
            .Compilation
            .SyntaxTrees
            .Skip(
                1)
            .Any()
            && type
                .DeclaringSyntaxReferences
                .Any(
                    reference => reference
                        .GetSyntax() is TypeDeclarationSyntax declaration
                        && declaration
                            .Modifiers
                            .Any(
                                SyntaxKind.PartialKeyword));

    private static IsPatternExpressionSyntax BuildNullPattern(
        BinaryExpressionSyntax binaryExpression)
    {
        var expressionSyntax
            = IsNullLiteral(
                binaryExpression
                    .Left)
                ? binaryExpression
                    .Right
                : binaryExpression
                    .Left;

        var patternSyntax
            = BuildPattern(
                negated: binaryExpression
                    .IsKind(
                        SyntaxKind.NotEqualsExpression));

        var syntaxToken
            = Token(
                SyntaxKind.IsKeyword)
                .WithLeadingTrivia(
                    Space)
                .WithTrailingTrivia(
                    Space);

        return IsPatternExpression(
            expressionSyntax
                .WithoutTrivia(),
            syntaxToken,
            patternSyntax)
            .WithLeadingTrivia(
                binaryExpression
                    .GetLeadingTrivia())
            .WithTrailingTrivia(
                binaryExpression
                    .GetTrailingTrivia());
    }

    private static bool IsNullLiteral(
        ExpressionSyntax expression)
        => expression
            .IsKind(
                SyntaxKind.NullLiteralExpression);

    private static PatternSyntax BuildPattern(
        bool negated)
    {
        var constantPatternSyntax
            = ConstantPattern(
                LiteralExpression(
                    SyntaxKind.NullLiteralExpression));

        if (!negated)
        {
            return constantPatternSyntax;
        }

        return UnaryPattern(
            Token(
                SyntaxKind.NotKeyword)
                .WithTrailingTrivia(
                    Space),
            constantPatternSyntax);
    }
}
