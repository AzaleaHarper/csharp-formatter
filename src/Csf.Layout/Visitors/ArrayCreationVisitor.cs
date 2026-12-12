using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the two array-creation expressions:
/// <list type="bullet">
///   <item><see cref="ArrayCreationExpressionSyntax"/> — <c>new int[] { … }</c>.</item>
///   <item><see cref="ImplicitArrayCreationExpressionSyntax"/> — <c>new[] { … }</c>.</item>
/// </list>
/// The header (<c>new int[]</c> / <c>new[]</c>) renders inline via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>; the brace-delimited
/// element list delegates to <see cref="InitializerVisitor"/> so its Allman
/// brace block — <c>{</c> and <c>}</c> at the enclosing statement's indent,
/// elements one level deeper — fires identically wherever an initializer appears.
/// </summary>
/// <remarks>
/// Before Plan 4 / Task 24a, array-creation expressions fell through
/// <see cref="ExpressionVisitor"/>'s <c>NormalizeWhitespace</c> fallback, which
/// emitted the initializer braces at column 0 (Roslyn's canonical layout uses a
/// different indent model that the renderer never re-indents). Routing them
/// through <see cref="InitializerVisitor"/> gives the array initializer the same
/// statement-aligned brace block as object / collection initializers.
/// </remarks>
internal static class ArrayCreationVisitor
{
    public static Doc Build(
        ExpressionSyntax arrayCreation)
        => arrayCreation switch
        {
            ArrayCreationExpressionSyntax explicitCreation => BuildExplicit(
                explicitCreation),
            ImplicitArrayCreationExpressionSyntax implicitCreation =>
                BuildImplicit(
                    implicitCreation),
            _ =>
                throw new NotImplementedException(
                    $"array creation kind {arrayCreation.GetType().Name} is not supported"),
        };

    private static Doc BuildExplicit(
        ArrayCreationExpressionSyntax explicitCreation)
    {
        // `new <ArrayType>` — the rank specifiers / element type render inline;
        // the optional `{ … }` initializer delegates so its brace block aligns
        // with the statement.
        var headerText
            = $"new {explicitCreation
                .Type
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString()
                .Trim()}";

        return BuildWithHeader(
            headerText,
            explicitCreation.Initializer);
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

    private static Doc BuildImplicit(
        ImplicitArrayCreationExpressionSyntax implicitCreation)
    {
        // `new[]` — or `new[,]` for a multi-rank implicit array, where each comma
        // adds a rank. The implicit creation always carries an initializer.
        var headerText
            = $"new[{new string(
                ',',
                implicitCreation
                    .Commas
                    .Count)}]";

        return BuildWithHeader(
            headerText,
            implicitCreation.Initializer);
    }
}
