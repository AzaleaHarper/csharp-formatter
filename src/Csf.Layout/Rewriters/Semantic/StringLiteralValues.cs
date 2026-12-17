using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The values of the string literals in syntax trees: regular, verbatim, raw and UTF-8 literals,
/// attribute arguments among them, and the text of an interpolated string with no holes. A
/// private member a string names may be reached by reflection
/// (<c>GetMethod("Secret", …)</c>, <c>[UnsafeAccessor(Name = "Secret")]</c>), so
/// <c>unused_private_member</c> keeps it (<see cref="CompilationUsageIndex"/>).
/// </summary>
public static class StringLiteralValues
{
    /// <summary>
    /// Gets the distinct values of every string literal in <paramref name="syntaxTrees"/>.
    /// </summary>
    public static HashSet<string> In(
        IEnumerable<SyntaxTree> syntaxTrees)
    {
        ArgumentNullException
            .ThrowIfNull(
                syntaxTrees);

        HashSet<string> stringValues
            = new(
                StringComparer.Ordinal);

        foreach (var syntaxTree in syntaxTrees)
        {
            foreach (var node in syntaxTree
                .GetRoot()
                .DescendantNodes())
            {
                if (ValueOf(
                        node) is { } stringValue)
                {
                    stringValues
                        .Add(
                            stringValue);
                }
            }
        }

        return stringValues;
    }

    private static string? ValueOf(
        SyntaxNode node)
        => node switch
        {
            LiteralExpressionSyntax literal
                when literal
                    .IsKind(
                        SyntaxKind.StringLiteralExpression)
                    || literal
                        .IsKind(
                            SyntaxKind.Utf8StringLiteralExpression)
                => literal
                    .Token
                    .ValueText,
            InterpolatedStringExpressionSyntax interpolatedString
                when interpolatedString
                    .Contents
                    .All(
                        content => content is InterpolatedStringTextSyntax)
                => string
                    .Concat(
                        interpolatedString
                            .Contents
                            .Cast<InterpolatedStringTextSyntax>()
                            .Select(
                                text => text
                                    .TextToken
                                    .ValueText)),
            _ => null,
        };
}
