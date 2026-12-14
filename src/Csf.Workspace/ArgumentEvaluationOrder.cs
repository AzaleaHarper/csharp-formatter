using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Whether moving a call's arguments can change what the call computes. C# evaluates the
/// arguments in the order they are written, named or not, so a rewrite that moves them moves
/// when each one runs: <c>Area(reader.Next(), reader.Next())</c> passes width 1 and height 2,
/// and once the parameters swap to (height, width) the rewritten call passes width 2 and
/// height 1. Two arguments may run in either order when one of them is inert, or when neither
/// has a side effect. Inert means evaluating it reads no state and runs no code: a constant, a
/// lambda or anonymous method (creating one runs none of its body), a <c>typeof</c>, a
/// <c>default</c>, an <c>out var</c> declaration. Free of side effects means
/// <see cref="UnusedMemberSafety.IsSideEffectFree"/> holds (reads of fields, locals and
/// parameters, and operators over them) and no code runs on the way: no user-defined operator
/// or conversion, no pattern that reads a property or calls <c>Deconstruct</c>, no string
/// concatenation that calls <c>ToString</c> on an object. Anything else, an invocation, an
/// object creation, an assignment, a property or indexer read (a getter is code), can see or
/// change what another argument computes, so its order is kept.
/// </summary>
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
                    && OrderMatters(arguments[first], model, arguments[second]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool OrderMatters(
        ArgumentSyntax first,
        SemanticModel model,
        ArgumentSyntax second)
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

    private static bool IsInert(
        ArgumentSyntax argument,
        SemanticModel model)
        => !RunsUserDefinedConversion(
            argument.Expression,
            model)
            && argument
                .Expression switch
            {
                DeclarationExpressionSyntax
                    or LambdaExpressionSyntax
                    or AnonymousMethodExpressionSyntax
                    or TypeOfExpressionSyntax
                    or DefaultExpressionSyntax => true,
                var expression =>
                    model
                        .GetConstantValue(
                            expression)
                        .HasValue,
            };

    private static bool IsSideEffectFree(
        ArgumentSyntax argument,
        SemanticModel model)
        => UnusedMemberSafety
            .IsSideEffectFree(
                argument.Expression,
                model)
            && !argument
                .Expression
                .DescendantNodesAndSelf()
                .Any(node => RunsCode(model, node));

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
            BinaryExpressionSyntax binary when binary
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
                            binary.Left)
                        .Type)
                    || !IsToStringFree(
                        model
                            .GetTypeInfo(
                                binary.Right)
                            .Type)) => true,
            ExpressionSyntax expression =>
                RunsUserDefinedConversion(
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
