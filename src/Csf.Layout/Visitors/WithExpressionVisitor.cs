using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <c>with</c> expression: <c>source with { X = 1, Y = 2 }</c>
/// — the non-destructive mutation form for records and structs. The left operand
/// renders via <see cref="ExpressionVisitor"/>; the <c>{ … }</c> brace block
/// delegates to <see cref="InitializerVisitor"/> so its Allman brace layout —
/// <c>{</c> and <c>}</c> aligned with the enclosing statement, members one level
/// deeper — fires identically to object and collection initializers.
/// </summary>
/// <remarks>
/// Without this visitor, <c>with</c> expressions would fall through
/// <see cref="ExpressionVisitor"/>'s <c>NormalizeWhitespace</c> fallback, which
/// emits the initializer braces at column 0. Routing them through
/// <see cref="InitializerVisitor"/> gives the brace block the statement's indent.
/// </remarks>
internal static class WithExpressionVisitor
{
    public static Doc Build(
        WithExpressionSyntax with)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        with.Expression),
                new DocText(
                    " with"),
                InitializerVisitor
                    .Build(
                        with.Initializer),
            ]);
}
