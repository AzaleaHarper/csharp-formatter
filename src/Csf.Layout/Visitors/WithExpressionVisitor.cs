using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <c>with</c> expression. The initializer goes through
/// <see cref="InitializerVisitor"/> for the layout of an object initializer; the
/// <c>NormalizeWhitespace</c> fallback would put its braces at column 0.
/// </summary>
internal static class WithExpressionVisitor
{
    public static Doc Build(
        WithExpressionSyntax with)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        with
                            .Expression),
                new DocText(
                    " with"),
                InitializerVisitor
                    .Build(
                        with
                            .Initializer),
            ]);
}
