using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Decides whether moving a call's arguments (or an initializer's values) can change what the
/// code computes, for <see cref="ParameterReorder"/> and <see cref="AlphabetizeCallSiteRewriter"/>.
/// </summary>
/// <remarks>
/// C# evaluates arguments in the order written, named or not, so
/// <c>Area(reader.Next(), reader.Next())</c> reads differently once its parameters swap. Two
/// arguments may change order only when one is inert (a constant, a lambda, <c>typeof</c>,
/// <c>default</c>, an <c>out var</c>: evaluating it reads no state and runs no code) or when
/// neither has a side effect and no user code runs on the way (no user-defined operator or
/// conversion, no pattern that reads a property or calls <c>Deconstruct</c>, no concatenation
/// that calls <c>ToString</c> on an object). A property or indexer read counts as code: a getter
/// can see or change what another argument computes.
/// </remarks>
internal static class ArgumentEvaluationOrder
{
    /// <summary>
    /// True when placing each of <paramref name="arguments"/> at its slot in
    /// <paramref name="slots"/> (by written position) runs two of them in the other order where
    /// the order can matter. <paramref name="model"/> binds the arguments.
    /// </summary>
    public static bool Changes(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        SemanticModel model,
        IReadOnlyList<int> slots)
        => Changes(
            [
                ..arguments
                    .Select(
                        argument => argument
                            .Expression),
            ],
            model,
            slots);

    /// <summary>
    /// True when placing each of <paramref name="expressions"/> at its slot in
    /// <paramref name="slots"/> (by written position) runs two of them in the other order where
    /// the order can matter. <paramref name="model"/> binds the expressions.
    /// </summary>
    public static bool Changes(
        IReadOnlyList<ExpressionSyntax> expressions,
        SemanticModel model,
        IReadOnlyList<int> slots)
    {
        for (
            var first = 0;
            first < slots.Count;
            first++)
        {
            for (
                var second
                    = first + 1;
                second < slots.Count;
                second++)
            {
                if (slots[first] > slots[second]
                    && OrderMatters(
                        expressions[first],
                        model,
                        expressions[second]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool OrderMatters(
        ExpressionSyntax first,
        SemanticModel model,
        ExpressionSyntax second)
        => !IsInert(
            first,
            model)
            && !IsInert(
                second,
                model)
            && !(IsSideEffectFree(
                first,
                model)
                && IsSideEffectFree(
                    second,
                    model));

    // A nested object or collection initializer (`Inner = { X = 1 }`) is no expression of its own:
    // it runs the setters or Add calls of the member it reaches, so it is never inert.
    private static bool IsInert(
        ExpressionSyntax expression,
        SemanticModel model)
        => expression is not InitializerExpressionSyntax
            && !RunsUserDefinedConversion(
                expression,
                model)
            && expression switch
            {
                DeclarationExpressionSyntax
                    or LambdaExpressionSyntax
                    or AnonymousMethodExpressionSyntax
                    or TypeOfExpressionSyntax
                    or DefaultExpressionSyntax => true,
                _ => model
                    .GetConstantValue(
                        expression)
                    .HasValue,
            };

    private static bool IsSideEffectFree(
        ExpressionSyntax expression,
        SemanticModel model)
        => UnusedMemberSafety
            .IsSideEffectFree(
                expression,
                model)
            && !expression
                .DescendantNodesAndSelf()
                .Any(
                    node => RunsCode(
                        model,
                        node));

    // Code a node of an expression IsSideEffectFree accepts can still run: a user-defined
    // operator or conversion, a property or positional pattern (a getter, Deconstruct), a list
    // pattern (Length or Count and the indexer), and string concatenation, which calls
    // ToString on an operand that is not a string, a primitive or an enum.
    private static bool RunsCode(
        SemanticModel model,
        SyntaxNode node)
        => node switch
        {
            RecursivePatternSyntax
                or ListPatternSyntax => true,
            BinaryExpressionSyntax binary
                when binary
                    .IsKind(
                        SyntaxKind.AddExpression)
                    && model
                        .GetTypeInfo(
                            binary)
                        .Type is
                    {
                        SpecialType: SpecialType.System_String
                    }
                    && (!IsToStringFree(
                        model
                            .GetTypeInfo(
                                binary
                                    .Left)
                            .Type)
                        || !IsToStringFree(
                            model
                                .GetTypeInfo(
                                    binary
                                        .Right)
                                .Type))
                => true,
            ExpressionSyntax expression => RunsUserDefinedConversion(
                expression,
                model)
                || model
                    .GetSymbolInfo(
                        expression)
                    .Symbol is IMethodSymbol
                {
                    MethodKind: MethodKind.UserDefinedOperator
                        or MethodKind.Conversion
                },
            _ => false,
        };

    private static bool IsToStringFree(
        ITypeSymbol? type)
        => type is not null
            && (type.SpecialType != SpecialType.None
                || type.TypeKind == TypeKind.Enum);

    private static bool RunsUserDefinedConversion(
        ExpressionSyntax expression,
        SemanticModel model)
        => model
            .GetConversion(
                expression)
            .IsUserDefined;
}
