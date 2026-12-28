using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Razor;

/// <summary>The texts an expression may write, as far as its own strings tell.</summary>
internal static class WrittenText
{
    /// <summary>
    /// All of them, for <c>isWide ? "width: 100%" : null</c>, with
    /// <see cref="ViewAttribute.Code"/> where C# not read here writes.
    /// </summary>
    public static IEnumerable<string> Of(
        string code)
        => Of(
            SyntaxFactory.ParseExpression(
                code.TrimStart('@')));

    private static IEnumerable<string> Of(
        ExpressionSyntax expression)
        => expression switch
        {
            ParenthesizedExpressionSyntax inner => Of(inner.Expression),
            ConditionalExpressionSyntax choice
                =>
                [
                    ..Of(choice.WhenTrue),
                    ..Of(choice.WhenFalse),
                ],
            LiteralExpressionSyntax literal
                =>
                [
                    literal
                        .Token
                        .Value as string
                        ?? "",
                ],
            InterpolatedStringExpressionSyntax text
                =>
                [
                    string.Concat(
                        text
                            .Contents
                            .Select(
                                static part => part is InterpolatedStringTextSyntax words
                                    ? words
                                        .TextToken
                                        .ValueText
                                    : ViewAttribute.Code
                                        .ToString())),
                ],
            MemberAccessExpressionSyntax
            {
                Expression: PredefinedTypeSyntax,
                Name.Identifier.ValueText: "Empty",
            }
                =>
                [
                    "",
                ],
            _
                =>
                [
                    ViewAttribute.Code
                        .ToString(),
                ],
        };
}
