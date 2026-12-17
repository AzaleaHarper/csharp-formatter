using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for <c>new int[] { … }</c>, <c>new[] { … }</c>, <c>stackalloc int[] { … }</c>
/// and <c>stackalloc[] { … }</c>: the header stays inline and the element list takes the
/// initializer brace block (spec § 3).
/// </summary>
internal static class ArrayCreationVisitor
{
    public static Doc Build(
        ExpressionSyntax arrayCreation)
        => arrayCreation switch
        {
            ArrayCreationExpressionSyntax explicitCreation => BuildWithHeader(
                $"new {NormalizedText.FlatText(
                    explicitCreation.Type)}",
                explicitCreation.Initializer),
            ImplicitArrayCreationExpressionSyntax implicitCreation => BuildWithHeader(
                $"new[{Commas(
                    implicitCreation
                        .Commas
                        .Count)}]",
                implicitCreation.Initializer),
            StackAllocArrayCreationExpressionSyntax stackAlloc => BuildWithHeader(
                $"stackalloc {NormalizedText.FlatText(
                    stackAlloc.Type)}",
                stackAlloc.Initializer),
            ImplicitStackAllocArrayCreationExpressionSyntax implicitStackAlloc => BuildWithHeader(
                "stackalloc[]",
                implicitStackAlloc.Initializer),
            _ => throw new NotImplementedException(
                $"array creation kind {arrayCreation.GetType().Name} is not supported"),
        };

    private static string Commas(
        int count)
        => new(
            ',',
            count);

    private static Doc BuildWithHeader(
        string headerText,
        InitializerExpressionSyntax? initializer)
    {
        if (initializer is null)
        {
            return new DocText(
                headerText);
        }

        return new DocConcat(
            [
                new DocText(
                    headerText),
                InitializerVisitor.Build(
                    initializer),
            ]);
    }
}
