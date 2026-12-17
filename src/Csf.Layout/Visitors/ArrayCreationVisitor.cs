using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for <c>new int[] { … }</c> and <c>new[] { … }</c>: the header stays
/// inline and the element list takes the initializer brace block (spec § 3).
/// </summary>
internal static class ArrayCreationVisitor
{
    public static Doc Build(
        ExpressionSyntax arrayCreation)
        => arrayCreation switch
        {
            ArrayCreationExpressionSyntax explicitCreation => BuildExplicit(
                explicitCreation),
            ImplicitArrayCreationExpressionSyntax implicitCreation => BuildImplicit(
                implicitCreation),
            _ => throw new NotImplementedException(
                $"array creation kind {arrayCreation.GetType().Name} is not supported"),
        };

    private static Doc BuildExplicit(
        ArrayCreationExpressionSyntax explicitCreation)
    {
        var headerText
            = $"new {NormalizedText
                .FlatText(
                    explicitCreation
                        .Type)}";

        return BuildWithHeader(
            headerText,
            explicitCreation
                .Initializer);
    }

    private static Doc BuildImplicit(
        ImplicitArrayCreationExpressionSyntax implicitCreation)
    {
        var headerText
            = $"new[{new string(
                ',',
                implicitCreation
                    .Commas
                    .Count)}]";

        return BuildWithHeader(
            headerText,
            implicitCreation
                .Initializer);
    }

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
                InitializerVisitor
                    .Build(
                        initializer),
            ]);
    }
}
