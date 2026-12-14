using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Rewrites <c>x == null</c> to <c>x is null</c> and <c>x != null</c> to
/// <c>x is not null</c> (spec § 4.12). A constant <c>null</c> pattern is the
/// canonical, allocation-free null test and reads better than an equality check.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: the rewrite is sound only when <c>==</c>/<c>!=</c> resolves
/// to the built-in reference-equality operator. If the operand's type declares a
/// user-defined <c>operator ==</c>, then <c>x == null</c> <em>calls that operator</em>
/// and the <c>is null</c> pattern — which always tests reference identity — is not
/// equivalent. This rewriter therefore consults the <see cref="SemanticModel"/>:
/// it proceeds only when the resolved symbol is a
/// <see cref="MethodKind.BuiltinOperator"/> (or unresolved — the BCL reference
/// types resolve to no symbol when no user operator applies), and only when csf saw
/// every type the operator lookup searches: the operand is not <c>dynamic</c> (bound at
/// run time), and its type, its base classes and a type parameter's constraints all
/// resolve, none of them a partial type of a one-file compilation.
/// </para>
/// <para>
/// Either operand may be the <c>null</c> literal: both <c>x == null</c> and
/// <c>null == x</c> are rewritten, the non-null operand becoming the pattern's
/// input expression.
/// </para>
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

        // `x != null` → `x is not null` uses the negated constant pattern (C# 9). Below
        // C# 9 it fails with CS8370, so leave the `!=` comparison as-is; `x == null` →
        // `x is null` (the constant pattern, C# 7) is always emitted.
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

        if (IsInsideExpressionTree(binaryExpression))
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
            binaryExpression.Left)
            || IsNullLiteral(
                binaryExpression.Right);

    // An expression inside a lambda converted to Expression&lt;TDelegate&gt; cannot
    // contain `is` pattern-matching (CS8122). Rewriting `x != null` to
    // `x is not null` would compile in a regular delegate but break inside an
    // Expression tree — so the rewriter must skip such positions.
    private bool IsInsideExpressionTree(
        SyntaxNode node)
    {
        for (
            SyntaxNode? syntaxNode = node;
            syntaxNode is not null;
            syntaxNode = syntaxNode.Parent)
        {
            if (syntaxNode is LambdaExpressionSyntax lambdaExpressionSyntax
                && IsConvertedToExpressionTree(lambdaExpressionSyntax))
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

        // The `is` pattern is legal only when the lambda becomes a REGULAR
        // delegate (TypeKind.Delegate). An expression-tree target
        // (Expression<TDelegate>) is a CLASS; an unresolved target is null /
        // TypeKind.Error. Only allow the rewrite when the resolved target is
        // PROVEN to be a delegate.
        if (iTypeSymbol is null
            || iTypeSymbol.TypeKind != TypeKind.Delegate)
        {
            return true;
        }

        // Even when csf RESOLVED the lambda to a delegate, the real compiler may
        // pick a different overload: a method group with both `Foo(Predicate<T>)`
        // and `Foo(Expression<Predicate<T>>)` (NSubstitute's `Arg.Is`, Moq's
        // `It.Is`, …) can bind to either, and csf's per-project compilation has
        // resolved it differently from the full build before. Treat the lambda
        // as a possible expression tree whenever ANY overload of the invoked
        // method accepts an Expression at the lambda's argument position.
        return LambdaArgumentHasExpressionOverload(
            lambda);
    }

    // True when `lambda` is an argument to an invocation that has at least one
    // overload taking a System.Linq.Expressions.Expression-derived parameter at
    // the lambda's position.
    private bool LambdaArgumentHasExpressionOverload(
        LambdaExpressionSyntax lambda)
    {
        if (lambda.Parent is not ArgumentSyntax argument
            || argument.Parent is not ArgumentListSyntax argumentList
            || argumentList.Parent is not InvocationExpressionSyntax invocation)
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
                invocation.Expression)
            .OfType<IMethodSymbol>()
            .Any(
                overload =>
                    ParameterTypeAt(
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

    // System.Linq.Expressions.Expression or any generic instantiation /
    // subclass of it (Expression<TDelegate>, LambdaExpression, …).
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

        // No symbol, or the built-in comparison, which `is null` matches exactly: the compiler
        // binds that only when no type its lookup searches declares `==`, so csf must have seen
        // every one of them.
        return SeesEveryEqualityOperatorOf(
            _model
                .GetTypeInfo(
                    IsNullLiteral(
                        binaryExpression.Left)
                        ? binaryExpression
                            .Right
                        : binaryExpression
                            .Left)
                .Type);
    }

    // True when the lookup for a user-defined `==` on the operand's type searches only types
    // csf sees whole. Not for a dynamic operand, which binds at run time against the runtime
    // type; nor when the type, a base class or, for a type parameter, a constraint does not
    // resolve (it is declared in a file the compilation does not hold) or is a partial type of
    // a one-file compilation (another part may declare the operator).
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
                || IsPartialTypeOfAOneFileCompilation(current))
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
                    reference =>
                        reference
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
                binaryExpression.Left)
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
            expressionSyntax.WithoutTrivia(),
            syntaxToken,
            patternSyntax)
            .WithLeadingTrivia(
                binaryExpression.GetLeadingTrivia())
            .WithTrailingTrivia(
                binaryExpression.GetTrailingTrivia());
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
